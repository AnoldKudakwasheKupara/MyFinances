using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.ViewModels;

namespace MyFinances.Services
{
    public record GoalProgress(SavingsGoal Goal, decimal Saved)
    {
        public decimal Remaining => Math.Max(0, Goal.TargetAmount - Saved);

        public decimal Percent => Goal.TargetAmount <= 0 ? 0 : Math.Round(Saved / Goal.TargetAmount * 100, 1);

        /// <summary>What to put away each month from now to reach the target on time.</summary>
        public decimal? MonthlyNeeded
        {
            get
            {
                if (Goal.TargetDate == null || Remaining <= 0)
                    return null;

                var today = UserPreferences.Today;
                var months = (Goal.TargetDate.Value.Year - today.Year) * 12 + Goal.TargetDate.Value.Month - today.Month;

                return months <= 0 ? Remaining : Money.Round(Remaining / months);
            }
        }
    }

    /// <summary>What an account holds and how much of it goals already have; Free is the rest (never below zero).</summary>
    public record EarmarkRoom(string Account, Currency Currency, decimal Balance, decimal Earmarked)
    {
        public decimal Free => Math.Max(0, Balance - Earmarked);

        /// <summary>Why setting aside this much is refused, in plain words.</summary>
        public string Refusal(decimal amount, string? goal = null) =>
            Free <= 0
                ? $"Everything in {Account} ({Money.Format(Balance, Currency)}) is already set aside for goals. Move money into it first, or take some back from another goal."
                : $"{Account} has {Money.Format(Free, Currency)} not set aside, so {(goal == null ? "that" : goal + "'s " + Money.Format(amount, Currency))} is more than it can hold. Move money into it first, or set aside less.";
    }

    /// <summary>
    /// Savings goals and the money set aside for them. A contribution
    /// is never income. When it comes from another account into the
    /// goal's own account it is written to the ledger as a transfer;
    /// otherwise it only earmarks money already counted.
    /// </summary>
    public class GoalService
    {
        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;

        public GoalService(ApplicationDbContext context, LedgerService ledger)
        {
            _context = context;
            _ledger = ledger;
        }

        /// <summary>
        /// Every goal in its order: the queue first (active and paused, by
        /// Order), then those reached, then those cancelled.
        /// </summary>
        public async Task<List<GoalProgress>> ListAsync(bool activeOnly = false)
        {
            var goals = await _context.SavingsGoals
                .AsNoTracking()
                .Include(g => g.Account)
                .Where(g => !activeOnly || g.Status == GoalStatus.Active)
                .OrderBy(g => g.Status == GoalStatus.Cancelled ? 2 : g.Status == GoalStatus.Achieved ? 1 : 0)
                .ThenBy(g => g.Order)
                .ThenBy(g => g.Id)
                .ToListAsync();

            var saved = await _context.GoalContributions
                .GroupBy(c => c.GoalId)
                .Select(g => new { g.Key, Total = g.Sum(c => c.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);

            return goals.Select(g => new GoalProgress(g, saved.GetValueOrDefault(g.Id))).ToList();
        }

        public async Task<decimal> SavedAsync(int goalId) =>
            await _context.GoalContributions.Where(c => c.GoalId == goalId).SumAsync(c => (decimal?)c.Amount) ?? 0;

        /// <summary>
        /// Every goal as the timeline reads it, with what remains in
        /// <paramref name="to"/> at today's rate (null with no rate).
        /// </summary>
        public static async Task<List<GoalState>> StatesAsync(ApplicationDbContext context, Currency to, RateBook rates, DateOnly today)
        {
            var goals = await context.SavingsGoals.AsNoTracking().ToListAsync();
            var saved = await context.GoalContributions
                .GroupBy(c => c.GoalId)
                .Select(g => new { g.Key, Total = g.Sum(c => c.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);

            return goals
                .Select(g =>
                {
                    var s = saved.GetValueOrDefault(g.Id);
                    var remaining = Math.Max(0, g.TargetAmount - s);
                    var inPlan = g.Currency == to ? remaining : rates.Convert(remaining, g.Currency, to, today) is { } c ? Money.Round(c) : (decimal?)null;

                    return new GoalState(g.Id, g.Name, g.Icon, g.Kind, g.Status, g.Order, g.TargetAmount, s, g.Currency, g.DueDate, inPlan);
                })
                .OrderBy(g => g.Order)
                .ThenBy(g => g.Id)
                .ToList();
        }

        /// <summary>A sinking fund last checked (or made) over a year ago, still with money to find.</summary>
        public static bool NeedsReview(SavingsGoal goal, DateOnly today) =>
            goal.Kind == GoalKind.SinkingFund
            && goal.Status is GoalStatus.Active or GoalStatus.Paused
            && (goal.ReviewedOn ?? DateOnly.FromDateTime(goal.CreatedAt)).AddMonths(Savings.ReviewAfterMonths) <= today;

        public async Task<ServiceResult> SaveAsync(int? id, GoalFormViewModel form)
        {
            Account? account = null;

            if (form.AccountId != null)
            {
                account = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == form.AccountId);

                if (account == null)
                    return ServiceResult.Refused("Pick one of your accounts.");

                if (account.Currency != form.Currency)
                    return ServiceResult.Refused($"{account.Name} is in {account.Currency}, so the goal must be in {account.Currency} too.");
            }

            if (form.CoverMonths is < 1 or > Savings.MaxCoverMonths)
                return ServiceResult.Refused($"Pick from 1 to {Savings.MaxCoverMonths} months of cover.");

            var today = UserPreferences.Today;
            SavingsGoal? goal;
            var wasKind = GoalKind.Standard;

            if (id == null)
            {
                // Added once it has passed every check below.
                goal = new SavingsGoal { Status = GoalStatus.Active, ReviewedOn = today };
            }
            else
            {
                goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id);

                if (goal == null)
                    return ServiceResult.Missing();

                if (goal.Currency != form.Currency && await _context.GoalContributions.AnyAsync(c => c.GoalId == goal.Id))
                    return ServiceResult.Refused("The currency cannot change once money has been put towards the goal.");

                wasKind = goal.Kind;
            }

            // Empty kind, due date or cover keep what the goal has (older apps send none).
            var kind = form.Kind ?? (id == null ? GoalKind.Standard : goal.Kind);
            var due = kind == GoalKind.SinkingFund ? form.DueDate ?? goal.DueDate : null;

            if (kind == GoalKind.SinkingFund && due == null)
                return ServiceResult.Refused("A sinking fund needs the date the cost falls due.");

            if (kind == GoalKind.Emergency && (id == null || wasKind != GoalKind.Emergency) &&
                await _context.SavingsGoals.AnyAsync(g => g.Kind == GoalKind.Emergency && g.Id != goal.Id && g.Status != GoalStatus.Cancelled))
                return ServiceResult.Refused("You already have an emergency fund. Change that one, or cancel it first.");

            var target = Money.Round(form.TargetAmount);
            var date = kind == GoalKind.SinkingFund ? due : form.TargetDate;
            var oldDate = goal.Kind == GoalKind.SinkingFund ? goal.DueDate : goal.TargetDate;

            // Re-targeting keeps the history: the target and date before and after.
            if (id != null && (goal.TargetAmount != target || oldDate != date))
            {
                _context.GoalTargetChanges.Add(new GoalTargetChange
                {
                    Goal = goal,
                    ChangedOn = today,
                    OldTarget = goal.TargetAmount,
                    NewTarget = target,
                    OldDate = oldDate,
                    NewDate = date
                });

                goal.ReviewedOn = today;
            }

            // Moving a goal's money to another account: that account must hold it.
            if (id != null && account != null && goal.AccountId != account.Id)
            {
                var saved = await SavedAsync(goal.Id);

                if (saved > 0 && await EarmarkRoomAsync(account.Id, leaveOut: goal.Id) is { } room && saved > room.Free)
                    return ServiceResult.Refused(room.Refusal(saved, goal.Name));
            }

            if (id == null)
                _context.SavingsGoals.Add(goal);
            else
                goal.Status = form.Status;

            goal.Name = form.Name.Trim();
            goal.Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim();
            goal.TargetAmount = target;
            goal.Currency = form.Currency;
            goal.TargetDate = form.TargetDate;
            goal.AccountId = account?.Id;
            goal.Icon = GoalFormViewModel.Icons.Contains(form.Icon) ? form.Icon : "piggy-bank";
            goal.Kind = kind;
            goal.DueDate = due;
            goal.CoverMonths = kind == GoalKind.Emergency ? form.CoverMonths ?? goal.CoverMonths ?? Savings.DefaultCoverMonths : null;

            // An emergency fund sits first by default; any other new goal joins the end of the queue.
            var others = await _context.SavingsGoals.Where(g => g.Id != goal.Id).OrderBy(g => g.Order).ThenBy(g => g.Id).ToListAsync();

            if (kind == GoalKind.Emergency && wasKind != GoalKind.Emergency)
                Renumber([goal, .. others]);
            else if (id == null)
                Renumber([.. others, goal]);

            await _context.SaveChangesAsync();

            form.Id = goal.Id;

            return ServiceResult.Ok(id == null ? $"{goal.Name} was created." : $"{goal.Name} was updated.");
        }

        public async Task<ServiceResult> ContributeAsync(int goalId, ContributionFormViewModel form)
        {
            var goal = await _context.SavingsGoals.Include(g => g.Account).FirstOrDefaultAsync(g => g.Id == goalId);

            if (goal == null)
                return ServiceResult.Missing();

            var (contribution, error) = await PrepareAsync(goal, form);

            if (contribution == null)
                return ServiceResult.Refused(error!);

            // The contribution and its transfer are one change.
            await _context.SaveChangesAsync();

            var amount = Math.Abs(contribution.Amount);
            var message = form.Withdraw
                ? $"{Money.Format(amount, goal.Currency)} taken from {goal.Name}."
                : $"{Money.Format(amount, goal.Currency)} put towards {goal.Name}.";

            if (goal.Status == GoalStatus.Achieved && !form.Withdraw)
                message += " Goal reached!";

            return ServiceResult.Ok(message);
        }

        /// <summary>
        /// A contribution (or withdrawal) and its transfer, added to the
        /// context but not saved, with the goal's status brought up to
        /// date; or why it cannot be made. Contributing, a payday transfer
        /// and placing extra income all go through here.
        /// </summary>
        public async Task<(GoalContribution? Contribution, string? Error)> PrepareAsync(SavingsGoal goal, ContributionFormViewModel form)
        {
            if (form.Amount <= 0)
                return (null, "Enter an amount above zero.");

            var amount = Money.Round(form.Amount);
            var saved = await SavedAsync(goal.Id);

            if (form.Withdraw && amount > saved)
                return (null, $"Only {Money.Format(saved, goal.Currency)} has been put towards this goal.");

            // Earmarking money already in the goal's account: the goals held there never come to more than its balance.
            if (!form.Withdraw && form.OtherAccountId == null && goal.AccountId is { } held && await EarmarkRoomAsync(held) is { } room && amount > room.Free)
                return (null, room.Refusal(amount));

            TransactionInput? move = null;

            if (form.OtherAccountId != null)
            {
                if (form.OtherAccountId == goal.AccountId)
                    return (null, "Pick a different account from the goal's own.");

                var other = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == form.OtherAccountId && !a.IsAutomatic);

                if (other == null)
                    return (null, "Pick one of your accounts.");

                if (other.Currency != goal.Currency)
                {
                    return (null,
                        $"{other.Name} is in {other.Currency} and the goal is in {goal.Currency}. " +
                        "Record the exchange as a transfer first, then add the contribution.");
                }

                if (goal.AccountId == null)
                {
                    // Money set aside so far never left the person's accounts, so there is nothing to move back.
                    if (form.Withdraw)
                        return (null, "This goal's money is still in your accounts, so nothing moves back. Withdraw without picking an account.");

                    // Checked here, before the goal's account is opened, so a refused date leaves nothing behind.
                    if (form.Date < other.OpeningDate)
                        return (null, $"{other.Name} was opened on {other.OpeningDate:d MMM yyyy}; the date cannot be earlier.");

                    if (await OpenOwnAccountAsync(goal, other, form.Date, saved) is { } refused)
                        return (null, refused);
                }

                move = new TransactionInput
                {
                    Type = TransactionType.Transfer,
                    Date = form.Date,
                    Amount = amount,
                    AccountId = form.Withdraw ? goal.AccountId.Value : other.Id,
                    ToAccountId = form.Withdraw ? other.Id : goal.AccountId.Value,
                    Description = (form.Withdraw ? "From goal: " : "To goal: ") + goal.Name,
                    Notes = form.Notes
                };
            }

            LedgerResult? transfer = null;

            if (move != null)
            {
                transfer = await _ledger.BuildAsync(move);

                if (!transfer.Succeeded)
                    return (null, transfer.Error!);
            }

            var contribution = new GoalContribution
            {
                GoalId = goal.Id,
                Date = form.Date,
                Amount = form.Withdraw ? -amount : amount,
                Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim()
            };

            if (transfer?.Transaction != null)
                contribution.Transactions.Add(transfer.Transaction);

            _context.GoalContributions.Add(contribution);

            var newTotal = saved + contribution.Amount;

            if (goal.Status == GoalStatus.Active && newTotal >= goal.TargetAmount)
                goal.Status = GoalStatus.Achieved;
            else if (goal.Status == GoalStatus.Achieved && newTotal < goal.TargetAmount)
                goal.Status = GoalStatus.Active;

            return (contribution, null);
        }

        /// <summary>
        /// The first time money is moved into a goal that has no account,
        /// the goal gets a savings account of its own, so the account the
        /// money left goes down while net worth and saving stay right (a
        /// move, not spending). What was set aside before moves with it,
        /// from the same account, so the goal's account holds all it has
        /// saved. The account is saved now so the transfers can point at
        /// it; anything refused after that takes it away again.
        /// </summary>
        private async Task<string?> OpenOwnAccountAsync(SavingsGoal goal, Account from, DateOnly date, decimal saved)
        {
            var name = goal.Name.Trim() + " savings";

            var own = new Account
            {
                Name = name.Length > 80 ? name[..80] : name,
                Type = AccountType.Savings,
                Currency = goal.Currency,
                OpeningBalance = 0,
                OpeningDate = date
            };

            _context.Accounts.Add(own);
            goal.Account = own;
            await _context.SaveChangesAsync();

            if (saved <= 0)
                return null;

            var earlier = await _ledger.BuildAsync(new TransactionInput
            {
                Type = TransactionType.Transfer,
                Date = own.OpeningDate,
                Amount = saved,
                AccountId = from.Id,
                ToAccountId = own.Id,
                Description = "To goal: " + goal.Name + " (set aside before)"
            });

            if (earlier.Succeeded)
            {
                _context.Transactions.Add(earlier.Transaction!);
                return null;
            }

            goal.AccountId = null;
            goal.Account = null;
            _context.Accounts.Remove(own);
            await _context.SaveChangesAsync();

            return earlier.Error;
        }

        // ---------- Earmarks ----------

        /// <summary>
        /// What an account can still have set aside for goals: its balance
        /// less what the goals held in it already have (all of them, but the
        /// one left out with <paramref name="leaveOut"/>). Null when the
        /// account is not found.
        /// </summary>
        public async Task<EarmarkRoom?> EarmarkRoomAsync(int accountId, int? leaveOut = null)
        {
            var account = await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId);

            if (account == null)
                return null;

            var balance = await new BalanceService(_context).BalanceAsync(accountId) ?? 0;
            var earmarked = await _context.GoalContributions
                .Where(c => c.Goal!.AccountId == accountId && c.Goal.Status != GoalStatus.Cancelled && c.GoalId != leaveOut)
                .SumAsync(c => (decimal?)c.Amount) ?? 0;

            return new EarmarkRoom(account.Name, account.Currency, balance, earmarked);
        }

        /// <summary>
        /// Each account's money set aside for goals and what is not set
        /// aside: every savings account, and any other account a goal keeps
        /// its money in. Archived accounts only while a goal is held there.
        /// </summary>
        public static async Task<List<AccountEarmarks>> EarmarksAsync(ApplicationDbContext context, BalanceService balances)
        {
            var goals = await context.SavingsGoals.AsNoTracking()
                .Where(g => g.AccountId != null && g.Status != GoalStatus.Cancelled)
                .Select(g => new { g.Id, g.Name, AccountId = g.AccountId!.Value, g.Order, Saved = g.Contributions.Sum(c => (decimal?)c.Amount) ?? 0 })
                .ToListAsync();
            var held = goals.Select(g => g.AccountId).ToHashSet();

            return (await balances.BalancesAsync(includeArchived: true))
                .Where(b => held.Contains(b.Account.Id) || (b.Account.Type == AccountType.Savings && !b.Account.IsArchived))
                .Select(b =>
                {
                    var mine = goals.Where(g => g.AccountId == b.Account.Id && g.Saved != 0).OrderBy(g => g.Order).ThenBy(g => g.Id).ToList();
                    var earmarked = mine.Sum(g => g.Saved);
                    var free = Math.Max(0, b.Balance - earmarked);
                    var over = Math.Max(0, earmarked - b.Balance);
                    string M(decimal v) => Money.Format(v, b.Currency);

                    var text = mine.Count == 0
                        ? $"{M(b.Balance)} not set aside for any goal."
                        : over > 0
                            ? $"The goals held here come to {M(over)} more than the balance of {M(b.Balance)}. Take some back from a goal, or record the money coming back in."
                            : $"{M(earmarked)} set aside for goals; {M(free)} not set aside.";

                    return new AccountEarmarks(b.Account.Id, b.Account.Name, b.Account.Type, b.Currency, b.Balance, earmarked, free, over,
                        mine.Select(g => new Earmark(g.Id, g.Name, g.Saved)).ToList(), text);
                })
                .ToList();
        }

        // ---------- Order, pause and review ----------

        /// <summary>Numbers goals 0, 1, 2… in the order given.</summary>
        private static void Renumber(IEnumerable<SavingsGoal> ordered)
        {
            var i = 0;

            foreach (var g in ordered)
                g.Order = i++;
        }

        /// <summary>Moves a goal one place up (earlier) or down in the queue.</summary>
        public async Task<ServiceResult> MoveAsync(int id, bool up)
        {
            var goals = await _context.SavingsGoals.OrderBy(g => g.Order).ThenBy(g => g.Id).ToListAsync();
            var index = goals.FindIndex(g => g.Id == id);

            if (index < 0)
                return ServiceResult.Missing();

            var other = up ? index - 1 : index + 1;

            if (other >= 0 && other < goals.Count)
                (goals[index], goals[other]) = (goals[other], goals[index]);

            Renumber(goals);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{goals.First(g => g.Id == id).Name} moved {(up ? "up" : "down")}. Planned saving follows the new order.");
        }

        /// <summary>Puts the goals named first, in that order; the rest keep their places after them.</summary>
        public async Task<ServiceResult> ReorderAsync(IReadOnlyList<int> ids)
        {
            var goals = await _context.SavingsGoals.OrderBy(g => g.Order).ThenBy(g => g.Id).ToListAsync();

            if (ids.Distinct().Count() != ids.Count)
                return ServiceResult.Refused("A goal is named twice.");

            if (ids.Any(id => goals.All(g => g.Id != id)))
                return ServiceResult.Refused("Pick your own goals.");

            var named = ids.Select(id => goals.First(g => g.Id == id)).ToList();
            Renumber(named.Concat(goals.Where(g => !ids.Contains(g.Id))));
            await _context.SaveChangesAsync();

            return ServiceResult.Ok("The order was saved. Planned saving goes to the first goal, then the next.");
        }

        /// <summary>Pauses a goal (planned saving skips it) or starts it again.</summary>
        public async Task<ServiceResult> PauseAsync(int id, bool pause)
        {
            var goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id);

            if (goal == null)
                return ServiceResult.Missing();

            if (pause && goal.Status != GoalStatus.Active)
                return ServiceResult.Refused("Only an active goal can be paused.");

            if (!pause && goal.Status != GoalStatus.Paused)
                return ServiceResult.Refused("This goal is not paused.");

            goal.Status = pause ? GoalStatus.Paused : GoalStatus.Active;

            if (!pause && await SavedAsync(id) >= goal.TargetAmount)
                goal.Status = GoalStatus.Achieved;

            await _context.SaveChangesAsync();

            return ServiceResult.Ok(pause
                ? $"{goal.Name} is paused. Planned saving goes to the goals after it."
                : $"{goal.Name} is back in the queue.");
        }

        /// <summary>The person checked a sinking fund's amount still fits: the yearly prompt goes for a year.</summary>
        public async Task<ServiceResult> MarkReviewedAsync(int id, DateOnly today)
        {
            var goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id);

            if (goal == null)
                return ServiceResult.Missing();

            goal.ReviewedOn = today;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{goal.Name} was marked as checked. It asks again in a year.");
        }

        // ---------- Pay yourself first ----------

        /// <summary>
        /// Sets up (or changes) the goal's payday saving transfer: a bill
        /// that, when confirmed, puts the amount towards the goal (moving it
        /// from the account named into the goal's own, when it has one).
        /// It is never paid on its own.
        /// </summary>
        public async Task<(ServiceResult Result, int? BillId)> SetUpPaydayAsync(int goalId, PaydayTransferRequest request)
        {
            var goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == goalId);

            if (goal == null)
                return (ServiceResult.Missing(), null);

            if (goal.Status is GoalStatus.Cancelled or GoalStatus.Achieved)
                return (ServiceResult.Refused("This goal is not taking money now."), null);

            if (request.Amount <= 0)
                return (ServiceResult.Refused("Enter an amount above zero."), null);

            if (request.ReminderDays is < 0 or > 60)
                return (ServiceResult.Refused("Remind from 0 to 60 days before."), null);

            if (request.FromAccountId is { } fromId)
            {
                var from = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == fromId);

                if (from == null)
                    return (ServiceResult.Refused("Pick one of your accounts."), null);

                if (from.Currency != goal.Currency)
                    return (ServiceResult.Refused($"{from.Name} is in {from.Currency}; the goal is in {goal.Currency}."), null);

                if (from.Id == goal.AccountId)
                    return (ServiceResult.Refused("Pick the account your pay comes into, not the goal's own."), null);

                if (goal.AccountId == null)
                    return (ServiceResult.Refused("Link the goal to the account its money is kept in, so the transfer has somewhere to go. Or leave the account empty to only earmark it."), null);
            }

            var bill = await _context.Bills.FirstOrDefaultAsync(b => b.GoalId == goalId);

            if (bill == null)
            {
                bill = new Bill { GoalId = goalId, IsActive = true, Type = BillType.Other };
                _context.Bills.Add(bill);
            }

            bill.Name = $"Saving: {goal.Name}";
            bill.Amount = Money.Round(request.Amount);
            bill.Currency = goal.Currency;
            bill.CategoryId = null;
            bill.AccountId = request.FromAccountId;
            bill.Frequency = request.Frequency;
            bill.NextDueDate = request.NextDueDate;
            bill.ReminderDays = request.ReminderDays;
            bill.IsActive = true;
            bill.Notes = "Pay yourself first: confirm it on payday and it is put towards the goal.";

            await _context.SaveChangesAsync();

            return (ServiceResult.Ok($"A payday transfer of {Money.Format(bill.Amount, bill.Currency)} to {goal.Name} is set up from {bill.NextDueDate:d MMM yyyy}. It waits for you to confirm it each time."), bill.Id);
        }

        public async Task<ServiceResult> RemoveContributionAsync(int goalId, int contributionId)
        {
            var contribution = await _context.GoalContributions
                .Include(c => c.Transactions)
                .Include(c => c.Goal)
                .FirstOrDefaultAsync(c => c.Id == contributionId && c.GoalId == goalId);

            if (contribution == null)
                return ServiceResult.Missing();

            _context.Transactions.RemoveRange(contribution.Transactions);
            _context.GoalContributions.Remove(contribution);

            var goal = contribution.Goal!;
            var remaining = await SavedAsync(goalId) - contribution.Amount;

            if (goal.Status == GoalStatus.Achieved && remaining < goal.TargetAmount)
                goal.Status = GoalStatus.Active;

            await _context.SaveChangesAsync();

            return ServiceResult.Ok("The entry was removed" + (contribution.Transactions.Any() ? ", with its transfer." : "."));
        }

        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var goal = await _context.SavingsGoals
                .Include(g => g.Contributions).ThenInclude(c => c.Transactions)
                .FirstOrDefaultAsync(g => g.Id == id);

            if (goal == null)
                return ServiceResult.Missing();

            if (goal.Contributions.Any(c => c.Transactions.Any()))
            {
                return ServiceResult.Refused(
                    "Money was moved between accounts for this goal. Remove those entries first, or mark the goal " +
                    "cancelled to keep the history.");
            }

            _context.SavingsGoals.Remove(goal);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{goal.Name} was deleted.");
        }
    }
}
