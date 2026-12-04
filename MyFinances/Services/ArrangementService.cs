using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>One row of the family support and giving report: one person, one month, in the reporting currency.</summary>
    public sealed record GivingRow(int? CounterpartyId, string Person, string? Arrangement, DateOnly Month, decimal Inside, decimal Outside)
    {
        public decimal Total => Inside + Outside;
    }

    /// <summary>
    /// Standing arrangements with payees: saving and removing them, and
    /// what was paid inside and outside them, for the payer's page, the
    /// month view, quick add and the family support and giving report.
    /// The rules are in <see cref="ArrangementMath"/>.
    /// </summary>
    public class ArrangementService
    {
        private readonly ApplicationDbContext _context;
        private readonly CurrencyService _currency;
        private readonly UserPreferences _preferences;

        public ArrangementService(ApplicationDbContext context, CurrencyService currency, UserPreferences preferences)
        {
            _context = context;
            _currency = currency;
            _preferences = preferences;
        }

        /// <summary>The plan versions, which decide the pay cycle a monthly arrangement counts in.</summary>
        public Task<List<Plan>> VersionsAsync() =>
            _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();

        public Task<List<Arrangement>> ListAsync() =>
            _context.Arrangements.AsNoTracking().Include(a => a.Counterparty).ToListAsync();

        public Task<bool> HasAsync(int counterpartyId) =>
            _context.Arrangements.AnyAsync(a => a.CounterpartyId == counterpartyId);

        // ---------- Reading ----------

        public async Task<ArrangementResponse?> GetAsync(int counterpartyId, DateOnly today)
        {
            var arrangement = await _context.Arrangements.AsNoTracking().FirstOrDefaultAsync(a => a.CounterpartyId == counterpartyId);

            if (arrangement == null)
                return null;

            return (await StatusesAsync([arrangement], today))[counterpartyId];
        }

        /// <summary>Every arrangement as it stands today, by payee.</summary>
        public async Task<Dictionary<int, ArrangementResponse>> AllAsync(DateOnly today)
        {
            var arrangements = await _context.Arrangements.AsNoTracking().ToListAsync();
            return arrangements.Count == 0 ? new() : await StatusesAsync(arrangements, today);
        }

        /// <summary>The list of payers and payees, each with their arrangement and how it stands today.</summary>
        public async Task<List<CounterpartyResponse>> AttachAsync(List<CounterpartyResponse> people, DateOnly today)
        {
            var ids = people.Select(p => p.Id).ToHashSet();
            var arrangements = await _context.Arrangements.AsNoTracking().Where(a => ids.Contains(a.CounterpartyId)).ToListAsync();

            if (arrangements.Count == 0)
                return people;

            var statuses = await StatusesAsync(arrangements, today);

            return people.Select(p => statuses.TryGetValue(p.Id, out var a) ? p with { Arrangement = a } : p).ToList();
        }

        public async Task<CounterpartyResponse?> AttachAsync(CounterpartyResponse? person, DateOnly today) =>
            person == null ? null : (await AttachAsync([person], today))[0];

        private async Task<Dictionary<int, ArrangementResponse>> StatusesAsync(List<Arrangement> arrangements, DateOnly today)
        {
            var versions = await VersionsAsync();
            var yearStart = new DateOnly(today.Year, 1, 1);
            var (splits, missing) = await SplitsAsync(arrangements, yearStart, today, versions);
            var result = new Dictionary<int, ArrangementResponse>();

            foreach (var a in arrangements)
            {
                var mine = splits[a.CounterpartyId];
                var window = ArrangementMath.Period(a.Frequency, today, versions);
                var year = mine.Where(s => s.Date >= yearStart && s.Date <= today).ToList();

                result[a.CounterpartyId] = new ArrangementResponse(
                    a.CounterpartyId,
                    a.Amount,
                    a.Currency,
                    a.Frequency,
                    a.Note,
                    Arrangements.Describe(a.Amount, a.Currency, a.Frequency),
                    ArrangementMath.Summarise(a.Frequency, a.Amount, window, mine),
                    year.Sum(s => s.Inside),
                    year.Sum(s => s.Outside),
                    missing.GetValueOrDefault(a.CounterpartyId));
            }

            return result;
        }

        /// <summary>
        /// Every payment to these payees from the start of the period that
        /// holds <paramref name="from"/> to <paramref name="to"/>, in each
        /// arrangement's currency, split. Payments with no rate are counted
        /// and left out.
        /// </summary>
        private async Task<(Dictionary<int, List<ArrangementSplit>> Splits, Dictionary<int, int> Missing)> SplitsAsync(
            List<Arrangement> arrangements, DateOnly from, DateOnly to, IReadOnlyList<Plan> versions)
        {
            var splits = arrangements.ToDictionary(a => a.CounterpartyId, _ => new List<ArrangementSplit>());
            var missing = new Dictionary<int, int>();

            if (arrangements.Count == 0)
                return (splits, missing);

            var starts = arrangements.ToDictionary(a => a.CounterpartyId, a => ArrangementMath.Period(a.Frequency, from, versions).Start);
            var earliest = starts.Values.Min();
            var ids = arrangements.Select(a => a.CounterpartyId).ToList();
            var rates = await _currency.LoadAsync();

            var rows = await _context.Transactions
                .AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.CounterpartyId != null && ids.Contains(t.CounterpartyId.Value)
                    && t.Date >= earliest && t.Date <= to)
                .Select(t => new { t.Id, t.Date, t.Amount, t.Currency, t.ReportingCurrency, t.ReportingAmount, Party = t.CounterpartyId!.Value, t.OutsideArrangement })
                .ToListAsync();

            foreach (var a in arrangements)
            {
                var payments = new List<ArrangementPayment>();

                foreach (var r in rows.Where(r => r.Party == a.CounterpartyId && r.Date >= starts[a.CounterpartyId]))
                {
                    var amount = r.Currency == a.Currency ? r.Amount
                        : r.ReportingCurrency == a.Currency && r.ReportingAmount != null ? r.ReportingAmount
                        : rates.Convert(r.Amount, r.Currency, a.Currency, r.Date);

                    if (amount == null)
                    {
                        if (r.Date >= from)
                            missing[a.CounterpartyId] = missing.GetValueOrDefault(a.CounterpartyId) + 1;

                        continue;
                    }

                    payments.Add(new ArrangementPayment(r.Id, r.Date, amount.Value, r.OutsideArrangement == true));
                }

                splits[a.CounterpartyId] = ArrangementMath.Split(a.Frequency, a.Amount, payments, versions);
            }

            return (splits, missing);
        }

        /// <summary>
        /// Each arrangement for one cycle of the month view: monthly and
        /// case by case for the cycle itself, a term or a year for the one
        /// the cycle ends in, counted to the cycle's end. <paramref name="lineOf"/>
        /// says which line a payee's payments count on.
        /// </summary>
        public async Task<List<PlanMonthArrangement>> MonthAsync(PlanCycle cycle, IReadOnlyList<Plan> versions, Func<int, int?> lineOf)
        {
            var arrangements = await ListAsync();

            if (arrangements.Count == 0)
                return [];

            var anchor = cycle.End;
            var windows = arrangements.ToDictionary(a => a.CounterpartyId, a =>
                a.Frequency is ArrangementFrequency.Monthly or ArrangementFrequency.CaseByCase
                    ? new ArrangementWindow(cycle.Start, cycle.End, ArrangementMath.Window(cycle.Start, cycle.End))
                    : ArrangementMath.Period(a.Frequency, anchor, versions));

            var from = windows.Values.Min(w => w.Start);
            var (splits, _) = await SplitsAsync(arrangements, from, cycle.End, versions);

            return arrangements
                .OrderBy(a => a.Counterparty?.Name)
                .Select(a =>
                {
                    var p = ArrangementMath.Summarise(a.Frequency, a.Amount, windows[a.CounterpartyId], splits[a.CounterpartyId], cycle.End);

                    return new PlanMonthArrangement(
                        a.CounterpartyId,
                        a.Counterparty?.Name ?? "Someone",
                        lineOf(a.CounterpartyId),
                        a.Frequency,
                        a.Currency,
                        p.Label,
                        p.Agreed,
                        p.Paid,
                        p.Inside,
                        p.Outside,
                        ArrangementMath.Text(a.Frequency, a.Currency, p));
                })
                .ToList();
        }

        /// <summary>
        /// The family support and giving report: per person and per month,
        /// what went inside their arrangement and outside it, in the
        /// reporting currency. Everyone with an arrangement is in it, and
        /// anyone paid from the Giving or Family support groups; with no
        /// arrangement all of it counts outside one. Unconverted counts the
        /// entries with no rate to the reporting currency, left out.
        /// </summary>
        public async Task<(List<GivingRow> Rows, int Unconverted)> GivingAsync(DateRange range)
        {
            var settings = await _preferences.GetAsync();
            var reporting = settings.ReportingCurrency;
            var versions = await VersionsAsync();
            var arrangements = await ListAsync();
            var byParty = arrangements.ToDictionary(a => a.CounterpartyId);
            var ids = byParty.Keys.ToList();

            var rows = (await _context.Transactions
                .AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.Date >= range.Start && t.Date <= range.End)
                .Where(t => (t.CounterpartyId != null && ids.Contains(t.CounterpartyId.Value)) || t.Category != null)
                .Select(t => new
                {
                    t.Id,
                    t.Date,
                    t.ReportingCurrency,
                    t.ReportingAmount,
                    t.CounterpartyId,
                    Party = t.Party != null ? t.Party.Name : null,
                    Kind = t.Category != null ? (CategoryKind?)t.Category.Kind : null,
                    Group = t.Category != null ? t.Category.Group : null,
                    CategoryName = t.Category != null ? t.Category.Name : null
                })
                .ToListAsync())
                .Where(r => (r.CounterpartyId is { } id && byParty.ContainsKey(id))
                    || (r.Kind != null && CategoryGroups.Of(r.Kind.Value, r.Group, r.CategoryName) is CategoryGroup.Giving or CategoryGroup.FamilySupport))
                .ToList();

            var (splits, _) = await SplitsAsync(arrangements, range.Start, range.End, versions);
            var splitOf = splits.Values.SelectMany(s => s).ToDictionary(s => s.Id);

            var unconverted = 0;
            var cells = new List<GivingRow>();

            foreach (var r in rows)
            {
                if (r.ReportingAmount == null || r.ReportingCurrency != reporting)
                {
                    unconverted++;
                    continue;
                }

                var amount = r.ReportingAmount.Value;
                var arrangement = r.CounterpartyId is { } pid ? byParty.GetValueOrDefault(pid) : null;
                var (inside, outside) = arrangement != null && splitOf.TryGetValue(r.Id, out var split)
                    ? ArrangementMath.Share(split, amount)
                    : (0m, amount);

                cells.Add(new GivingRow(
                    r.CounterpartyId,
                    r.Party ?? "Not named",
                    arrangement == null ? null : Arrangements.Describe(arrangement.Amount, arrangement.Currency, arrangement.Frequency),
                    new DateOnly(r.Date.Year, r.Date.Month, 1),
                    inside,
                    outside));
            }

            var grouped = cells
                .GroupBy(c => new { c.CounterpartyId, c.Person, c.Arrangement, c.Month })
                .Select(g => new GivingRow(g.Key.CounterpartyId, g.Key.Person, g.Key.Arrangement, g.Key.Month, g.Sum(c => c.Inside), g.Sum(c => c.Outside)))
                .OrderBy(g => g.CounterpartyId == null)
                .ThenBy(g => g.Person, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Month)
                .ToList();

            return (grouped, unconverted);
        }

        // ---------- Writing ----------

        public async Task<(ServiceResult Result, ArrangementResponse? Arrangement)> SaveAsync(int counterpartyId, ArrangementRequest request, DateOnly today)
        {
            var party = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == counterpartyId);

            if (party == null)
                return (ServiceResult.Missing(), null);

            if (request.Amount <= 0)
                return (ServiceResult.Refused("Enter the agreed amount, above zero."), null);

            if (request.Amount > 9_999_999_999)
                return (ServiceResult.Refused("That amount is too large."), null);

            if (!Enum.IsDefined(request.Frequency))
                return (ServiceResult.Refused("Pick how often it is paid."), null);

            if (!Enum.IsDefined(request.Currency))
                return (ServiceResult.Refused("Pick a currency."), null);

            var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

            if (note?.Length > Arrangements.MaxNote)
                return (ServiceResult.Refused($"Keep the note to {Arrangements.MaxNote} characters."), null);

            var arrangement = await _context.Arrangements.FirstOrDefaultAsync(a => a.CounterpartyId == counterpartyId);
            var added = arrangement == null;

            if (arrangement == null)
            {
                arrangement = new Arrangement { CounterpartyId = counterpartyId };
                _context.Arrangements.Add(arrangement);
            }

            arrangement.Amount = Money.Round(request.Amount);
            arrangement.Currency = request.Currency;
            arrangement.Frequency = request.Frequency;
            arrangement.Note = note;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) when (DbErrors.IsDuplicateKey(ex))
            {
                _context.ChangeTracker.Clear();
                return (ServiceResult.Refused("The arrangement was changed somewhere else at the same time. Open it again and save once more."), null);
            }

            return (ServiceResult.Ok(added ? $"The arrangement with {party.Name} was saved." : $"The arrangement with {party.Name} was updated."),
                await GetAsync(counterpartyId, today));
        }

        public async Task<ServiceResult> DeleteAsync(int counterpartyId)
        {
            var party = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == counterpartyId);

            if (party == null)
                return ServiceResult.Missing();

            var arrangement = await _context.Arrangements.FirstOrDefaultAsync(a => a.CounterpartyId == counterpartyId);

            if (arrangement == null)
                return ServiceResult.Missing();

            _context.Arrangements.Remove(arrangement);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"The arrangement with {party.Name} was removed. Past payments are kept.");
        }
    }
}
