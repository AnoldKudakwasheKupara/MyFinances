using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.ViewModels;

namespace MyFinances.Services
{
    /// <summary>
    /// The starting position (section 4.18): where money stood when the
    /// records began, so nobody has to enter a life of records to start.
    /// Everything is optional and can be changed later: the ledger start
    /// date, each account's balance on a date, what each goal already had
    /// and where it is held, investments (value and amount put in) and who
    /// owes whom (debts, with nothing written to the ledger).
    /// </summary>
    /// <remarks>
    /// A balance on a date sets the account's opening balance so that the
    /// opening plus every entry up to that date comes to it: entries
    /// already recorded are kept and taken into account. "Already saved"
    /// is one contribution marked as the opening one; the goals held in an
    /// account never come to more than its balance. Importing a balances
    /// sheet (Phase 8) is meant to fill in this same request.
    /// </remarks>
    public class StartService
    {
        private readonly ApplicationDbContext _context;
        private readonly BalanceService _balances;
        private readonly GoalService _goals;
        private readonly DebtService _debts;
        private readonly UserPreferences _preferences;

        public StartService(ApplicationDbContext context, BalanceService balances, GoalService goals, DebtService debts, UserPreferences preferences)
        {
            _context = context;
            _balances = balances;
            _goals = goals;
            _debts = debts;
            _preferences = preferences;
        }

        public async Task<StartingPositionResponse> GetAsync(DateOnly today, DateOnly? asOf = null)
        {
            // Read fresh: the preferences kept for the request may be from before a save.
            var settings = await _context.UserSettings.AsNoTracking().FirstOrDefaultAsync() ?? await _preferences.GetAsync();
            var on = asOf ?? settings.LedgerStartDate ?? today;
            var movement = await _balances.MovementsAsync(on);

            var accounts = (await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking().Where(a => !a.IsArchived).OrderBy(a => a.Name).ToListAsync())
                .Select(a => new StartAccount(a.Id, a.Name, a.Type, a.Currency, a.OpeningBalance, a.OpeningDate,
                    a.OpeningBalance + movement.GetValueOrDefault(a.Id), a.IsArchived))
                .ToList();

            var goals = (await _context.SavingsGoals.AsNoTracking()
                    .Include(g => g.Account)
                    .Where(g => g.Status != GoalStatus.Cancelled)
                    .OrderBy(g => g.Order).ThenBy(g => g.Id)
                    .Select(g => new
                    {
                        g.Id, g.Name, g.Kind, g.Currency, g.TargetAmount, g.AccountId,
                        Account = g.Account != null ? g.Account.Name : null,
                        Opening = g.Contributions.Where(c => c.IsOpening).Sum(c => (decimal?)c.Amount),
                        Saved = g.Contributions.Sum(c => (decimal?)c.Amount) ?? 0
                    })
                    .ToListAsync())
                .Select(g => new StartGoal(g.Id, g.Name, g.Kind, g.Currency, g.TargetAmount, g.Opening, g.Saved, g.AccountId, g.Account))
                .ToList();

            var investments = (await _context.Holdings.AsNoTracking()
                    .Where(h => !h.IsClosed && h.Kind == HoldingKind.Asset && h.Category == HoldingCategory.Investment)
                    .OrderBy(h => h.Name)
                    .Select(h => new
                    {
                        h.Id, h.Name, h.Currency, h.AmountPutIn,
                        Latest = h.Valuations.OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).Select(v => new { v.Value, v.Date }).FirstOrDefault()
                    })
                    .ToListAsync())
                .Select(h => new StartInvestment(h.Id, h.Name, h.Currency, h.Latest?.Value, h.Latest?.Date, h.AmountPutIn))
                .ToList();

            var people = (await _debts.ListAsync())
                .Where(s => s.Debt.Status == DebtStatus.Active)
                .Select(s => new StartPerson(s.Debt.Id, s.Debt.Direction, s.Debt.Counterparty, s.Debt.Description, s.Outstanding, s.Debt.Currency, s.Debt.StartDate))
                .ToList();

            return new StartingPositionResponse(
                settings.LedgerStartDate,
                on,
                settings.ReportingCurrency,
                accounts,
                goals,
                investments,
                people,
                await GoalService.EarmarksAsync(_context, _balances),
                StartingPosition.ImportNote);
        }

        /// <summary>Saves whatever parts were given, as one change: if one part is refused, nothing is saved.</summary>
        public async Task<ServiceResult> SaveAsync(StartingPositionRequest request, DateOnly today)
        {
            var asOf = request.AsOf ?? today;

            if (asOf > today)
                return ServiceResult.Refused("The starting date cannot be in the future.");

            if (!request.ClearLedgerStart && request.LedgerStart > today)
                return ServiceResult.Refused("The ledger start date cannot be in the future.");

            if (request.Accounts.Select(a => a.AccountId).Distinct().Count() != request.Accounts.Count ||
                request.Goals.Select(g => g.GoalId).Distinct().Count() != request.Goals.Count)
                return ServiceResult.Refused("An account or a goal is named twice.");

            var done = new List<string>();

            try
            {
                await _context.InTransactionAsync(async () =>
                {
                    await LedgerStartAsync(request, done);
                    await BalancesAsync(request.Accounts, asOf, done);
                    await GoalsAsync(request.Goals, asOf, done);
                    await InvestmentsAsync(request.Investments, asOf, done);
                    await PeopleAsync(request.People, asOf, done);
                    return true;
                });
            }
            catch (Refusal refusal)
            {
                _context.ChangeTracker.Clear();
                return ServiceResult.Refused(refusal.Message);
            }

            return ServiceResult.Ok(done.Count == 0
                ? "Nothing needed changing."
                : "Your starting position was saved: " + string.Join(", ", done) + ". You can change it at any time.");
        }

        private sealed class Refusal(string message) : Exception(message);

        private async Task LedgerStartAsync(StartingPositionRequest request, List<string> done)
        {
            if (!request.ClearLedgerStart && request.LedgerStart == null)
                return;

            var settings = await _context.UserSettings.FirstAsync();
            var start = request.ClearLedgerStart ? null : request.LedgerStart;

            if (settings.LedgerStartDate == start)
                return;

            settings.LedgerStartDate = start;
            await _context.SaveChangesAsync();
            done.Add(start == null ? "no ledger start date" : $"records start {start:d MMM yyyy}");
        }

        private async Task BalancesAsync(List<StartBalanceRequest> list, DateOnly asOf, List<string> done)
        {
            if (list.All(a => a.Balance == null))
                return;

            var movement = await _balances.MovementsAsync(asOf);
            var changed = 0;

            foreach (var r in list.Where(a => a.Balance != null))
            {
                var account = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == r.AccountId)
                    ?? throw new Refusal("Pick one of your accounts.");
                var moved = movement.GetValueOrDefault(account.Id);
                var balance = Money.Round(r.Balance!.Value);

                if (account.OpeningBalance + moved == balance)
                    continue;

                // The opening balance that, with every entry up to the date, comes to the balance given.
                account.OpeningBalance = balance - moved;

                var earlier = await _context.Transactions.AnyAsync(t => (t.AccountId == account.Id || t.ToAccountId == account.Id) && t.Date < asOf);

                if (!earlier)
                    account.OpeningDate = asOf;

                changed++;
            }

            if (changed == 0)
                return;

            await _context.SaveChangesAsync();
            done.Add(changed == 1 ? "1 balance" : $"{changed} balances");
        }

        private async Task GoalsAsync(List<StartGoalRequest> list, DateOnly asOf, List<string> done)
        {
            var changed = 0;

            foreach (var r in list)
            {
                var goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == r.GoalId)
                    ?? throw new Refusal("Pick one of your goals.");

                if (r.AlreadySaved < 0)
                    throw new Refusal("What a goal already had cannot be below zero.");

                var touched = false;

                if (goal.AccountId != r.AccountId)
                {
                    if (r.AccountId is { } accountId)
                    {
                        var account = await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId)
                            ?? throw new Refusal("Pick one of your accounts.");

                        if (account.Currency != goal.Currency)
                            throw new Refusal($"{account.Name} is in {account.Currency} and {goal.Name} is in {goal.Currency}. Pick an account in {goal.Currency}.");
                    }

                    goal.AccountId = r.AccountId;
                    touched = true;
                }

                var opening = await _context.GoalContributions.FirstOrDefaultAsync(c => c.GoalId == goal.Id && c.IsOpening);
                var amount = r.AlreadySaved is { } a ? Money.Round(a) : (decimal?)null;

                if (amount != null && amount != (opening?.Amount ?? 0))
                {
                    if (amount == 0)
                    {
                        _context.GoalContributions.Remove(opening!);
                    }
                    else if (opening == null)
                    {
                        _context.GoalContributions.Add(new GoalContribution { GoalId = goal.Id, Date = asOf, Amount = amount.Value, IsOpening = true, Notes = "Already saved" });
                    }
                    else
                    {
                        opening.Amount = amount.Value;
                        opening.Date = asOf;
                    }

                    touched = true;
                }

                if (!touched)
                    continue;

                await _context.SaveChangesAsync();

                var saved = await _goals.SavedAsync(goal.Id);

                if (saved < 0)
                    throw new Refusal($"More has been taken out of {goal.Name} than that. Give a larger amount already saved.");

                // The goals held in an account never come to more than its balance.
                if (goal.AccountId is { } held && saved > 0 && await _goals.EarmarkRoomAsync(held, leaveOut: goal.Id) is { } room && saved > room.Free)
                    throw new Refusal(room.Refusal(saved, goal.Name));

                if (goal.Status == GoalStatus.Active && goal.TargetAmount > 0 && saved >= goal.TargetAmount)
                    goal.Status = GoalStatus.Achieved;
                else if (goal.Status == GoalStatus.Achieved && saved < goal.TargetAmount)
                    goal.Status = GoalStatus.Active;

                await _context.SaveChangesAsync();
                changed++;
            }

            if (changed > 0)
                done.Add(changed == 1 ? "1 goal" : $"{changed} goals");
        }

        private async Task InvestmentsAsync(List<StartInvestmentRequest> list, DateOnly asOf, List<string> done)
        {
            var changed = 0;

            foreach (var r in list)
            {
                if (r.Value < 0 || r.AmountPutIn < 0)
                    throw new Refusal("Investment values cannot be below zero.");

                Holding holding;

                if (r.HoldingId is { } id)
                {
                    holding = await _context.Holdings.Include(h => h.Valuations).FirstOrDefaultAsync(h => h.Id == id)
                        ?? throw new Refusal("Pick one of your investments.");

                    var touched = false;

                    if (r.AmountPutIn != null)
                    {
                        var putIn = r.AmountPutIn == 0 ? (decimal?)null : Money.Round(r.AmountPutIn.Value);

                        if (holding.AmountPutIn != putIn)
                        {
                            holding.AmountPutIn = putIn;
                            touched = true;
                        }
                    }

                    if (r.Value is { } value)
                    {
                        var latest = holding.Valuations.OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).FirstOrDefault();

                        if (latest?.Value != Money.Round(value))
                        {
                            var same = holding.Valuations.FirstOrDefault(v => v.Date == asOf);

                            if (same != null)
                                same.Value = Money.Round(value);
                            else
                                holding.Valuations.Add(new HoldingValuation { Date = asOf, Value = Money.Round(value), Notes = "Starting position" });

                            touched = true;
                        }
                    }

                    if (!touched)
                        continue;

                    holding.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    var name = (r.Name ?? "").Trim();

                    if (name.Length == 0)
                        throw new Refusal("Give each new investment a name.");

                    if (name.Length > 100)
                        throw new Refusal("Keep investment names to 100 characters.");

                    if (r.Value == null)
                        throw new Refusal($"Give {name} its current value.");

                    holding = new Holding
                    {
                        Kind = HoldingKind.Asset,
                        Category = HoldingCategory.Investment,
                        Name = name,
                        Currency = r.Currency,
                        AmountPutIn = r.AmountPutIn is > 0 ? Money.Round(r.AmountPutIn.Value) : null,
                        Valuations = [new HoldingValuation { Date = asOf, Value = Money.Round(r.Value.Value), Notes = "Starting position" }]
                    };
                    _context.Holdings.Add(holding);
                }

                await _context.SaveChangesAsync();
                changed++;
            }

            if (changed > 0)
                done.Add(changed == 1 ? "1 investment" : $"{changed} investments");
        }

        private async Task PeopleAsync(List<StartPersonRequest> list, DateOnly asOf, List<string> done)
        {
            foreach (var r in list)
            {
                var person = Counterparties.Clean(r.Person);

                if (person.Length == 0)
                    throw new Refusal("Say who owes, or whom you owe.");

                if (person.Length > 100)
                    throw new Refusal("Keep names to 100 characters.");

                if (r.Amount <= 0)
                    throw new Refusal($"Give the amount for {person}.");

                var description = string.IsNullOrWhiteSpace(r.Description)
                    ? r.Direction == DebtDirection.IOwe ? $"Owed to {person}" : $"Owed by {person}"
                    : r.Description.Trim();

                if (description.Length > 200)
                    throw new Refusal("Keep the description to 200 characters.");

                var result = await _debts.CreateAsync(new DebtFormViewModel
                {
                    Direction = r.Direction,
                    Description = description,
                    Counterparty = person,
                    Type = DebtType.Informal,
                    OriginalAmount = Money.Round(r.Amount),
                    Currency = r.Currency,
                    StartDate = r.Date ?? asOf,
                    Status = DebtStatus.Active
                });

                if (!result.Succeeded)
                    throw new Refusal(result.Message ?? "That debt was not added.");
            }

            if (list.Count > 0)
                done.Add(list.Count == 1 ? "1 person" : $"{list.Count} people");
        }
    }
}
