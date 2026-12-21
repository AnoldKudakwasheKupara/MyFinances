using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Regular entries: salary, rent, subscriptions, regular support. Each
    /// is a template that waits on its next date as a pending item. Nothing
    /// is posted until the person confirms it (as it is, or changed), and
    /// skipping moves it on without recording anything. One ledger row per
    /// occurrence at most: the database refuses a second.
    ///
    /// Bills stay as they are (expenses with payment history and
    /// reminders); a regular entry is the lighter, general form that also
    /// covers income, transfers and support, with payer, member and project.
    /// </summary>
    public class RecurringService
    {
        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;
        private readonly CounterpartyService _counterparties;

        public RecurringService(ApplicationDbContext context, LedgerService ledger, CounterpartyService counterparties)
        {
            _context = context;
            _ledger = ledger;
            _counterparties = counterparties;
        }

        private IQueryable<RecurringEntry> Query() => _context.RecurringEntries.AsNoTracking()
            .Include(r => r.Account).Include(r => r.ToAccount).Include(r => r.Category)
            .Include(r => r.Party).Include(r => r.Spender).Include(r => r.Project);

        public static DateOnly Next(RecurringEntry r, DateOnly from) => Periods.Advance(from, r.Frequency, Math.Max(1, r.Every));

        /// <summary>How many occurrences are waiting up to today.</summary>
        public static int DueCount(RecurringEntry r, DateOnly today)
        {
            if (!r.IsActive || r.NextDate > today)
                return 0;

            var n = 0;

            for (var d = r.NextDate; d <= today && (r.EndDate == null || d <= r.EndDate) && n < 60; d = Next(r, d))
                n++;

            return n;
        }

        public static bool Ended(RecurringEntry r) => r.EndDate is { } end && r.NextDate > end;

        public static RecurringEntryResponse Map(RecurringEntry r, DateOnly today)
        {
            var due = r.IsActive && !Ended(r) && r.NextDate <= today;

            return new RecurringEntryResponse(
                r.Id, r.Name, r.Type, r.Amount, r.Account?.Currency ?? Currency.USD,
                r.AccountId, r.Account?.Name, r.ToAccountId, r.ToAccount?.Name,
                r.CategoryId, r.Category?.Name, r.Category?.Icon,
                r.CounterpartyId, r.Party?.Name, r.SpenderId, r.Spender?.Name, r.ProjectId, r.Project?.Name,
                r.Frequency, Math.Max(1, r.Every), Capture.Schedule(r.Frequency, r.Every),
                r.NextDate, r.EndDate, r.IsActive && !Ended(r), r.Notes,
                due, r.NextDate.DayNumber - today.DayNumber, due ? DueCount(r, today) : 0);
        }

        public async Task<List<RecurringEntryResponse>> ListAsync(DateOnly today) =>
            (await Query().OrderByDescending(r => r.IsActive).ThenBy(r => r.NextDate).ThenBy(r => r.Name).ToListAsync())
                .Select(r => Map(r, today))
                .OrderByDescending(r => r.IsActive)
                .ThenBy(r => r.NextDate)
                .ToList();

        public async Task<RecurringEntryResponse?> GetAsync(int id, DateOnly today) =>
            await Query().FirstOrDefaultAsync(r => r.Id == id) is { } r ? Map(r, today) : null;

        /// <summary>What waits to be confirmed (from its date) and what comes in the next week.</summary>
        public async Task<RecurringPendingResponse> PendingAsync(DateOnly today)
        {
            var ahead = today.AddDays(Capture.ComingUpDays);
            var active = (await Query().Where(r => r.IsActive && r.NextDate <= ahead).OrderBy(r => r.NextDate).ToListAsync())
                .Where(r => !Ended(r))
                .Select(r => Map(r, today))
                .ToList();

            var due = active.Where(r => r.IsDue).ToList();

            return new RecurringPendingResponse(due, active.Where(r => !r.IsDue).ToList(), due.Count);
        }

        public async Task<int> CountDueAsync(DateOnly today) =>
            (await _context.RecurringEntries.AsNoTracking().Where(r => r.IsActive && r.NextDate <= today).ToListAsync())
                .Count(r => !Ended(r));

        public async Task<(ServiceResult Result, int? Id)> SaveAsync(int? id, RecurringEntryRequest request)
        {
            var name = request.Name?.Trim() ?? string.Empty;

            if (name.Length == 0)
                return (ServiceResult.Refused("Give it a name, such as Salary or Rent."), null);

            if (name.Length > 100)
                return (ServiceResult.Refused("Keep the name to 100 characters."), null);

            if (request.Type is not (TransactionType.Income or TransactionType.Expense or TransactionType.Transfer))
                return (ServiceResult.Refused("A regular entry is money in, money out or a transfer."), null);

            if (request.Amount <= 0 || request.Amount > LedgerService.MaxAmount)
                return (ServiceResult.Refused("Enter an amount above zero."), null);

            if (request.Every is < 1 or > 12)
                return (ServiceResult.Refused("Repeat every 1 to 12 periods."), null);

            if (!Enum.IsDefined(request.Frequency))
                return (ServiceResult.Refused("Pick how often it comes."), null);

            if (request.EndDate != null && request.EndDate < request.NextDate)
                return (ServiceResult.Refused("The end date cannot be before the next date."), null);

            // An account is optional; only a transfer needs two.
            if (request.AccountId <= 0 && request.Type == TransactionType.Transfer)
                return (ServiceResult.Refused("A transfer needs two accounts. Pick the one the money comes from."), null);

            var account = request.AccountId <= 0
                ? await AutomaticAccount.GetAsync(_context, request.NextDate)
                : await _context.Accounts.FirstOrDefaultAsync(a => a.Id == request.AccountId);

            if (account == null)
                return (ServiceResult.Refused("Pick one of your accounts."), null);

            RecurringEntry? entry;

            if (id == null)
            {
                if (account.IsArchived)
                    return (ServiceResult.Refused($"{account.Name} is archived. Pick another account."), null);

                entry = new RecurringEntry { IsActive = true };
                _context.RecurringEntries.Add(entry);
            }
            else
            {
                entry = await _context.RecurringEntries.FirstOrDefaultAsync(r => r.Id == id);

                if (entry == null)
                    return (ServiceResult.Missing(), null);

                entry.IsActive = request.IsActive;
            }

            entry.Name = name;
            entry.Type = request.Type;
            entry.Amount = Money.Round(request.Amount);
            entry.AccountId = account.Id;
            entry.Frequency = request.Frequency;
            entry.Every = request.Every;
            entry.NextDate = request.NextDate;
            entry.EndDate = request.EndDate;
            entry.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            entry.ToAccountId = null;
            entry.CategoryId = null;
            entry.CounterpartyId = null;
            entry.Party = null;
            entry.SpenderId = null;
            entry.ProjectId = null;

            if (request.Type == TransactionType.Transfer)
            {
                var to = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == request.ToAccountId);

                if (to == null || to.Id == account.Id)
                    return (ServiceResult.Refused("Pick a different account for the money to go to."), null);

                if (to.Currency != account.Currency)
                    return (ServiceResult.Refused($"{account.Name} is in {account.Currency} and {to.Name} in {to.Currency}. A regular transfer needs one currency; record this one as you go."), null);

                entry.ToAccountId = to.Id;
            }
            else
            {
                var kind = request.Type == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;
                var category = await _context.Categories.FirstOrDefaultAsync(c => c.Id == request.CategoryId);

                if (category == null || category.Kind != kind)
                    return (ServiceResult.Refused($"Pick an {kind.ToString().ToLower()} category."), null);

                entry.CategoryId = category.Id;

                var (party, problem) = await _counterparties.ResolveAsync(request.CounterpartyId, request.Counterparty,
                    request.Type == TransactionType.Income ? CounterpartyKind.Employer : CounterpartyKind.Person);

                if (problem != null)
                    return (ServiceResult.Refused(problem), null);

                entry.Party = party;

                if (request.Type == TransactionType.Expense && request.SpenderId != null)
                {
                    if (!await _context.HouseholdMembers.AnyAsync(m => m.Id == request.SpenderId))
                        return (ServiceResult.Refused("Pick someone in your household."), null);

                    entry.SpenderId = request.SpenderId;
                }

                if (request.ProjectId is { } projectId and > 0)
                {
                    var project = await _context.Projects.FirstOrDefaultAsync(p => p.Id == projectId);

                    if (project == null)
                        return (ServiceResult.Refused("Pick one of your projects."), null);

                    if (!Projects.Takes(project.Kind ?? ProjectKind.Personal, request.Type))
                        return (ServiceResult.Refused($"{project.Name} is a personal project, so it only takes spending."), null);

                    entry.ProjectId = project.Id;
                }
            }

            await _context.SaveChangesAsync();

            return (ServiceResult.Ok(id == null
                ? $"{entry.Name} was added. It will wait for you to confirm it on {entry.NextDate:d MMM yyyy}."
                : $"{entry.Name} was updated."), entry.Id);
        }

        /// <summary>
        /// Writes one occurrence to the ledger, as it is or with the changes
        /// given, and moves the entry on. The date guards against a second
        /// tap landing on the next occurrence.
        /// </summary>
        public async Task<(ServiceResult Result, int? TransactionId)> ConfirmAsync(int id, RecurringConfirmRequest request)
        {
            // The same confirmation sent again (the phone's outbox): the first one's entry.
            if (request.ClientId is { } clientId &&
                await _context.Transactions.Where(t => t.ClientId == clientId).Select(t => (int?)t.Id).FirstOrDefaultAsync() is { } earlier)
            {
                return (ServiceResult.Ok("Already recorded."), earlier);
            }

            var entry = await _context.RecurringEntries.Include(r => r.Party).FirstOrDefaultAsync(r => r.Id == id);

            if (entry == null)
                return (ServiceResult.Missing(), null);

            if (!entry.IsActive || Ended(entry))
                return (ServiceResult.Refused($"{entry.Name} is paused or has ended. Turn it back on to confirm it."), null);

            if (request.Date != entry.NextDate)
                return (ServiceResult.Refused($"The {request.Date:d MMM yyyy} occurrence was already confirmed or skipped. Next is {entry.NextDate:d MMM yyyy}."), null);

            if (request.Amount is <= 0)
                return (ServiceResult.Refused("Enter an amount above zero."), null);

            var occurrence = entry.NextDate;
            entry.NextDate = Next(entry, occurrence);

            LedgerResult result;

            try
            {
                result = await _ledger.CreateAsync(new TransactionInput
            {
                Type = entry.Type,
                Date = request.PostedOn ?? occurrence,
                Description = entry.Name,
                Amount = request.Amount ?? entry.Amount,
                AccountId = request.AccountId ?? entry.AccountId,
                ToAccountId = entry.ToAccountId,
                CategoryId = request.CategoryId ?? entry.CategoryId,
                CounterpartyId = request.CounterpartyId ?? entry.CounterpartyId,
                SpenderId = entry.SpenderId,
                ProjectId = entry.ProjectId,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? entry.Notes : request.Notes,
                ClientId = request.ClientId,
                Source = "recurring",
                RecurringEntryId = entry.Id,
                RecurringDate = occurrence
            });
            }
            catch (DbUpdateException ex) when (DbErrors.IsDuplicateKey(ex))
            {
                // Two taps raced: the unique index let only one through.
                _context.ChangeTracker.Clear();
                return (ServiceResult.Refused($"The {occurrence:d MMM yyyy} occurrence was already confirmed."), null);
            }

            if (!result.Succeeded)
            {
                entry.NextDate = occurrence;
                return (ServiceResult.Refused(result.Error!), null);
            }

            var amount = Money.Format(result.Transaction!.Amount, result.Transaction.Currency);

            return (ServiceResult.Ok(
                $"{entry.Name}: {amount} recorded for {occurrence:d MMM yyyy}." +
                (Ended(entry) ? " That was the last one." : $" Next on {entry.NextDate:d MMM yyyy}.")), result.Transaction.Id);
        }

        /// <summary>Moves past one occurrence without recording anything.</summary>
        public async Task<ServiceResult> SkipAsync(int id, RecurringSkipRequest request)
        {
            var entry = await _context.RecurringEntries.FirstOrDefaultAsync(r => r.Id == id);

            if (entry == null)
                return ServiceResult.Missing();

            if (request.Date != entry.NextDate)
                return ServiceResult.Refused($"The {request.Date:d MMM yyyy} occurrence was already confirmed or skipped. Next is {entry.NextDate:d MMM yyyy}.");

            var skipped = entry.NextDate;
            entry.NextDate = Next(entry, skipped);

            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"Skipped {entry.Name} on {skipped:d MMM yyyy}. Nothing was recorded." +
                (Ended(entry) ? " That was the last one." : $" Next on {entry.NextDate:d MMM yyyy}."));
        }

        /// <summary>Deletes the template; entries it already wrote stay in the ledger.</summary>
        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var entry = await _context.RecurringEntries.FirstOrDefaultAsync(r => r.Id == id);

            if (entry == null)
                return ServiceResult.Missing();

            _context.RecurringEntries.Remove(entry);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{entry.Name} was deleted. Entries already recorded from it stay.");
        }
    }
}
