using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>What a person (or another module) asks to record.</summary>
    public class TransactionInput
    {
        public TransactionType Type { get; set; }

        public DateOnly Date { get; set; }

        public string Description { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public int AccountId { get; set; }

        public int? ToAccountId { get; set; }

        /// <summary>For a transfer between currencies: what arrived.</summary>
        public decimal? ToAmount { get; set; }

        public int? CategoryId { get; set; }

        /// <summary>Who paid or was paid, by id; for income and expenses typed in.</summary>
        public int? CounterpartyId { get; set; }

        /// <summary>Or by name: found, else added. Ignored when CounterpartyId is set.</summary>
        public string? Counterparty { get; set; }

        /// <summary>Who in the household spent it, by id; expenses typed in only.</summary>
        public int? SpenderId { get; set; }

        /// <summary>Or by name: found, else added. Ignored when SpenderId is set. Neither: not recorded.</summary>
        public string? Spender { get; set; }

        /// <summary>
        /// An expense to someone with a standing arrangement marked as a
        /// request outside it (true) or not (false). Empty leaves an entry
        /// as it was; it is cleared when there is no arrangement.
        /// </summary>
        public bool? OutsideArrangement { get; set; }

        /// <summary>
        /// The project it belongs to (expenses, and a business project's
        /// income). Empty leaves an entry as it was; 0 takes it off.
        /// </summary>
        public int? ProjectId { get; set; }

        /// <summary>Or by name, when the id is unknown: a project of that name, else none.</summary>
        public string? Project { get; set; }

        /// <summary>
        /// Planned, unplanned or impulse (expenses typed in). Empty leaves
        /// an entry as it was; None takes the tag off.
        /// </summary>
        public TransactionIntent? Intent { get; set; }

        public string? Notes { get; set; }

        /// <summary>
        /// Who is making the change, for the edit history: "import",
        /// "undo" or "recurring"; empty for the website or the phone,
        /// worked out from the request.
        /// </summary>
        public string? Source { get; set; }

        /// <summary>A regular entry's occurrence this confirms (new entries only).</summary>
        public int? RecurringEntryId { get; set; }

        public DateOnly? RecurringDate { get; set; }

        /// <summary>Made by the Android app; see <see cref="Transaction.ClientId"/>.</summary>
        public Guid? ClientId { get; set; }
    }

    public record LedgerResult(bool Succeeded, string? Error, Transaction? Transaction)
    {
        /// <summary>The same ClientId was recorded before; nothing new was saved.</summary>
        public bool Repeated { get; init; }

        public static LedgerResult Fail(string error) => new(false, error, null);
    }

    /// <summary>
    /// The only way rows get into the ledger. It checks that each one
    /// makes sense — a positive amount, an account of the user's, the
    /// right kind of category, a transfer between two different
    /// accounts with both sides known — and takes the reporting
    /// snapshot. Balances are never touched: they follow from the rows.
    /// </summary>
    public class LedgerService
    {
        public const decimal MaxAmount = 9_999_999_999_999m;

        private readonly ApplicationDbContext _context;
        private readonly CurrencyService _currency;
        private readonly UserPreferences _preferences;
        private readonly ReceiptStorage _receipts;
        private readonly CurrentUser _currentUser;

        private readonly CounterpartyService _counterparties;
        private readonly HouseholdService _household;

        public LedgerService(
            ApplicationDbContext context,
            CurrencyService currency,
            UserPreferences preferences,
            ReceiptStorage receipts,
            CurrentUser currentUser,
            CounterpartyService counterparties,
            HouseholdService household)
        {
            _counterparties = counterparties;
            _household = household;
            _context = context;
            _currency = currency;
            _preferences = preferences;
            _receipts = receipts;
            _currentUser = currentUser;
        }

        public async Task<LedgerResult> CreateAsync(TransactionInput input, IFormFile? receipt = null)
        {
            if (await EarlierAsync(input.ClientId) is { } earlier)
                return new LedgerResult(true, null, earlier) { Repeated = true };

            var transaction = new Transaction
            {
                ClientId = input.ClientId,
                RecurringEntryId = input.RecurringEntryId,
                RecurringDate = input.RecurringEntryId == null ? null : input.RecurringDate
            };

            var error = await ApplyAsync(transaction, input, allowSystemTypes: false, existing: null);

            if (error != null)
                return LedgerResult.Fail(error);

            string? stored = null;

            if (receipt != null)
            {
                var saved = await _receipts.SaveAsync(receipt, _currentUser.RequiredUserId);

                if (saved.Error != null)
                    return LedgerResult.Fail(saved.Error);

                stored = saved.StoredName;
                transaction.ReceiptPath = stored;
                transaction.ReceiptFileName = Path.GetFileName(receipt.FileName);
                transaction.ReceiptContentType = saved.ContentType;
            }

            _context.Transactions.Add(transaction);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                if (stored != null)
                    _receipts.Delete(_currentUser.RequiredUserId, stored);

                // The same save arrived twice at once and the other won.
                if (input.ClientId != null && DbErrors.IsDuplicateKey(ex))
                {
                    _context.Entry(transaction).State = EntityState.Detached;

                    if (await EarlierAsync(input.ClientId) is { } winner)
                        return new LedgerResult(true, null, winner) { Repeated = true };
                }

                throw;
            }

            _context.TransactionChanges.Add(TransactionHistory.Created(transaction, Source(input)));
            await _context.SaveChangesAsync();

            return new LedgerResult(true, null, transaction);
        }

        /// <summary>"website" or "phone" from the request, unless the input names another source.</summary>
        private string Source(TransactionInput input) =>
            input.Source ?? (_currentUser.ViaApi ? "phone" : "website");

        private async Task<Transaction?> EarlierAsync(Guid? clientId) =>
            clientId == null
                ? null
                : await _context.Transactions.FirstOrDefaultAsync(t => t.ClientId == clientId);

        public async Task<ServiceResult> UpdateAsync(
            int id,
            TransactionInput input,
            IFormFile? receipt = null,
            bool removeReceipt = false)
        {
            var transaction = await _context.Transactions.FirstOrDefaultAsync(t => t.Id == id);

            if (transaction == null)
                return ServiceResult.Missing();

            if (transaction.IsLinked)
                return ServiceResult.Refused(LinkedMessage(transaction));

            var before = TransactionHistory.Snapshot(transaction);

            var snapshot = new Transaction
            {
                AccountId = transaction.AccountId,
                ToAccountId = transaction.ToAccountId,
                CategoryId = transaction.CategoryId,
                CounterpartyId = transaction.CounterpartyId,
                SpenderId = transaction.SpenderId
            };

            var error = await ApplyAsync(transaction, input, allowSystemTypes: false, existing: snapshot);

            if (error != null)
                return ServiceResult.Refused(error);

            var userId = _currentUser.RequiredUserId;
            var oldReceipt = transaction.ReceiptPath;
            string? newReceipt = null;

            if (receipt != null)
            {
                var saved = await _receipts.SaveAsync(receipt, userId);

                if (saved.Error != null)
                    return ServiceResult.Refused(saved.Error);

                newReceipt = saved.StoredName;
                transaction.ReceiptPath = newReceipt;
                transaction.ReceiptFileName = Path.GetFileName(receipt.FileName);
                transaction.ReceiptContentType = saved.ContentType;
            }
            else if (removeReceipt)
            {
                transaction.ReceiptPath = null;
                transaction.ReceiptFileName = null;
                transaction.ReceiptContentType = null;
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                if (newReceipt != null)
                    _receipts.Delete(userId, newReceipt);

                throw;
            }

            if (oldReceipt != null && oldReceipt != transaction.ReceiptPath)
                _receipts.Delete(userId, oldReceipt);

            var changes = await TransactionHistory.DiffAsync(_context, transaction.Id, before, TransactionHistory.Snapshot(transaction), Source(input));

            if (changes.Count > 0)
            {
                _context.TransactionChanges.AddRange(changes);

                // An imported entry given a new payer or category: remember it for the next import.
                if (input.Source != "undo" && changes.Any(c => c.Field is "CounterpartyId" or "CategoryId") &&
                    await _context.ImportRows.AnyAsync(r => r.TransactionId == transaction.Id))
                {
                    await MatchRuleService.LearnAsync(_context, transaction.Description, transaction.CounterpartyId, transaction.CategoryId);
                }

                await _context.SaveChangesAsync();
            }

            return ServiceResult.Ok("The transaction was updated.");
        }

        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var transaction = await _context.Transactions.FirstOrDefaultAsync(t => t.Id == id);

            if (transaction == null)
                return ServiceResult.Missing();

            if (transaction.IsLinked)
                return ServiceResult.Refused(LinkedMessage(transaction));

            var receipt = transaction.ReceiptPath;

            // What covered this entry goes with it: a goal gets back what was taken from it.
            var covers = await _context.Drawdowns
                .Include(d => d.GoalContribution)
                .Include(d => d.RepaidContribution)
                .Where(d => d.TransactionId == id)
                .ToListAsync();

            foreach (var cover in covers)
            {
                if (cover.RepaidContribution != null)
                    _context.GoalContributions.Remove(cover.RepaidContribution);

                if (cover.GoalContribution != null)
                    _context.GoalContributions.Remove(cover.GoalContribution);

                _context.Drawdowns.Remove(cover);
            }

            // A confirmed regular entry: when this was its latest occurrence, it is pending again.
            if (transaction.RecurringEntryId is { } recurringId && transaction.RecurringDate is { } occurrence &&
                await _context.RecurringEntries.FirstOrDefaultAsync(r => r.Id == recurringId) is { } recurring &&
                recurring.NextDate == Periods.Advance(occurrence, recurring.Frequency, Math.Max(1, recurring.Every)))
            {
                recurring.NextDate = occurrence;
            }

            // An imported row goes back to review.
            foreach (var row in await _context.ImportRows.Where(r => r.TransactionId == id).ToListAsync())
            {
                row.TransactionId = null;
                row.Status = ImportRowStatus.Waiting;
            }

            _context.Transactions.Remove(transaction);
            await _context.SaveChangesAsync();

            if (receipt != null)
                _receipts.Delete(_currentUser.RequiredUserId, receipt);

            return ServiceResult.Ok("The transaction was deleted. Balances and reports have been updated.");
        }

        /// <summary>
        /// Builds a ledger row for another module (bills, debts, goals)
        /// to attach to its own record and save alongside it.
        /// </summary>
        public async Task<LedgerResult> BuildAsync(TransactionInput input)
        {
            var transaction = new Transaction();

            var error = await ApplyAsync(transaction, input, allowSystemTypes: true, existing: null);

            return error == null
                ? new LedgerResult(true, null, transaction)
                : LedgerResult.Fail(error);
        }

        /// <summary>
        /// The account entries fall into when none was chosen: made once, in the
        /// reporting currency, opening at nothing from long ago so no date is
        /// refused. It is hidden from every account list and from net worth.
        /// </summary>
        private async Task<Account> AutomaticAccountAsync()
        {
            var account = await _context.Accounts.FirstOrDefaultAsync(a => a.IsAutomatic);

            if (account != null)
                return account;

            var settings = await _context.UserSettings.FirstOrDefaultAsync();

            account = new Account
            {
                Name = "Cash",
                Type = AccountType.Cash,
                Currency = settings?.ReportingCurrency ?? Currency.USD,
                OpeningBalance = 0,
                OpeningDate = new DateOnly(1970, 1, 1),
                IsAutomatic = true
            };

            _context.Accounts.Add(account);
            await _context.SaveChangesAsync();

            return account;
        }

        /// <summary>
        /// Checks the request and copies it onto the row. Returns why it
        /// was refused, or null when the row is ready to save.
        /// <paramref name="existing"/> carries the row's earlier account
        /// and category, which may stay even if since archived.
        /// </summary>
        private async Task<string?> ApplyAsync(
            Transaction target,
            TransactionInput input,
            bool allowSystemTypes,
            Transaction? existing)
        {
            if (!allowSystemTypes && input.Type is TransactionType.DebtIn or TransactionType.DebtOut)
                return "Debt payments are recorded from Debts & Loans.";

            if (string.IsNullOrWhiteSpace(input.Description))
                return "Enter a description.";

            if (input.Amount <= 0)
                return "Enter an amount above zero. Whether money comes in or goes out follows from the type.";

            if (input.Amount > MaxAmount)
                return "That amount is too large.";

            // An account is optional. With none given, the entry goes to a quiet
            // automatic one (a transfer is the exception: it moves money between
            // two accounts, so it needs both).
            if (input.AccountId <= 0 && input.Type == TransactionType.Transfer)
                return "A transfer needs two accounts. Pick the one the money comes from.";

            var account = input.AccountId <= 0
                ? await AutomaticAccountAsync()
                : await _context.Accounts.FirstOrDefaultAsync(a => a.Id == input.AccountId);

            if (account == null)
                return "Pick one of your accounts.";

            if (account.IsArchived && existing?.AccountId != account.Id)
                return $"{account.Name} is archived. Restore it first to record new money against it.";

            if (input.Date < account.OpeningDate)
                return $"{account.Name} was opened on {account.OpeningDate:d MMM yyyy}; the date cannot be earlier.";

            target.Type = input.Type;
            target.Date = input.Date;
            target.Description = input.Description.Trim();
            target.Amount = Money.Round(input.Amount);
            target.AccountId = account.Id;
            target.Currency = account.Currency;
            target.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();

            if (input.Type == TransactionType.Transfer)
            {
                if (input.ToAccountId == null)
                    return "Pick the account the money goes to.";

                if (input.ToAccountId == account.Id)
                    return "A transfer needs two different accounts.";

                var to = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == input.ToAccountId);

                if (to == null)
                    return "Pick one of your accounts to transfer to.";

                if (to.IsArchived && existing?.ToAccountId != to.Id)
                    return $"{to.Name} is archived. Restore it first to transfer into it.";

                if (input.Date < to.OpeningDate)
                    return $"{to.Name} was opened on {to.OpeningDate:d MMM yyyy}; the date cannot be earlier.";

                target.ToAccountId = to.Id;
                target.CategoryId = null;
                target.CounterpartyId = null;
                target.Party = null;
                target.OutsideArrangement = null;
                target.SpenderId = null;
                target.Spender = null;
                target.ProjectId = null;
                target.Project = null;
                target.Intent = null;

                if (to.Currency == account.Currency)
                {
                    target.ToAmount = target.Amount;
                    target.TransferRate = null;
                }
                else
                {
                    if (input.ToAmount is not > 0)
                    {
                        return $"{account.Name} is in {account.Currency} and {to.Name} is in {to.Currency}. " +
                               $"Enter how much {to.Currency} arrived, so the conversion is recorded.";
                    }

                    if (input.ToAmount > MaxAmount)
                        return "The amount received is too large.";

                    target.ToAmount = Money.Round(input.ToAmount.Value);
                    target.TransferRate = Math.Round(target.ToAmount.Value / target.Amount, 8);
                }
            }
            else
            {
                target.ToAccountId = null;
                target.ToAmount = null;
                target.TransferRate = null;

                if (input.Type is TransactionType.Income or TransactionType.Expense)
                {
                    var kind = input.Type == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;

                    if (input.CategoryId == null)
                        return $"Pick an {kind.ToString().ToLower()} category.";

                    var category = await _context.Categories.FirstOrDefaultAsync(c => c.Id == input.CategoryId);

                    if (category == null)
                        return "Pick one of your categories.";

                    if (category.Kind != kind)
                    {
                        return $"{category.Name} is an {category.Kind.ToString().ToLower()} category; " +
                               $"pick an {kind.ToString().ToLower()} one.";
                    }

                    if (!category.IsActive && existing?.CategoryId != category.Id)
                        return $"{category.Name} has been deactivated. Pick another category or activate it again.";

                    target.CategoryId = category.Id;

                    // Built for another module (a debt's interest), the caller names who.
                    if (!allowSystemTypes)
                    {
                        var (party, problem) = await _counterparties.ResolveAsync(input.CounterpartyId, input.Counterparty);

                        if (problem != null)
                            return problem;

                        if (party != null && !party.IsActive && existing?.CounterpartyId != party.Id && input.CounterpartyId != null)
                            return $"{party.Name} is hidden from the pickers. Show them again first, or pick someone else.";

                        // A new one has no id until saved: the link goes by the record.
                        if (party == null)
                        {
                            target.Party = null;
                            target.CounterpartyId = null;
                        }
                        else
                        {
                            target.Party = party;
                        }
                    }

                    // "Outside the usual arrangement" is for spending to someone who has one.
                    if (!allowSystemTypes && input.Type == TransactionType.Expense && target.Party is { Id: > 0 } payee
                        && await _context.Arrangements.AnyAsync(a => a.CounterpartyId == payee.Id))
                    {
                        if (input.OutsideArrangement != null)
                            target.OutsideArrangement = input.OutsideArrangement;
                    }
                    else
                    {
                        target.OutsideArrangement = null;
                    }

                    // Planned, unplanned or impulse: spending typed in only, and only as chosen.
                    if (!allowSystemTypes && input.Type == TransactionType.Expense)
                    {
                        if (input.Intent is { } intent)
                        {
                            if (!Enum.IsDefined(intent))
                                return "Pick planned, unplanned or impulse, or leave it empty.";

                            target.Intent = intent == TransactionIntent.None ? null : intent;
                        }
                    }
                    else
                    {
                        target.Intent = null;
                    }

                    // Only spending has a spender, and only one a person typed in.
                    // None given is "not recorded": nobody is assumed.
                    if (!allowSystemTypes && input.Type == TransactionType.Expense)
                    {
                        var (spender, problem) = await _household.ResolveAsync(input.SpenderId, input.Spender);

                        if (problem != null)
                            return problem;

                        if (spender != null && !spender.IsActive && existing?.SpenderId != spender.Id && input.SpenderId != null)
                            return $"{spender.Name} is hidden from the pickers. Show them again first, or pick someone else.";

                        target.Spender = spender;

                        if (spender == null)
                            target.SpenderId = null;
                    }
                    else
                    {
                        target.Spender = null;
                        target.SpenderId = null;
                    }

                    // Spending, or a business project's sales; only on entries typed in.
                    if (allowSystemTypes)
                    {
                        target.Project = null;
                        target.ProjectId = null;
                    }
                    else if (await ProjectAsync(target, input) is { } problem)
                    {
                        return problem;
                    }
                }
                else
                {
                    target.CategoryId = input.CategoryId;
                    target.Spender = null;
                    target.SpenderId = null;
                    target.Project = null;
                    target.ProjectId = null;
                    target.Intent = null;
                }
            }

            var settings = await _preferences.GetAsync();

            CurrencyService.Snapshot(target, settings.ReportingCurrency, await _currency.LoadAsync());

            return null;
        }

        /// <summary>
        /// The intent last chosen for each expense category (newest entry
        /// first), for the web form's suggestion. Only what was chosen:
        /// a category never tagged has none.
        /// </summary>
        public static async Task<Dictionary<int, TransactionIntent>> IntentsByCategoryAsync(ApplicationDbContext context)
        {
            var tagged = await context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.Intent != null && t.CategoryId != null)
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.Id)
                .Select(t => new { CategoryId = t.CategoryId!.Value, Intent = t.Intent!.Value })
                .Take(1000)
                .ToListAsync();

            var last = new Dictionary<int, TransactionIntent>();

            foreach (var t in tagged)
                last.TryAdd(t.CategoryId, t.Intent);

            return last;
        }

        /// <summary>
        /// Puts an income or expense on its project, keeps the one it had
        /// when none is named, or takes it off (0). A name is used when the
        /// id is unknown (an entry the phone kept while a project was
        /// renamed or removed); a name that matches none leaves it off,
        /// so an entry made offline is never lost over its tag.
        /// </summary>
        private async Task<string?> ProjectAsync(Transaction target, TransactionInput input)
        {
            Project? project = null;
            var name = input.Project?.Trim();

            if (input.ProjectId == 0)
            {
                target.Project = null;
                target.ProjectId = null;
                return null;
            }

            if (input.ProjectId != null)
            {
                project = await _context.Projects.FirstOrDefaultAsync(p => p.Id == input.ProjectId);

                if (project == null && string.IsNullOrEmpty(name))
                    return "Pick one of your projects.";
            }

            if (project == null && !string.IsNullOrEmpty(name))
            {
                var key = name.ToLower();
                project = await _context.Projects.FirstOrDefaultAsync(p => p.Name.ToLower() == key);

                if (project == null)
                {
                    target.Project = null;
                    target.ProjectId = null;
                    return null;
                }
            }

            if (project == null)
            {
                // Nothing named: an edit keeps its project, while it still fits the type.
                if (target.ProjectId is { } kept)
                {
                    var kind = await _context.Projects.Where(p => p.Id == kept).Select(p => p.Kind).FirstOrDefaultAsync();

                    if (!Contracts.Projects.Takes(kind ?? ProjectKind.Personal, input.Type))
                    {
                        target.Project = null;
                        target.ProjectId = null;
                    }
                }

                return null;
            }

            if (!Contracts.Projects.Takes(project.Kind ?? ProjectKind.Personal, input.Type))
                return $"{project.Name} is a personal project, so it only takes spending. Make it a business project to record its sales, or leave the project out.";

            target.Project = project;
            target.ProjectId = project.Id;
            return null;
        }

        public static string LinkedMessage(Transaction t) =>
            t.BillPaymentId != null
                ? "This payment was recorded from Bills. Change or undo it there, so the bill stays right."
                : t.GoalContributionId != null
                    ? "This was recorded from a savings goal. Change or remove the contribution there."
                    : "This was recorded from Debts & Loans. Change or remove the payment there, so the balance owed stays right.";
    }

    public static class DatabaseTransactions
    {
        /// <summary>
        /// Runs work that writes several rows as one database
        /// transaction, retried as a whole if the connection drops.
        /// </summary>
        public static Task<T> InTransactionAsync<T>(this ApplicationDbContext context, Func<Task<T>> work)
        {
            var strategy = context.Database.CreateExecutionStrategy();

            return strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await context.Database.BeginTransactionAsync();

                var result = await work();

                await transaction.CommitAsync();

                return result;
            });
        }
    }
}
