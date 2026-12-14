using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.ViewModels;

namespace MyFinances.Services
{
    public record DebtStanding(Debt Debt, decimal PrincipalPaid, decimal InterestPaid)
    {
        public decimal Outstanding => Math.Max(0, Debt.OriginalAmount - PrincipalPaid);

        public decimal Percent => Debt.OriginalAmount <= 0 ? 100 : Math.Round(PrincipalPaid / Debt.OriginalAmount * 100, 1);

        public bool IsOverdue =>
            Debt.Status == DebtStatus.Active &&
            Outstanding > 0 &&
            Debt.DueDate != null &&
            Debt.DueDate.Value < UserPreferences.Today;
    }

    /// <summary>
    /// Money owed and owing. The balance outstanding is the original
    /// amount less principal repaid, never typed in.
    ///
    /// A payment splits principal from interest. Principal moves money
    /// between an account and the debt, so it is neither income nor
    /// spending; interest is a cost when you owe and earnings when you
    /// are owed. A payment made without an account touches only the
    /// debt, for money already recorded in the ledger, so nothing is
    /// counted twice.
    /// </summary>
    public class DebtService
    {
        public const string InterestPaidCategory = "Loan Repayments";
        public const string InterestEarnedCategory = "Interest";

        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;
        private readonly CounterpartyService _counterparties;

        public DebtService(ApplicationDbContext context, LedgerService ledger, CounterpartyService counterparties)
        {
            _context = context;
            _ledger = ledger;
            _counterparties = counterparties;
        }

        public async Task<List<DebtStanding>> ListAsync()
        {
            var debts = await _context.Debts
                .AsNoTracking()
                .OrderBy(d => d.Status)
                .ThenBy(d => d.DueDate)
                .ThenBy(d => d.Counterparty)
                .ToListAsync();

            var paid = await _context.DebtPayments
                .GroupBy(p => p.DebtId)
                .Select(g => new { g.Key, Principal = g.Sum(p => p.Principal), Interest = g.Sum(p => p.Interest) })
                .ToDictionaryAsync(x => x.Key);

            return debts
                .Select(d => paid.TryGetValue(d.Id, out var p)
                    ? new DebtStanding(d, p.Principal, p.Interest)
                    : new DebtStanding(d, 0, 0))
                .ToList();
        }

        public async Task<DebtStanding?> StandingAsync(int id) =>
            (await ListAsync()).FirstOrDefault(s => s.Debt.Id == id);

        public async Task<ServiceResult> CreateAsync(DebtFormViewModel form)
        {
            var debt = new Debt { Status = DebtStatus.Active };
            Copy(form, debt);
            debt.Party = await _counterparties.FindOrAddAsync(debt.Counterparty, CounterpartyService.KindFor(debt.Type));

            if (form.DisbursementAccountId != null)
            {
                var opening = await _ledger.BuildAsync(new TransactionInput
                {
                    // Borrowing brings money in; lending sends it out.
                    Type = form.Direction == DebtDirection.IOwe ? TransactionType.DebtIn : TransactionType.DebtOut,
                    Date = form.StartDate,
                    Amount = form.OriginalAmount,
                    AccountId = form.DisbursementAccountId.Value,
                    Description = (form.Direction == DebtDirection.IOwe ? "Borrowed from " : "Lent to ") + form.Counterparty.Trim()
                });

                if (!opening.Succeeded)
                    return ServiceResult.Refused(opening.Error!);

                if (opening.Transaction!.Currency != form.Currency)
                    return ServiceResult.Refused("The account must be in the same currency as the debt.");

                opening.Transaction.Party = debt.Party;

                debt.Transactions.Add(opening.Transaction);
            }

            _context.Debts.Add(debt);
            await _context.SaveChangesAsync();

            form.Id = debt.Id;

            return ServiceResult.Ok($"{debt.Description} was added.");
        }

        public async Task<ServiceResult> UpdateAsync(int id, DebtFormViewModel form)
        {
            var debt = await _context.Debts.Include(d => d.Transactions).FirstOrDefaultAsync(d => d.Id == id);

            if (debt == null)
                return ServiceResult.Missing();

            var principalPaid = await _context.DebtPayments.Where(p => p.DebtId == id).SumAsync(p => (decimal?)p.Principal) ?? 0;

            if (form.OriginalAmount < principalPaid)
                return ServiceResult.Refused($"{Money.Format(principalPaid, debt.Currency)} has already been repaid, so the amount cannot be less.");

            if (debt.Currency != form.Currency && (principalPaid > 0 || debt.Transactions.Any()))
                return ServiceResult.Refused("The currency cannot change once money has moved for this debt.");

            if (debt.Direction != form.Direction && debt.Transactions.Any())
                return ServiceResult.Refused("Whether you owe or are owed cannot change once money has moved for this debt.");

            if (debt.Transactions.Any() && debt.OriginalAmount != form.OriginalAmount)
            {
                // The money that changed hands at the start follows the amount.
                foreach (var t in debt.Transactions)
                {
                    t.Amount = Money.Round(form.OriginalAmount);
                    t.ReportingAmount = t.ReportingRate == null ? null : Money.Round(t.Amount * t.ReportingRate.Value);
                }
            }

            var oldName = debt.Counterparty;

            Copy(form, debt);
            debt.Status = form.Status;

            var relink = debt.CounterpartyId == null ||
                Contracts.Counterparties.Normalize(oldName) != Contracts.Counterparties.Normalize(debt.Counterparty);

            if (relink)
            {
                debt.Party = await _counterparties.FindOrAddAsync(debt.Counterparty, CounterpartyService.KindFor(debt.Type));

                foreach (var t in debt.Transactions)
                    t.Party = debt.Party;
            }

            await _context.InTransactionAsync(async () =>
            {
                await _context.SaveChangesAsync();

                // Repayments and their interest follow the debt to its new name.
                if (relink)
                {
                    var partyId = debt.Party!.Id;

                    await _context.Transactions
                        .Where(t => t.DebtPayment != null && t.DebtPayment.DebtId == id)
                        .ExecuteUpdateAsync(u => u.SetProperty(t => t.CounterpartyId, partyId));
                }

                return true;
            });

            return ServiceResult.Ok("The debt was updated.");
        }

        public async Task<ServiceResult> PayAsync(int id, DebtPaymentFormViewModel form)
        {
            var standing = await StandingAsync(id);

            if (standing == null)
                return ServiceResult.Missing();

            var debt = await _context.Debts.FirstAsync(d => d.Id == id);

            var principal = Money.Round(form.Principal);
            var interest = Money.Round(form.Interest);

            if (principal < 0 || interest < 0 || principal + interest <= 0)
                return ServiceResult.Refused("Enter the principal, the interest, or both.");

            // Paid more than is owed: the debt settles at what was owed and the
            // extra is interest on it, income when lent and an expense when borrowed.
            var extra = Math.Max(0, principal - standing.Outstanding);
            principal -= extra;
            interest += extra;

            var payment = new DebtPayment
            {
                DebtId = id,
                Date = form.Date,
                Principal = principal,
                Interest = interest,
                AccountId = form.AccountId,
                Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim()
            };

            if (form.AccountId != null)
            {
                var account = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == form.AccountId);

                if (account == null)
                    return ServiceResult.Refused("Pick one of your accounts.");

                if (account.Currency != debt.Currency)
                    return ServiceResult.Refused($"{account.Name} is in {account.Currency}; this debt is in {debt.Currency}.");

                var iOwe = debt.Direction == DebtDirection.IOwe;
                var label = (iOwe ? "Repayment to " : "Repayment from ") + debt.Counterparty;

                if (principal > 0)
                {
                    var row = await _ledger.BuildAsync(new TransactionInput
                    {
                        Type = iOwe ? TransactionType.DebtOut : TransactionType.DebtIn,
                        Date = form.Date,
                        Amount = principal,
                        AccountId = account.Id,
                        Description = label
                    });

                    if (!row.Succeeded)
                        return ServiceResult.Refused(row.Error!);

                    row.Transaction!.CounterpartyId = debt.CounterpartyId;
                    payment.Transactions.Add(row.Transaction!);
                }

                if (interest > 0)
                {
                    var category = await InterestCategoryAsync(iOwe ? CategoryKind.Expense : CategoryKind.Income);

                    var row = await _ledger.BuildAsync(new TransactionInput
                    {
                        Type = iOwe ? TransactionType.Expense : TransactionType.Income,
                        Date = form.Date,
                        Amount = interest,
                        AccountId = account.Id,
                        CategoryId = category.Id,
                        Description = "Interest — " + debt.Counterparty
                    });

                    if (!row.Succeeded)
                        return ServiceResult.Refused(row.Error!);

                    row.Transaction!.CounterpartyId = debt.CounterpartyId;
                    payment.Transactions.Add(row.Transaction!);
                }
            }

            _context.DebtPayments.Add(payment);

            if (principal >= standing.Outstanding && debt.Status == DebtStatus.Active)
                debt.Status = DebtStatus.Settled;

            await _context.SaveChangesAsync();

            var message = debt.Status == DebtStatus.Settled
                ? "Payment recorded. This debt is now settled."
                : $"Payment recorded. {Money.Format(standing.Outstanding - principal, debt.Currency)} is still outstanding.";

            return ServiceResult.Ok(extra > 0 ? message + " " + ExtraNote(extra, debt.Currency, debt.Direction) : message);
        }

        /// <summary>What happened to money paid beyond what was owed.</summary>
        public static string ExtraNote(decimal extra, Currency currency, DebtDirection direction) =>
            $"The extra {Money.Format(extra, currency)} is recorded as interest " +
            (direction == DebtDirection.OwedToMe ? "you earned." : "you paid.");

        public async Task<ServiceResult> RemovePaymentAsync(int id, int paymentId)
        {
            var payment = await _context.DebtPayments
                .Include(p => p.Transactions)
                .Include(p => p.Debt)
                .FirstOrDefaultAsync(p => p.Id == paymentId && p.DebtId == id);

            if (payment == null)
                return ServiceResult.Missing();

            _context.Transactions.RemoveRange(payment.Transactions);
            _context.DebtPayments.Remove(payment);

            if (payment.Debt!.Status == DebtStatus.Settled && payment.Principal > 0)
                payment.Debt.Status = DebtStatus.Active;

            await _context.SaveChangesAsync();

            return ServiceResult.Ok("The payment was removed" + (payment.Transactions.Any() ? ", with its ledger entries." : "."));
        }

        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var debt = await _context.Debts
                .Include(d => d.Transactions)
                .Include(d => d.Payments).ThenInclude(p => p.Transactions)
                .FirstOrDefaultAsync(d => d.Id == id);

            if (debt == null)
                return ServiceResult.Missing();

            var restored = false;

            if (debt.FromExpenseCategoryId != null)
            {
                // A loan made from an expense: the money really left, so the
                // expense comes back rather than disappearing with the debt.
                var category = await _context.Categories.FirstOrDefaultAsync(c => c.Id == debt.FromExpenseCategoryId && c.Kind == CategoryKind.Expense)
                    ?? await _context.Categories.Where(c => c.Kind == CategoryKind.Expense && c.IsActive).OrderBy(c => c.Name == "Other" ? 0 : 1).ThenBy(c => c.Name).FirstOrDefaultAsync();

                if (category != null)
                {
                    foreach (var t in debt.Transactions)
                    {
                        t.Type = TransactionType.Expense;
                        t.CategoryId = category.Id;
                        t.Debt = null;
                        t.DebtId = null;
                    }

                    debt.Transactions.Clear();
                    restored = true;
                }
            }

            _context.Transactions.RemoveRange(debt.Transactions);
            _context.Transactions.RemoveRange(debt.Payments.SelectMany(p => p.Transactions));
            _context.Debts.Remove(debt);

            await _context.SaveChangesAsync();

            return ServiceResult.Ok(restored
                ? $"{debt.Description} and its payments were deleted. The money paid to {debt.Counterparty} is an expense again."
                : $"{debt.Description} and its payments were deleted.");
        }

        /// <summary>
        /// "Was this a gift or a loan?" answered Loan: the expense becomes
        /// the opening money out of a new loan to that person, owed to you.
        /// Nothing is added to the ledger: the same row stops being
        /// spending and becomes a debt movement, so the account balance is
        /// unchanged and the money is counted once, as a loan.
        /// </summary>
        public async Task<(ServiceResult Result, Debt? Debt)> FromExpenseAsync(int transactionId, DateOnly? dueDate)
        {
            var t = await _context.Transactions.Include(x => x.Party).FirstOrDefaultAsync(x => x.Id == transactionId);

            if (t == null)
                return (ServiceResult.Missing(), null);

            if (t.Type != TransactionType.Expense || t.IsLinked)
                return (ServiceResult.Refused("Only an expense you entered yourself can become a loan."), null);

            if (t.Party == null)
                return (ServiceResult.Refused("Say who the money went to first, then make it a loan."), null);

            if (dueDate != null && dueDate < t.Date)
                return (ServiceResult.Refused("The due date is before the day the money was lent."), null);

            if (await _context.Drawdowns.AnyAsync(d => d.TransactionId == t.Id))
                return (ServiceResult.Refused("This expense has a cover recorded. Remove the cover first, then make it a loan."), null);

            var debt = new Debt
            {
                Direction = DebtDirection.OwedToMe,
                Description = Trim("Lent to " + t.Party.Name, 200),
                Counterparty = t.Party.Name,
                Party = t.Party,
                Type = DebtType.Informal,
                OriginalAmount = t.Amount,
                Currency = t.Currency,
                StartDate = t.Date,
                DueDate = dueDate,
                Status = DebtStatus.Active,
                FromExpenseCategoryId = t.CategoryId
            };

            t.Type = TransactionType.DebtOut;
            t.CategoryId = null;
            t.SpenderId = null;
            t.OutsideArrangement = null;
            t.Intent = null;
            debt.Transactions.Add(t);

            _context.Debts.Add(debt);
            await _context.SaveChangesAsync();

            return (ServiceResult.Ok($"{Money.Format(t.Amount, t.Currency)} to {t.Party.Name} is now a loan. It no longer counts as spending."), debt);
        }

        /// <summary>A debt as the API sends it.</summary>
        public static Contracts.DebtResponse Response(DebtStanding s)
        {
            var d = s.Debt;

            return new Contracts.DebtResponse(
                d.Id, d.Direction, d.Description, d.Counterparty, d.Type, d.OriginalAmount, d.Currency,
                d.StartDate, d.DueDate, d.InterestRate, d.RepaymentFrequency, d.RepaymentAmount, d.Notes,
                d.Status, s.PrincipalPaid, s.InterestPaid, s.Outstanding, s.Percent, s.IsOverdue,
                d.CounterpartyId);
        }

        private static string Trim(string text, int max) => text.Length > max ? text[..max] : text;

        /// <summary>
        /// Interest goes to the user's own category of that name; if it
        /// was deleted or renamed it is made again, so it never lands
        /// uncategorised.
        /// </summary>
        private async Task<Category> InterestCategoryAsync(CategoryKind kind)
        {
            var name = kind == CategoryKind.Expense ? InterestPaidCategory : InterestEarnedCategory;

            var category = await _context.Categories.FirstOrDefaultAsync(c => c.Kind == kind && c.Name == name);

            if (category == null)
            {
                category = new Category { Kind = kind, Name = name, Icon = kind == CategoryKind.Expense ? "bank" : "percent" };
                _context.Categories.Add(category);
                await _context.SaveChangesAsync();
            }
            else if (!category.IsActive)
            {
                category.IsActive = true;
            }

            return category;
        }

        private static void Copy(DebtFormViewModel form, Debt debt)
        {
            debt.Direction = form.Direction;
            debt.Description = form.Description.Trim();
            debt.Counterparty = form.Counterparty.Trim();
            debt.Type = form.Type;
            debt.OriginalAmount = Money.Round(form.OriginalAmount);
            debt.Currency = form.Currency;
            debt.StartDate = form.StartDate;
            debt.DueDate = form.DueDate;
            debt.InterestRate = form.InterestRate;
            debt.RepaymentFrequency = form.RepaymentFrequency;
            debt.RepaymentAmount = form.RepaymentAmount == null ? null : Money.Round(form.RepaymentAmount.Value);
            debt.Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim();
        }
    }
}
