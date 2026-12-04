using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services.Reporting;

namespace MyFinances.Services
{
    /// <summary>
    /// A small, honest set of insights, worked out once here for the
    /// website, the phone and the insights report:
    ///
    /// - Drift: each group's share of spending over the last whole cycles
    ///   (up to 12; pay cycles once there is a plan, calendar months before).
    ///   With six or more, the first three are set against the last three,
    ///   weighted by what was spent, and a move of ten points or more is
    ///   said in words ("Wants grew from a fifth to a third of spending").
    /// - Changes: the categories that moved most between the last two whole
    ///   cycles, in money.
    /// - Month-of-year patterns, once there is a year of entries: a category
    ///   whose usual amount in one calendar month is at least three times
    ///   its other months, a quarter or more of its year, and in every year
    ///   seen (two at least, when there are two). Labelled as an estimate.
    ///
    /// Every figure is the ledger's, at each entry's own stored rate, as
    /// the spending-by-group report adds it up; entries with no rate are
    /// counted and left out.
    /// </summary>
    public class InsightsService
    {
        private readonly ApplicationDbContext _context;
        private readonly Analytics _analytics;
        private readonly PlanService _plans;
        private readonly UserPreferences _preferences;

        public InsightsService(ApplicationDbContext context, Analytics analytics, PlanService plans, UserPreferences preferences)
        {
            _context = context;
            _analytics = analytics;
            _plans = plans;
            _preferences = preferences;
        }

        public async Task<InsightsResponse> BuildAsync(DateOnly today)
        {
            var settings = await _preferences.GetAsync();
            var currency = settings.ReportingCurrency;
            var versions = await _plans.VersionsAsync();
            var cycles = versions.Count > 0;
            var unit = cycles ? "cycle" : "month";

            var first = await _context.Transactions
                .Where(t => t.Type == TransactionType.Expense)
                .Select(t => (DateOnly?)t.Date)
                .MinAsync();

            var from = settings.LedgerStartDate is { } start && (first == null || start > first) ? start : first;

            // Whole periods before the running one, oldest first.
            var periods = new List<DateRange>();
            var cycle = PlanMath.CycleOf(versions, today);

            for (var i = 0; i < Insights.MaxPeriods && from != null; i++)
            {
                cycle = PlanMath.CycleOf(versions, cycle.Start.AddDays(-1));

                if (cycle.End < from)
                    break;

                periods.Insert(0, new DateRange(cycle.Start, cycle.End));
            }

            var unconverted = 0;
            var periodRows = new List<InsightPeriod>();
            var groupRows = new List<GroupShareRow>();
            var drift = new List<string>();
            var changes = new List<CategoryChange>();
            string? between = null;

            if (periods.Count > 0)
            {
                var flows = await _analytics.FlowsAsync(new DateRange(periods[0].Start, periods[^1].End));
                unconverted = flows.Unconverted;
                var spending = flows.Of(TransactionType.Expense).ToList();

                var totals = periods.Select(p => spending.Where(f => p.Contains(f.Date)).Sum(f => f.Amount)).ToList();
                periodRows = periods.Select((p, i) => new InsightPeriod(Label(p, cycles), p.Start, p.End, totals[i])).ToList();

                groupRows = spending
                    .GroupBy(f => f.Group ?? CategoryGroup.Other)
                    .OrderByDescending(g => g.Sum(f => f.Amount))
                    .Select(g =>
                    {
                        var amounts = periods.Select(p => g.Where(f => p.Contains(f.Date)).Sum(f => f.Amount)).ToList();
                        var shares = amounts.Select((a, i) => totals[i] == 0 ? 0 : Math.Round(a / totals[i] * 100, 1)).ToList();

                        return new GroupShareRow(g.Key, CategoryGroups.Text(g.Key), shares, amounts);
                    })
                    .ToList();

                drift = Drift(groupRows, totals, unit);

                if (periods.Count >= 2 && totals[^1] + totals[^2] > 0)
                {
                    var (a, b) = (periods[^2], periods[^1]);
                    between = $"{Label(b, cycles)} against {Label(a, cycles)}";
                    changes = Changes(spending, a, b, currency, unit);
                }
            }

            var (patterns, note) = await PatternsAsync(today, from, currency);

            return new InsightsResponse(
                currency,
                cycles ? "Pay cycles from your plan" : "Calendar months",
                periodRows,
                groupRows,
                drift,
                between,
                changes,
                patterns,
                note,
                unconverted);
        }

        /// <summary>"25 Oct – 24 Nov" for a pay cycle, "Nov 2026" for a calendar month.</summary>
        public static string Label(DateRange period, bool cycles) =>
            cycles && !(period.Start.Day == 1 && period.End == period.Start.AddMonths(1).AddDays(-1))
                ? $"{period.Start:d MMM} – {period.End:d MMM}"
                : $"{period.Start:MMM yyyy}";

        /// <summary>The first three periods against the last three, each weighted by what was spent.</summary>
        public static List<string> Drift(IReadOnlyList<GroupShareRow> groups, IReadOnlyList<decimal> totals, string unit)
        {
            var n = totals.Count;

            if (n < Insights.DriftPeriods)
                return [];

            var early = totals.Take(3).Sum();
            var late = totals.Skip(n - 3).Sum();

            if (early <= 0 || late <= 0)
                return [];

            return groups
                .Select(g => (
                    g.Name,
                    Early: g.Amounts.Take(3).Sum() / early * 100,
                    Late: g.Amounts.Skip(n - 3).Sum() / late * 100))
                .Where(g => Math.Abs(g.Late - g.Early) >= Insights.DriftPoints)
                .OrderByDescending(g => Math.Abs(g.Late - g.Early))
                .Select(g =>
                {
                    var (was, now) = (Insights.ShareWords(g.Early), Insights.ShareWords(g.Late));

                    if (was == now)
                        (was, now) = ($"{Math.Round(g.Early, 0):0}%", $"{Math.Round(g.Late, 0):0}%");

                    return $"{g.Name} {(g.Late > g.Early ? "grew" : "fell")} from {was} to {now} of spending over the last {n} {unit}s.";
                })
                .ToList();
        }

        /// <summary>The five categories that moved most between two periods, in money.</summary>
        public static List<CategoryChange> Changes(IReadOnlyList<Flow> spending, DateRange before, DateRange after, Currency currency, string unit)
        {
            string M(decimal amount) => Money.Format(amount, currency);

            return spending
                .Where(f => before.Contains(f.Date) || after.Contains(f.Date))
                .GroupBy(f => (f.CategoryId, f.Category, f.Icon))
                .Select(g => (
                    g.Key,
                    Before: g.Where(f => before.Contains(f.Date)).Sum(f => f.Amount),
                    After: g.Where(f => after.Contains(f.Date)).Sum(f => f.Amount)))
                .Where(x => x.After != x.Before)
                .OrderByDescending(x => Math.Abs(x.After - x.Before))
                .ThenBy(x => x.Key.Category)
                .Take(5)
                .Select(x =>
                {
                    var change = x.After - x.Before;
                    var name = x.Key.Category;

                    var text = x.Before == 0 ? $"{name}: {M(x.After)}, with none the {unit} before."
                        : x.After == 0 ? $"{name}: none, against {M(x.Before)} the {unit} before."
                        : change > 0 ? $"{name} rose by {M(change)}, from {M(x.Before)} to {M(x.After)}."
                        : $"{name} fell by {M(-change)}, from {M(x.Before)} to {M(x.After)}.";

                    return new CategoryChange(x.Key.CategoryId, name, x.Key.Icon, x.Before, x.After, change, text);
                })
                .ToList();
        }

        /// <summary>Costs that come in the same calendar month each year, from up to three years of whole months.</summary>
        private async Task<(List<SeasonalPattern> Patterns, string Note)> PatternsAsync(DateOnly today, DateOnly? from, Currency currency)
        {
            var lastMonth = Periods.MonthStart(today).AddMonths(-1);

            if (from == null)
                return ([], "Costs that come at the same time each year show once there is a year of entries.");

            var start = Periods.MonthStart(from.Value);

            if (start < lastMonth.AddMonths(-35))
                start = lastMonth.AddMonths(-35);

            var months = new List<DateOnly>();

            for (var m = start; m <= lastMonth; m = m.AddMonths(1))
                months.Add(m);

            if (months.Count < Insights.PatternMonths)
                return ([], $"Costs that come at the same time each year show once there is a year of entries ({months.Count} whole month{(months.Count == 1 ? "" : "s")} so far).");

            var flows = await _analytics.FlowsAsync(new DateRange(months[0], lastMonth.AddMonths(1).AddDays(-1)));
            var patterns = Patterns(flows.Of(TransactionType.Expense).ToList(), months, currency);

            return (patterns, $"Estimates from {months.Count} whole months of entries. They show what usually happens, not what will.");
        }

        /// <summary>The pattern rule on whole calendar months (oldest first, each the 1st).</summary>
        public static List<SeasonalPattern> Patterns(IReadOnlyList<Flow> spending, IReadOnlyList<DateOnly> months, Currency currency)
        {
            string M(decimal amount) => Money.Format(amount, currency);

            var count = months.Count;
            var all = spending.Sum(f => f.Amount);
            var floor = count == 0 ? 0 : all / count * 0.05m;
            var found = new List<SeasonalPattern>();

            foreach (var category in spending.GroupBy(f => (f.CategoryId, f.Category, f.Icon)))
            {
                var byMonth = months.Select(m => category.Where(f => f.Date.Year == m.Year && f.Date.Month == m.Month).Sum(f => f.Amount)).ToList();
                var total = byMonth.Sum();

                if (total <= 0)
                    continue;

                SeasonalPattern? best = null;

                for (var month = 1; month <= 12; month++)
                {
                    var at = Enumerable.Range(0, count).Where(i => months[i].Month == month).ToList();

                    if (at.Count == 0 || at.Count == count)
                        continue;

                    var inMonth = at.Sum(i => byMonth[i]);
                    var average = inMonth / at.Count;
                    var usual = (total - inMonth) / (count - at.Count);
                    var years = at.Count(i => byMonth[i] > 0);

                    if (average < floor || inMonth < total * 0.25m || average < usual * 3 || years < Math.Min(2, at.Count))
                        continue;

                    if (best != null && best.InMonth >= average)
                        continue;

                    var name = Insights.MonthName(month);

                    best = new SeasonalPattern(
                        category.Key.CategoryId,
                        category.Key.Category,
                        category.Key.Icon,
                        month,
                        Money.Round(average),
                        Money.Round(usual),
                        years,
                        $"{category.Key.Category}: about {M(Money.Round(average))} in {name}, against about {M(Money.Round(usual))} in other months. " +
                        $"An estimate from {at.Count} year{(at.Count == 1 ? "" : "s")} of {name} entries.");
                }

                if (best != null)
                    found.Add(best);
            }

            return found.OrderByDescending(p => p.InMonth).Take(5).ToList();
        }
    }
}
