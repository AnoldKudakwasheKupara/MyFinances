using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.ViewModels;

namespace MyFinances.Services
{
    /// <summary>
    /// The people ledger: who owes whom, worked out from the debts module
    /// and nothing else, so People, Debts and loans and the reports always
    /// agree. A person's net in a currency is what is outstanding on their
    /// active debts owed to you, less what is outstanding on what you owe
    /// them; currencies are never added together.
    ///
    /// Lending and borrowing go through <see cref="DebtService"/> as
    /// informal debts; a repayment on a person is spread over their open
    /// debts that way, oldest first, through the same service.
    /// </summary>
    public class PeopleService
    {
        private readonly ApplicationDbContext _context;
        private readonly DebtService _debts;
        private readonly CounterpartyService _counterparties;
        private readonly UserPreferences _preferences;

        public PeopleService(
            ApplicationDbContext context,
            DebtService debts,
            CounterpartyService counterparties,
            UserPreferences preferences)
        {
            _context = context;
            _debts = debts;
            _counterparties = counterparties;
            _preferences = preferences;
        }

        // ---------- Reading ----------

        /// <summary>Everyone with a debt either way, open or settled, with the totals per currency.</summary>
        public async Task<PeopleResponse> ListAsync()
        {
            var today = UserPreferences.Today;
            var standings = (await _debts.ListAsync()).Where(s => s.Debt.CounterpartyId != null).ToList();
            var ids = standings.Select(s => s.Debt.CounterpartyId!.Value).Distinct().ToList();

            var parties = await _context.Counterparties.AsNoTracking()
                .Where(c => ids.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id);

            var lastPayments = await LastPaymentsAsync(standings.Select(s => s.Debt.Id).ToList());

            var people = standings
                .GroupBy(s => s.Debt.CounterpartyId!.Value)
                .Where(g => parties.ContainsKey(g.Key))
                .Select(g => Summary(parties[g.Key], g.ToList(), lastPayments, today))
                .OrderBy(p => p.Standing == PersonStanding.Settled ? 1 : 0)
                .ThenBy(p => p.IsOverdue ? 0 : 1)
                .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            return new PeopleResponse(Totals(people.SelectMany(p => p.Amounts)), people, people.Count(p => p.IsOverdue));
        }

        /// <summary>One person: where they stand, their debts and their history, newest first.</summary>
        public async Task<PersonLedgerResponse?> LedgerAsync(int counterpartyId)
        {
            var party = await _context.Counterparties.AsNoTracking().FirstOrDefaultAsync(c => c.Id == counterpartyId);

            if (party == null)
                return null;

            var today = UserPreferences.Today;
            var standings = (await _debts.ListAsync()).Where(s => s.Debt.CounterpartyId == counterpartyId).ToList();
            var debtIds = standings.Select(s => s.Debt.Id).ToList();

            var payments = await _context.DebtPayments.AsNoTracking()
                .Include(p => p.Account)
                .Where(p => debtIds.Contains(p.DebtId))
                .ToListAsync();

            var opening = await _context.Transactions.AsNoTracking()
                .Include(t => t.Account)
                .Where(t => t.DebtId != null && debtIds.Contains(t.DebtId.Value))
                .ToListAsync();

            // Money given or received that is not part of a debt: gifts, support, payments.
            var plain = await _context.Transactions.AsNoTracking()
                .Include(t => t.Category)
                .Include(t => t.Account)
                .Where(t => t.CounterpartyId == counterpartyId &&
                            t.DebtId == null && t.DebtPaymentId == null &&
                            (t.Type == TransactionType.Expense || t.Type == TransactionType.Income))
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.Id)
                .Take(200)
                .ToListAsync();

            var last = payments.GroupBy(p => p.DebtId).ToDictionary(g => g.Key, g => g.Max(p => p.Date));
            var summary = Summary(party, standings, last, today);

            string M(decimal v, Currency c) => Money.Format(v, c);

            var events = new List<PersonEventResponse>();

            foreach (var s in standings)
            {
                var d = s.Debt;
                var lent = d.Direction == DebtDirection.OwedToMe;
                var moved = opening.Where(t => t.DebtId == d.Id).ToList();
                var before = lent && OwedBefore(standings, payments, d) > 0;

                var detail = moved.FirstOrDefault() is { } t
                    ? (d.FromExpenseCategoryId != null ? "was an expense, " : "") + (lent ? "from " : "into ") + t.Account?.Name
                    : "already in your records";

                if (before)
                    detail += " · still owed from before";

                if (d.DueDate is { } due)
                    detail += $" · due {due:d MMM yyyy}";

                if (d.Status == DebtStatus.WrittenOff)
                    detail += " · written off";

                events.Add(new PersonEventResponse(
                    d.StartDate,
                    lent ? PersonEventKind.Lent : PersonEventKind.Borrowed,
                    d.OriginalAmount,
                    d.Currency,
                    lent ? (before ? $"Lent {M(d.OriginalAmount, d.Currency)} more" : $"Lent {M(d.OriginalAmount, d.Currency)}")
                         : $"Borrowed {M(d.OriginalAmount, d.Currency)}",
                    detail,
                    d.Id,
                    null,
                    moved.FirstOrDefault()?.Id,
                    before,
                    d.Notes));
            }

            foreach (var p in payments)
            {
                var d = standings.First(s => s.Debt.Id == p.DebtId).Debt;
                var toMe = d.Direction == DebtDirection.OwedToMe;
                var detail = p.Account == null ? "recorded on the debt only" : (toMe ? "into " : "from ") + p.Account.Name;

                if (p.Interest > 0)
                    detail += $" · plus {M(p.Interest, d.Currency)} interest";

                events.Add(new PersonEventResponse(
                    p.Date,
                    toMe ? PersonEventKind.RepaidToYou : PersonEventKind.YouRepaid,
                    p.Principal,
                    d.Currency,
                    toMe ? $"Repaid you {M(p.Principal, d.Currency)}" : $"You repaid {M(p.Principal, d.Currency)}",
                    detail,
                    d.Id,
                    p.Id,
                    null,
                    false,
                    p.Notes));
            }

            foreach (var t in plain)
            {
                var gave = t.Type == TransactionType.Expense;

                events.Add(new PersonEventResponse(
                    t.Date,
                    gave ? PersonEventKind.Gave : PersonEventKind.Received,
                    t.Amount,
                    t.Currency,
                    gave ? $"Paid {M(t.Amount, t.Currency)}" : $"Received {M(t.Amount, t.Currency)}",
                    $"{t.Category?.Name ?? (gave ? "Expense" : "Income")} · {(gave ? "from " : "into ")}{t.Account?.Name}",
                    null,
                    null,
                    t.Id,
                    false,
                    t.Notes));
            }

            return new PersonLedgerResponse(
                summary,
                standings
                    .OrderBy(s => s.Debt.Status)
                    .ThenByDescending(s => s.Debt.StartDate)
                    .ThenByDescending(s => s.Debt.Id)
                    .Select(DebtService.Response)
                    .ToList(),
                events
                    .OrderByDescending(e => e.Date)
                    .ThenBy(e => e.Kind is PersonEventKind.Lent or PersonEventKind.Borrowed ? 1 : 0)
                    .ToList());
        }

        /// <summary>
        /// Who owes whom on a day, per person and currency: each active or
        /// repaid debt that had begun, less principal repaid by then. Debts
        /// written off, or marked settled with money still outstanding, are
        /// left out (the day that happened is not recorded), so on today's
        /// date the figures are exactly those of Debts and loans.
        /// </summary>
        public async Task<List<(string Name, Currency Currency, decimal OwedToMe, decimal IOwe)>> AsOfAsync(DateOnly day)
        {
            var standings = await _debts.ListAsync();
            var ids = standings.Select(s => s.Debt.Id).ToList();

            var paidBy = await _context.DebtPayments.AsNoTracking()
                .Where(p => ids.Contains(p.DebtId) && p.Date <= day)
                .GroupBy(p => p.DebtId)
                .Select(g => new { g.Key, Principal = g.Sum(p => p.Principal) })
                .ToDictionaryAsync(x => x.Key, x => x.Principal);

            var names = await _context.Counterparties.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);

            return standings
                .Where(s => s.Debt.StartDate <= day)
                .Where(s => s.Debt.Status == DebtStatus.Active || (s.Debt.Status == DebtStatus.Settled && s.Outstanding == 0))
                .Select(s => new
                {
                    Name = s.Debt.CounterpartyId is { } id && names.TryGetValue(id, out var n) ? n : s.Debt.Counterparty,
                    s.Debt.Currency,
                    s.Debt.Direction,
                    Open = Math.Max(0, s.Debt.OriginalAmount - paidBy.GetValueOrDefault(s.Debt.Id))
                })
                .Where(x => x.Open > 0)
                .GroupBy(x => (x.Name, x.Currency))
                .Select(g => (g.Key.Name, g.Key.Currency,
                    g.Where(x => x.Direction == DebtDirection.OwedToMe).Sum(x => x.Open),
                    g.Where(x => x.Direction == DebtDirection.IOwe).Sum(x => x.Open)))
                .OrderBy(x => x.Item1, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(x => x.Item2)
                .ToList();
        }

        /// <summary>
        /// The gentle note shown when lending again to someone who still
        /// owes you in that currency; null when they owe nothing.
        /// </summary>
        public async Task<string?> LendAgainNoteAsync(int? counterpartyId, string? name, Currency currency, decimal amount)
        {
            var id = counterpartyId;

            if (id == null)
            {
                var key = Counterparties.Normalize(name);

                if (key.Length == 0)
                    return null;

                id = await _context.Counterparties.Where(c => c.NormalizedName == key).Select(c => (int?)c.Id).FirstOrDefaultAsync();
            }

            if (id == null)
                return null;

            var owed = (await _debts.ListAsync())
                .Where(s => s.Debt.CounterpartyId == id && s.Debt.Direction == DebtDirection.OwedToMe &&
                            s.Debt.Currency == currency && s.Debt.Status == DebtStatus.Active)
                .Sum(s => s.Outstanding);

            if (owed <= 0)
                return null;

            var who = await _context.Counterparties.Where(c => c.Id == id).Select(c => c.Name).FirstAsync();

            return People.LendAgain(who, Money.Format(owed, currency), Money.Format(owed + Money.Round(amount), currency));
        }

        // ---------- Changing ----------

        /// <summary>
        /// Lend or Borrow: an informal debt to or from the person, with the
        /// money moving through the account if one is given. Lending to
        /// someone who still owes you is never blocked; the note says so.
        /// </summary>
        public async Task<(ServiceResult Result, string? Note, int? CounterpartyId)> LendAsync(LendRequest request)
        {
            var amount = Money.Round(request.Amount);
            var lending = request.Direction == DebtDirection.OwedToMe;

            if (amount <= 0)
                return (ServiceResult.Refused("Enter an amount above zero."), null, null);

            if (amount > LedgerService.MaxAmount)
                return (ServiceResult.Refused("That amount is too large."), null, null);

            var (party, problem) = await _counterparties.ResolveAsync(request.CounterpartyId, request.Name);

            if (problem != null)
                return (ServiceResult.Refused(problem), null, null);

            if (party == null)
                return (ServiceResult.Refused(lending ? "Say who you lent it to." : "Say who you borrowed it from."), null, null);

            var settings = await _preferences.GetAsync();
            var currency = request.Currency ?? settings.ReportingCurrency;
            var date = request.Date == default ? UserPreferences.Today : request.Date;

            if (request.AccountId != null)
            {
                var account = await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == request.AccountId);

                if (account == null)
                    return (ServiceResult.Refused("Pick one of your accounts, or none if the money is already in your records."), null, null);

                currency = account.Currency;
            }

            if (request.DueDate != null && request.DueDate < date)
                return (ServiceResult.Refused(lending ? "The due date is before the day it was lent." : "The due date is before the day it was borrowed."), null, null);

            var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

            if (notes?.Length > 1000)
                return (ServiceResult.Refused("Keep the note to 1000 characters."), null, null);

            var note = lending && party.Id > 0
                ? await LendAgainNoteAsync(party.Id, null, currency, amount)
                : null;

            var form = new DebtFormViewModel
            {
                Direction = request.Direction,
                Description = (lending ? "Lent to " : "Borrowed from ") + party.Name,
                Counterparty = party.Name,
                Type = DebtType.Informal,
                OriginalAmount = amount,
                Currency = currency,
                StartDate = date,
                DueDate = request.DueDate,
                Notes = notes,
                Status = DebtStatus.Active,
                DisbursementAccountId = request.AccountId
            };

            if (form.Description.Length > 200)
                form.Description = form.Description[..200];

            var result = await _debts.CreateAsync(form);

            if (!result.Succeeded)
                return (result, null, null);

            var id = await _context.Debts.Where(d => d.Id == form.Id).Select(d => d.CounterpartyId).FirstAsync();
            var money = Money.Format(amount, currency);

            return (ServiceResult.Ok(lending ? $"Lent {money} to {party.Name}." : $"Borrowed {money} from {party.Name}."), note, id);
        }

        /// <summary>
        /// "Record repayment" on a person: the amount is spread over their
        /// open debts that way and in that currency, oldest first, each
        /// through <see cref="DebtService.PayAsync"/>. All or nothing.
        /// </summary>
        public async Task<ServiceResult> RepayAsync(int counterpartyId, PersonRepayRequest request)
        {
            var party = await _context.Counterparties.AsNoTracking().FirstOrDefaultAsync(c => c.Id == counterpartyId);

            if (party == null)
                return ServiceResult.Missing();

            var amount = Money.Round(request.Amount);
            var toMe = request.Direction == DebtDirection.OwedToMe;
            var date = request.Date == default ? UserPreferences.Today : request.Date;

            if (amount <= 0)
                return ServiceResult.Refused("Enter an amount above zero.");

            var open = (await _debts.ListAsync())
                .Where(s => s.Debt.CounterpartyId == counterpartyId && s.Debt.Direction == request.Direction &&
                            s.Debt.Currency == request.Currency && s.Debt.Status == DebtStatus.Active && s.Outstanding > 0)
                .OrderBy(s => s.Debt.DueDate == null ? 1 : 0)
                .ThenBy(s => s.Debt.DueDate)
                .ThenBy(s => s.Debt.StartDate)
                .ThenBy(s => s.Debt.Id)
                .ToList();

            var total = open.Sum(s => s.Outstanding);

            if (total <= 0)
            {
                return ServiceResult.Refused(toMe
                    ? $"{party.Name} owes you nothing in {request.Currency}."
                    : $"You owe {party.Name} nothing in {request.Currency}.");
            }

            // More than is owed settles everything; the extra goes on the last loan paid, as interest.
            var extra = Math.Max(0, amount - total);

            if (request.AccountId != null)
            {
                var account = await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == request.AccountId);

                if (account == null)
                    return ServiceResult.Refused("Pick one of your accounts, or none if the money is already in your records.");

                if (account.Currency != request.Currency)
                    return ServiceResult.Refused($"{account.Name} is in {account.Currency}; this is in {request.Currency}.");

                if (date < account.OpeningDate)
                    return ServiceResult.Refused($"{account.Name} was opened on {account.OpeningDate:d MMM yyyy}; the date cannot be earlier.");
            }

            var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

            if (notes?.Length > 500)
                return ServiceResult.Refused("Keep the note to 500 characters.");

            try
            {
                await _context.InTransactionAsync(async () =>
                {
                    var left = amount;

                    foreach (var s in open)
                    {
                        if (left <= 0)
                            break;

                        var part = s == open[^1] ? left : Math.Min(left, s.Outstanding);

                        var paid = await _debts.PayAsync(s.Debt.Id, new DebtPaymentFormViewModel
                        {
                            Date = date,
                            Principal = part,
                            Interest = 0,
                            AccountId = request.AccountId,
                            Notes = notes
                        });

                        if (!paid.Succeeded)
                            throw new Refusal(paid.Message ?? "That repayment was not accepted.");

                        left -= part;
                    }

                    return true;
                });
            }
            catch (Refusal refusal)
            {
                _context.ChangeTracker.Clear();
                return ServiceResult.Refused(refusal.Message);
            }

            var still = total - amount;
            var money = Money.Format(amount, request.Currency);

            if (still <= 0)
            {
                var settled = toMe
                    ? $"{party.Name} repaid {money}. Everything in {request.Currency} is settled."
                    : $"You repaid {money}. Everything in {request.Currency} is settled.";

                return ServiceResult.Ok(extra > 0
                    ? settled + " " + DebtService.ExtraNote(extra, request.Currency, request.Direction)
                    : settled);
            }

            var rest = Money.Format(still, request.Currency);

            return ServiceResult.Ok(toMe
                ? $"{party.Name} repaid {money}. {rest} is still owed to you."
                : $"You repaid {money}. You still owe {party.Name} {rest}.");
        }

        /// <summary>A reminder to ask for repayment on a day, or none.</summary>
        public async Task<ServiceResult> RemindAsync(int counterpartyId, DateOnly? on)
        {
            var party = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == counterpartyId);

            if (party == null)
                return ServiceResult.Missing();

            party.RemindOn = on;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok(on == null
                ? "The reminder was cleared."
                : $"You will be reminded on {on:d MMM yyyy} to ask {party.Name} about it.");
        }

        // ---------- Gift or loan ----------

        /// <summary>
        /// "Was this a gift or a loan?" for an expense just saved: asked when
        /// it is the third (or later) payment to the same person in sixty
        /// days, they have no loan from you open, no standing arrangement
        /// (agreed support is not a loan), and the question was not
        /// answered "Gift" for them lately. Null when it should not be asked.
        /// </summary>
        public async Task<GiftOrLoanAsk?> AskAsync(int? transactionId, Guid? clientId)
        {
            if (transactionId == null && clientId == null)
                return null;

            var t = await _context.Transactions.AsNoTracking()
                .Include(x => x.Party)
                .FirstOrDefaultAsync(x => transactionId != null ? x.Id == transactionId : x.ClientId == clientId);

            if (t is not { Type: TransactionType.Expense, Party: { Kind: CounterpartyKind.Person } party } || t.IsLinked)
                return null;

            var today = UserPreferences.Today;

            if (party.GiftAskAfter != null && party.GiftAskAfter > today)
                return null;

            if (await _context.Arrangements.AnyAsync(a => a.CounterpartyId == party.Id))
                return null;

            var lentOpen = (await _debts.ListAsync()).Any(s =>
                s.Debt.CounterpartyId == party.Id && s.Debt.Direction == DebtDirection.OwedToMe &&
                s.Debt.Status == DebtStatus.Active && s.Outstanding > 0);

            if (lentOpen)
                return null;

            var from = t.Date.AddDays(-(People.AskWindowDays - 1));

            var recent = await _context.Transactions.AsNoTracking()
                .Where(x => x.CounterpartyId == party.Id && x.Type == TransactionType.Expense &&
                            x.Date >= from && x.Date <= t.Date &&
                            x.BillPaymentId == null && x.DebtId == null && x.DebtPaymentId == null && x.GoalContributionId == null)
                .Select(x => new { x.Amount, x.Currency })
                .ToListAsync();

            if (recent.Count < People.AskAfterPayments)
                return null;

            return new GiftOrLoanAsk(
                t.Id,
                party.Id,
                party.Name,
                recent.Count,
                People.AskWindowDays,
                recent.Where(x => x.Currency == t.Currency).Sum(x => x.Amount),
                t.Currency,
                People.Ask(party.Name, recent.Count, People.AskWindowDays));
        }

        /// <summary>
        /// The answer. Gift keeps the expense and stops asking about that
        /// person for a while; Loan makes the expense the opening money out
        /// of a loan to them (see <see cref="DebtService.FromExpenseAsync"/>).
        /// </summary>
        public async Task<(ServiceResult Result, int? CounterpartyId)> AnswerAsync(GiftOrLoanRequest request)
        {
            var t = await _context.Transactions.Include(x => x.Party).FirstOrDefaultAsync(x => x.Id == request.TransactionId);

            if (t == null)
                return (ServiceResult.Missing(), null);

            if (t.Party == null || t.Type != TransactionType.Expense || t.IsLinked)
                return (ServiceResult.Refused("Only an expense to a person can be marked as a gift or a loan."), null);

            if (request.Answer == GiftOrLoanAnswer.Gift)
            {
                t.Party.GiftAskAfter = UserPreferences.Today.AddDays(People.QuietDaysAfterGift);
                await _context.SaveChangesAsync();

                return (ServiceResult.Ok($"Kept as a gift. This question will not come up for {t.Party.Name} for {People.QuietDaysAfterGift} days."), t.Party.Id);
            }

            var (result, debt) = await _debts.FromExpenseAsync(t.Id, request.DueDate);

            return (result, debt?.CounterpartyId);
        }

        // ---------- Working out ----------

        private async Task<Dictionary<int, DateOnly>> LastPaymentsAsync(List<int> debtIds) =>
            await _context.DebtPayments.AsNoTracking()
                .Where(p => debtIds.Contains(p.DebtId))
                .GroupBy(p => p.DebtId)
                .Select(g => new { g.Key, Last = g.Max(p => p.Date) })
                .ToDictionaryAsync(x => x.Key, x => x.Last);

        private static PersonSummaryResponse Summary(
            Counterparty party,
            List<DebtStanding> standings,
            IReadOnlyDictionary<int, DateOnly> lastPayments,
            DateOnly today)
        {
            var open = standings.Where(s => s.Debt.Status == DebtStatus.Active && s.Outstanding > 0).ToList();

            var amounts = open
                .GroupBy(s => s.Debt.Currency)
                .OrderBy(g => g.Key)
                .Select(g => new PersonMoney(
                    g.Key,
                    g.Where(s => s.Debt.Direction == DebtDirection.OwedToMe).Sum(s => s.Outstanding),
                    g.Where(s => s.Debt.Direction == DebtDirection.IOwe).Sum(s => s.Outstanding)))
                .ToList();

            var last = standings
                .Select(s => lastPayments.TryGetValue(s.Debt.Id, out var p) && p > s.Debt.StartDate ? p : s.Debt.StartDate)
                .DefaultIfEmpty()
                .Max();

            var owedToMe = amounts.Any(a => a.OwedToMe > 0);

            return new PersonSummaryResponse(
                party.Id,
                party.Name,
                StandingOf(amounts),
                amounts,
                open.Where(s => s.Debt.DueDate != null).Select(s => s.Debt.DueDate).Min(),
                open.Any(s => s.IsOverdue),
                open.Count,
                standings.Count,
                standings.Count == 0 ? null : last,
                party.RemindOn,
                party.RemindOn != null && party.RemindOn <= today && owedToMe);
        }

        public static PersonStanding StandingOf(IReadOnlyList<PersonMoney> amounts)
        {
            if (amounts.Count == 0)
                return PersonStanding.Settled;

            var plus = amounts.Any(a => a.Net > 0);
            var minus = amounts.Any(a => a.Net < 0);

            return plus && minus ? PersonStanding.BothWays
                : plus ? PersonStanding.OwesYou
                : minus ? PersonStanding.YouOwe
                : PersonStanding.BothWays;
        }

        private static List<PersonMoney> Totals(IEnumerable<PersonMoney> amounts) =>
            amounts
                .GroupBy(a => a.Currency)
                .OrderBy(g => g.Key)
                .Select(g => new PersonMoney(g.Key, g.Sum(a => a.OwedToMe), g.Sum(a => a.IOwe)))
                .ToList();

        /// <summary>
        /// What the person still owed you in the loan's currency when it
        /// was made, from loans made before it, less principal repaid by then.
        /// </summary>
        private static decimal OwedBefore(List<DebtStanding> standings, List<DebtPayment> payments, Debt loan) =>
            standings
                .Select(s => s.Debt)
                .Where(d => d.Id != loan.Id && d.Direction == DebtDirection.OwedToMe && d.Currency == loan.Currency &&
                            d.Status != DebtStatus.WrittenOff &&
                            (d.StartDate < loan.StartDate || (d.StartDate == loan.StartDate && d.Id < loan.Id)))
                .Sum(d => Math.Max(0, d.OriginalAmount - payments.Where(p => p.DebtId == d.Id && p.Date <= loan.StartDate).Sum(p => p.Principal)));

        private sealed class Refusal(string message) : Exception(message);
    }
}
