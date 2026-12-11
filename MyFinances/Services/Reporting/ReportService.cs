using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services.Reporting
{
    /// <summary>
    /// The reports. Each is built as a <see cref="Report"/> table
    /// that the page, the CSV and the PDF all print from. Money in the
    /// reporting currency uses each transaction's stored conversion;
    /// budgets, goals and debts stay in their own currency.
    /// </summary>
    public class ReportService
    {
        public static readonly IReadOnlyList<ReportDefinition> All =
        [
            new("income", "Income", "arrow-down-left", "Money coming in, by category."),
            new("expenses", "Expenses", "arrow-up-right", "Money going out, by category."),
            new("income-vs-expenses", "Income vs expenses", "bar-chart", "Month by month, with what was left over."),
            new("spending-by-category", "Spending by category", "pie-chart", "Where your money went, compared with the period before."),
            new("spending-by-group", "Spending by group", "diagram-3", "Needs, family support, giving, wants and the rest, compared with the period before."),
            new("income-by-source", "Income by source", "person-down", "Who your money came from: employers, clients, family."),
            new("spending-by-recipient", "Spending by recipient", "shop", "Who your money went to: shops, family, church, landlords."),
            new("spending-by-member", "Spending by member", "people", "What each person in the household spent, the account holder included, by group."),
            new("family-support-and-giving", "Family support and giving", "gift", "Per person and month: what went inside their standing arrangement, outside it, and in all."),
            new("habit-spending", "Habit spending", "cup-hot", "Each habit category month by month, against its limit."),
            new("insights", "Spending insights", "lightning-charge", "Each group's share of spending over the last cycles, the biggest changes, and costs that come at the same time each year.", UsesRange: false),
            new("intent", "Planned, unplanned and impulse", "signpost-split", "Spending each month by whether it was planned, unplanned or on impulse, as you tagged it."),
            new("account-balances", "Account balances", "bank", "What each account held on a day, in its own currency and yours.", UsesRange: false),
            new("cash-flow", "Monthly cash flow", "water", "Everything that moved in and out of your accounts, including debt principal."),
            new("plan-vs-actual", "Plan vs actual", "list-check", "Each line of your monthly plan against what was spent, cycle by cycle."),
            new("budget-performance", "Budget performance", "speedometer", "Each budget against what was actually spent, period by period."),
            new("savings", "Saving rate", "percent", "What was saved each pay cycle, income received less spending, and the share of income it was."),
            new("savings-goals", "Savings goals", "piggy-bank", "Progress on every goal and what was put aside in the period."),
            new("debt-summary", "Debt summary", "cash-coin", "What is owed each way, repaid, and paid in interest."),
            new("people", "People", "person", "Who owes whom on a day, per person and currency, from your debts and loans.", UsesRange: false),
            new("projects", "Projects", "tools", "Spent on each project month by month against its budget, with a business project's sales."),
            new("investments", "Investments", "bar-chart-line", "Money put into each asset over time, from the amount put in and its projects, against what it is worth."),
            new("net-worth", "Net worth", "graph-up-arrow", "Everything you own less everything you owe, and how it has moved.", UsesRange: false),
            new("financial-position", "Statement of financial position", "journal-text", "What you own and owe on a day, current and non-current, beside the same day a year before.", UsesRange: false)
        ];

        private readonly ApplicationDbContext _context;
        private readonly Analytics _analytics;
        private readonly BalanceService _balances;
        private readonly CurrencyService _currency;
        private readonly BudgetService _budgets;
        private readonly GoalService _goals;
        private readonly DebtService _debts;
        private readonly NetWorthService _netWorth;
        private readonly UserPreferences _preferences;
        private readonly HabitService _habits;
        private readonly PlanService _plans;
        private readonly ArrangementService _arrangements;
        private readonly PeopleService _people;
        private readonly ProjectService _projects;
        private readonly InsightsService _insights;

        public ReportService(
            ApplicationDbContext context,
            Analytics analytics,
            BalanceService balances,
            CurrencyService currency,
            BudgetService budgets,
            GoalService goals,
            DebtService debts,
            NetWorthService netWorth,
            UserPreferences preferences,
            HabitService habits,
            PlanService plans,
            ArrangementService arrangements,
            PeopleService people,
            ProjectService projects,
            InsightsService insights)
        {
            _insights = insights;
            _people = people;
            _projects = projects;
            _plans = plans;
            _arrangements = arrangements;
            _habits = habits;
            _context = context;
            _analytics = analytics;
            _balances = balances;
            _currency = currency;
            _budgets = budgets;
            _goals = goals;
            _debts = debts;
            _netWorth = netWorth;
            _preferences = preferences;
        }

        public static ReportDefinition? Find(string? key) =>
            All.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The dates asked for, or the current financial year to date;
        /// the same rule as the website's reports page, for the app.
        /// </summary>
        public async Task<DateRange> RangeAsync(DateOnly? from, DateOnly? to)
        {
            var settings = await _preferences.GetAsync();
            var today = UserPreferences.Today;
            var year = Periods.FinancialYear(today, settings.FinancialYearStartMonth);

            var start = from ?? year.Start;
            var end = to ?? today;

            if (end < start)
                (start, end) = (end, start);

            // Keep reports to ten years so a mistyped year cannot run away.
            if (end.DayNumber - start.DayNumber > 3660)
                start = end.AddYears(-10);

            return new DateRange(start, end);
        }

        /// <summary>The quick date choices the website's report page offers.</summary>
        public static IReadOnlyList<(string Label, DateRange Range)> Presets(DateOnly today) =>
        [
            ("This month", Periods.Month(today)),
            ("Last month", Periods.Month(today.AddMonths(-1))),
            ("Last 3 months", new DateRange(Periods.MonthStart(today).AddMonths(-2), today)),
            ("This year", Periods.Year(today)),
            ("Last 12 months", new DateRange(Periods.MonthStart(today).AddMonths(-11), today))
        ];

        /// <summary>
        /// The headline figures and charts for the top of the Reports page,
        /// from the same ledger the reports themselves are built from.
        /// </summary>
        public async Task<ReportOverview> OverviewAsync(DateRange range)
        {
            var settings = await _preferences.GetAsync();
            var today = UserPreferences.Today;

            var flows = await _analytics.FlowsAsync(range);
            var before = await _analytics.FlowsAsync(Periods.Previous(range));

            var categories = Analytics.ByCategory(flows, TransactionType.Expense)
                .Where(t => t.Amount > 0)
                .OrderByDescending(t => t.Amount)
                .ToList();
            var top = categories.Take(5).Select(t => (t.Name, t.Amount)).ToList();
            var rest = categories.Skip(5).Sum(t => t.Amount);

            if (rest > 0)
                top.Add(("Other", rest));

            var sixMonths = new DateRange(Periods.MonthStart(today).AddMonths(-5), today);
            var months = await BuildAsync(Find("income-vs-expenses")!, sixMonths);

            var cycle = (await _plans.CyclesAsync(new DateRange(today, today), today))
                .FirstOrDefault(c => c.HasPlan && c.IsCurrent);

            return new ReportOverview
            {
                Range = range,
                Currency = settings.ReportingCurrency,
                Income = flows.Income,
                Spent = flows.Expenses,
                IncomeBefore = before.Income,
                SpentBefore = before.Expenses,
                Categories = top,
                Flows = months.Chart,
                Plan = cycle?.Lines
                    .Select(l => new PlanGap(l.Name, l.Amount, l.Spent))
                    .OrderByDescending(g => Math.Abs(g.Over))
                    .Take(6)
                    .OrderByDescending(g => g.Over)
                    .ToList() ?? new(),
                PlanCurrency = cycle?.Currency ?? settings.ReportingCurrency,
                Unconverted = flows.Unconverted
            };
        }

        /// <summary>The file name the website's export gives, without the extension.</summary>
        public static string ExportName(Report report) =>
            $"{report.Definition.Key}-{(report.Definition.UsesRange ? report.Range.Start.ToString("yyyy-MM-dd") + "-to-" : "")}{report.Range.End:yyyy-MM-dd}";

        public async Task<Report> BuildAsync(ReportDefinition definition, DateRange range)
        {
            var settings = await _preferences.GetAsync();

            var report = new Report
            {
                Definition = definition,
                Range = range,
                Currency = settings.ReportingCurrency
            };

            switch (definition.Key)
            {
                case "income": await ByCategoryAsync(report, TransactionType.Income); break;
                case "expenses": await ByCategoryAsync(report, TransactionType.Expense); break;
                case "income-vs-expenses": await IncomeVsExpensesAsync(report); break;
                case "spending-by-category": await SpendingAsync(report); break;
                case "spending-by-group": await GroupsAsync(report); break;
                case "income-by-source": await ByPartyAsync(report, TransactionType.Income); break;
                case "spending-by-recipient": await ByPartyAsync(report, TransactionType.Expense); break;
                case "spending-by-member": await ByMemberAsync(report); break;
                case "family-support-and-giving": await GivingAsync(report); break;
                case "habit-spending": await HabitsAsync(report); break;
                case "intent": await IntentAsync(report); break;
                case "insights": await InsightsAsync(report); break;
                case "account-balances": await BalancesAsync(report); break;
                case "cash-flow": await CashFlowAsync(report); break;
                case "plan-vs-actual": await PlanVsActualAsync(report); break;
                case "budget-performance": await BudgetsAsync(report); break;
                case "savings": await SavingRateAsync(report); break;
                case "savings-goals": await GoalsAsync(report); break;
                case "debt-summary": await DebtsAsync(report); break;
                case "people": await PeopleAsync(report); break;
                case "projects": await ProjectsAsync(report); break;
                case "investments": await InvestmentsAsync(report); break;
                case "net-worth": await NetWorthAsync(report); break;
                case "financial-position": await FinancialPositionAsync(report); break;
            }

            return report;
        }

        /// <summary>
        /// The insights as a table: each group's share of spending per whole
        /// cycle, with the drift, the biggest changes and the month-of-year
        /// patterns as notes. The same figures as the Insights page.
        /// </summary>
        private async Task InsightsAsync(Report report)
        {
            var insights = await _insights.BuildAsync(report.Range.End);

            report.Columns.Add(new("Group"));
            report.Columns.AddRange(insights.Periods.Select(p => new ReportColumn(p.Label, true)));

            foreach (var g in insights.Groups)
                report.Add([g.Name, .. g.Shares.Select(s => ReportCell.Percent(s))]);

            if (insights.Periods.Count > 0)
                report.Totals = [$"Spent ({report.Currency})", .. insights.Periods.Select(p => ReportCell.Money(p.Spent, report.Currency))];

            report.Notes.Add($"Shares of spending per {(insights.Basis.StartsWith("Pay") ? "pay cycle" : "calendar month")}, the running one left out.");
            report.Notes.AddRange(insights.Drift);

            if (insights.ChangesBetween != null && insights.Changes.Count > 0)
            {
                report.Notes.Add($"Biggest changes, {insights.ChangesBetween}:");
                report.Notes.AddRange(insights.Changes.Select(c => c.Text));
            }

            report.Notes.AddRange(insights.Patterns.Select(p => p.Text));
            report.Notes.Add(insights.PatternsNote);

            if (insights.Periods.Count == 0)
                report.Notes.Add("No whole cycle has spending yet. Insights show once there is one.");

            NoteUnconverted(report, insights.Unconverted);
        }

        private static void NoteUnconverted(Report report, int count)
        {
            if (count > 0)
            {
                report.Notes.Add(
                    $"{count} transaction(s) in the period have no exchange rate to {report.Currency} " +
                    "and are left out of these figures.");
            }
        }

        private static object Share(Report report, IEnumerable<CategoryTotal> totals)
        {
            var list = totals.ToList();
            var top = list.Take(7).ToList();
            var rest = list.Skip(7).Sum(t => t.Amount);

            var labels = top.Select(t => t.Name).ToList();
            var values = top.Select(t => t.Amount).ToList();

            if (rest > 0)
            {
                labels.Add("Other");
                values.Add(rest);
            }

            return new { labels, values, currency = report.Currency.ToString() };
        }

        private async Task ByCategoryAsync(Report report, TransactionType type)
        {
            var flows = await _analytics.FlowsAsync(report.Range);
            var totals = Analytics.ByCategory(flows, type);

            report.Columns.AddRange([new("Category"), new("Transactions", true), new($"Amount ({report.Currency})", true), new("Share", true)]);

            foreach (var t in totals)
            {
                report.Add(
                    t.Name,
                    ReportCell.Number(flows.Of(type).Count(f => f.CategoryId == t.CategoryId), "0"),
                    ReportCell.Money(t.Amount, report.Currency),
                    ReportCell.Percent(t.Share));
            }

            report.Totals =
            [
                "Total",
                ReportCell.Number(flows.Of(type).Count(), "0"),
                ReportCell.Money(totals.Sum(t => t.Amount), report.Currency),
                ReportCell.Percent(totals.Any() ? 100 : null)
            ];

            if (totals.Any())
                report.Chart = new ReportChart("share", Share(report, totals));

            NoteUnconverted(report, flows.Unconverted);
        }

        private async Task IncomeVsExpensesAsync(Report report)
        {
            var (points, unconverted) = await _analytics.SeriesAsync(Analytics.MonthsBetween(report.Range), SeriesGrain.Monthly);

            report.Columns.AddRange([new("Month"), new("Income", true), new("Expenses", true), new("Net", true), new("Saved", true)]);

            foreach (var p in points)
            {
                report.Add(
                    p.Label,
                    ReportCell.Money(p.Income, report.Currency),
                    ReportCell.Money(p.Expenses, report.Currency),
                    ReportCell.Money(p.Net, report.Currency),
                    ReportCell.Percent(p.Income > 0 ? Math.Round(p.Net / p.Income * 100, 1) : null));
            }

            var income = points.Sum(p => p.Income);
            var expenses = points.Sum(p => p.Expenses);

            report.Totals =
            [
                "Total",
                ReportCell.Money(income, report.Currency),
                ReportCell.Money(expenses, report.Currency),
                ReportCell.Money(income - expenses, report.Currency),
                ReportCell.Percent(income > 0 ? Math.Round((income - expenses) / income * 100, 1) : null)
            ];

            report.Chart = new ReportChart("flows", new
            {
                labels = points.Select(p => p.Label),
                income = points.Select(p => p.Income),
                expenses = points.Select(p => p.Expenses),
                currency = report.Currency.ToString()
            });

            report.Notes.Add("Months are counted whole, so the first and last month may run past the dates chosen.");
            NoteUnconverted(report, unconverted);
        }

        private async Task SpendingAsync(Report report)
        {
            var flows = await _analytics.FlowsAsync(report.Range);
            var before = await _analytics.FlowsAsync(Periods.Previous(report.Range));

            var now = Analytics.ByCategory(flows, TransactionType.Expense);
            var then = Analytics.ByCategory(before, TransactionType.Expense).ToDictionary(c => c.Name, c => c.Amount);

            report.Columns.AddRange([new("Category"), new("Spent", true), new("Share", true), new("Period before", true), new("Change", true)]);

            foreach (var c in now)
            {
                var previous = then.GetValueOrDefault(c.Name);

                report.Add(
                    c.Name,
                    ReportCell.Money(c.Amount, report.Currency),
                    ReportCell.Percent(c.Share),
                    ReportCell.Money(previous, report.Currency),
                    previous == 0 ? "new" : ReportCell.Percent(Math.Round((c.Amount - previous) / previous * 100, 1)));
            }

            foreach (var gone in then.Where(t => now.All(n => n.Name != t.Key)))
                report.Add(gone.Key, ReportCell.Money(0, report.Currency), ReportCell.Percent(0), ReportCell.Money(gone.Value, report.Currency), ReportCell.Percent(-100));

            report.Totals =
            [
                "Total",
                ReportCell.Money(flows.Expenses, report.Currency),
                ReportCell.Percent(now.Any() ? 100 : null),
                ReportCell.Money(before.Expenses, report.Currency),
                ReportCell.Percent(before.Expenses == 0 ? null : Math.Round((flows.Expenses - before.Expenses) / before.Expenses * 100, 1))
            ];

            if (now.Any())
                report.Chart = new ReportChart("share", Share(report, now));

            var previousRange = Periods.Previous(report.Range);
            report.Notes.Add($"The period before is {previousRange.Start:d MMM yyyy} – {previousRange.End:d MMM yyyy}.");
            NoteUnconverted(report, flows.Unconverted + before.Unconverted);
        }

        /// <summary>Spending by headline group; each group's categories are listed beside it.</summary>
        private async Task GroupsAsync(Report report)
        {
            var flows = await _analytics.FlowsAsync(report.Range);
            var before = await _analytics.FlowsAsync(Periods.Previous(report.Range));

            var now = Analytics.ByGroup(flows);
            var then = Analytics.ByGroup(before).ToDictionary(g => g.Name, g => g.Amount);

            report.Columns.AddRange([new("Group"), new("Categories"), new("Spent", true), new("Share", true), new("Period before", true), new("Change", true)]);

            foreach (var g in now)
            {
                var previous = then.GetValueOrDefault(g.Name);

                var categories = flows.Of(TransactionType.Expense)
                    .Where(f => Analytics.GroupName(f) == g.Name)
                    .GroupBy(f => f.Category)
                    .OrderByDescending(c => c.Sum(f => f.Amount))
                    .Select(c => c.Key);

                report.Add(
                    g.Name,
                    string.Join(", ", categories),
                    ReportCell.Money(g.Amount, report.Currency),
                    ReportCell.Percent(g.Share),
                    ReportCell.Money(previous, report.Currency),
                    previous == 0 ? "new" : ReportCell.Percent(Math.Round((g.Amount - previous) / previous * 100, 1)));
            }

            foreach (var gone in then.Where(t => now.All(n => n.Name != t.Key)))
                report.Add(gone.Key, "", ReportCell.Money(0, report.Currency), ReportCell.Percent(0), ReportCell.Money(gone.Value, report.Currency), ReportCell.Percent(-100));

            report.Totals =
            [
                "Total",
                "",
                ReportCell.Money(flows.Expenses, report.Currency),
                ReportCell.Percent(now.Any() ? 100 : null),
                ReportCell.Money(before.Expenses, report.Currency),
                ReportCell.Percent(before.Expenses == 0 ? null : Math.Round((flows.Expenses - before.Expenses) / before.Expenses * 100, 1))
            ];

            if (now.Any())
                report.Chart = new ReportChart("share", Share(report, now));

            var previousRange = Periods.Previous(report.Range);
            report.Notes.Add($"The period before is {previousRange.Start:d MMM yyyy} – {previousRange.End:d MMM yyyy}.");
            report.Notes.Add("Groups are set on the Categories page; a category not yet checked is grouped by its name.");
            NoteUnconverted(report, flows.Unconverted + before.Unconverted);
        }

        /// <summary>Income by who paid it, or spending by who was paid. Entries naming nobody are a row of their own.</summary>
        private async Task ByPartyAsync(Report report, TransactionType type)
        {
            var flows = await _analytics.FlowsAsync(report.Range);
            var totals = Analytics.ByParty(flows, type);
            var income = type == TransactionType.Income;

            report.Columns.AddRange([new(income ? "Source" : "Recipient"), new("Transactions", true), new($"Amount ({report.Currency})", true), new("Share", true)]);

            foreach (var t in totals)
            {
                report.Add(
                    t.Name,
                    ReportCell.Number(flows.Of(type).Count(f => f.CounterpartyId == t.CategoryId), "0"),
                    ReportCell.Money(t.Amount, report.Currency),
                    ReportCell.Percent(t.Share));
            }

            report.Totals =
            [
                "Total",
                ReportCell.Number(flows.Of(type).Count(), "0"),
                ReportCell.Money(totals.Sum(t => t.Amount), report.Currency),
                ReportCell.Percent(totals.Any() ? 100 : null)
            ];

            if (totals.Any())
                report.Chart = new ReportChart("share", Share(report, totals));

            var unnamed = flows.Of(type).Where(f => f.CounterpartyId == null).Sum(f => f.Amount);

            if (unnamed > 0)
            {
                report.Notes.Add(
                    $"{Money.Format(unnamed, report.Currency)} has no {(income ? "source" : "recipient")} named. " +
                    $"Name one on each entry (\"{(income ? "Received from" : "Paid to")}\") to see it here.");
            }

            if (!income)
                report.Notes.Add("Money lent or repaid on a debt is not spending; see the debt summary.");

            NoteUnconverted(report, flows.Unconverted);
        }

        /// <summary>
        /// Family support and giving: per person and month, what went
        /// inside their standing arrangement and outside it. Everyone with
        /// an arrangement is here, and anyone paid from the Giving or Family
        /// support groups; the total matches those entries in the ledger.
        /// </summary>
        private async Task GivingAsync(Report report)
        {
            var (rows, unconverted) = await _arrangements.GivingAsync(report.Range);
            var c = report.Currency;

            report.Columns.AddRange([new("Person"), new("Month"), new("Arrangement"), new($"Inside it ({c})", true), new($"Outside it ({c})", true), new($"Total ({c})", true)]);

            foreach (var r in rows)
            {
                report.Add(
                    r.Person,
                    r.Month.ToString("MMM yyyy"),
                    r.Arrangement ?? "None",
                    ReportCell.Money(r.Inside, c),
                    ReportCell.Money(r.Outside, c),
                    ReportCell.Money(r.Total, c));
            }

            report.Totals =
            [
                "Total",
                "",
                "",
                ReportCell.Money(rows.Sum(r => r.Inside), c),
                ReportCell.Money(rows.Sum(r => r.Outside), c),
                ReportCell.Money(rows.Sum(r => r.Total), c)
            ];

            var people = rows
                .GroupBy(r => r.Person)
                .Select(g => new CategoryTotal(null, g.Key, "person", g.Sum(r => r.Total), 0))
                .OrderByDescending(t => t.Amount)
                .ToList();

            if (people.Any(p => p.Amount > 0))
                report.Chart = new ReportChart("share", Share(report, people));

            report.Notes.Add("Payments beyond an arrangement in its period, and those marked \"outside the usual arrangement\", count outside it. " +
                "With no arrangement, all of it counts outside one.");
            report.Notes.Add("Amounts in another currency are counted against the arrangement at the rate of their own date.");
            NoteUnconverted(report, unconverted);
        }

        /// <summary>
        /// Spending month by month by intent, as the person tagged it:
        /// planned, unplanned, impulse, and what was not tagged, which is
        /// never guessed. The total matches spending in the ledger.
        /// </summary>
        private async Task IntentAsync(Report report)
        {
            var flows = await _analytics.FlowsAsync(report.Range);
            var c = report.Currency;

            report.Columns.AddRange([new("Month"), new("Planned", true), new("Unplanned", true), new("Impulse", true), new("Not tagged", true), new("Total", true), new("Unplanned and impulse", true)]);

            Contracts.IntentSplit Of(IEnumerable<Flow> rows) => Analytics.ByIntent(rows, c, "");
            ReportCell Part(Contracts.IntentSplit s) => ReportCell.Percent(s.Total > 0 ? Math.Round((s.Unplanned + s.Impulse) / s.Total * 100, 1) : null);

            foreach (var month in Analytics.MonthsBetween(report.Range))
            {
                var split = Of(flows.Rows.Where(f => month.Contains(f.Date)));

                if (split.Total == 0)
                    continue;

                report.Add(
                    month.Start.ToString("MMM yyyy"),
                    ReportCell.Money(split.Planned, c),
                    ReportCell.Money(split.Unplanned, c),
                    ReportCell.Money(split.Impulse, c),
                    ReportCell.Money(split.NotTagged, c),
                    ReportCell.Money(split.Total, c),
                    Part(split));
            }

            var all = Of(flows.Rows);

            report.Totals =
            [
                "Total",
                ReportCell.Money(all.Planned, c),
                ReportCell.Money(all.Unplanned, c),
                ReportCell.Money(all.Impulse, c),
                ReportCell.Money(all.NotTagged, c),
                ReportCell.Money(all.Total, c),
                Part(all)
            ];

            if (all.Total > 0)
            {
                report.Chart = new ReportChart("share", Share(report,
                [
                    new CategoryTotal(null, "Planned", "check2", all.Planned, 0),
                    new CategoryTotal(null, "Unplanned", "signpost-split", all.Unplanned, 0),
                    new CategoryTotal(null, "Impulse", "lightning-charge", all.Impulse, 0),
                    new CategoryTotal(null, "Not tagged", "tag", all.NotTagged, 0)
                ]));
            }

            report.Notes.Add("The tag is optional, so an entry with none is \"not tagged\", never counted as planned or unplanned.");
            NoteUnconverted(report, flows.Unconverted);
        }

        /// <summary>
        /// Spending per household member across the headline groups.
        /// Spending with no spender recorded is a row of its own, last,
        /// and is never shared out among the members.
        /// </summary>
        private async Task ByMemberAsync(Report report)
        {
            var flows = await _analytics.FlowsAsync(report.Range);
            var spending = flows.Of(TransactionType.Expense).ToList();
            var members = Analytics.ByMember(flows);

            var groups = Contracts.CategoryGroups.All
                .Select(Contracts.CategoryGroups.Text)
                .Where(g => spending.Any(f => Analytics.GroupName(f) == g))
                .ToList();

            report.Columns.Add(new("Member"));
            report.Columns.AddRange(groups.Select(g => new ReportColumn(g, true)));
            report.Columns.AddRange([new($"Total ({report.Currency})", true), new("Share", true)]);

            foreach (var m in members)
            {
                var theirs = spending.Where(f => f.SpenderId == m.CategoryId).ToList();
                var cells = new List<ReportCell> { m.Name };

                cells.AddRange(groups.Select(g => ReportCell.Money(theirs.Where(f => Analytics.GroupName(f) == g).Sum(f => f.Amount), report.Currency)));
                cells.Add(ReportCell.Money(m.Amount, report.Currency));
                cells.Add(ReportCell.Percent(m.Share));

                report.Add(cells.ToArray());
            }

            var totals = new List<ReportCell> { "Total" };
            totals.AddRange(groups.Select(g => ReportCell.Money(spending.Where(f => Analytics.GroupName(f) == g).Sum(f => f.Amount), report.Currency)));
            totals.Add(ReportCell.Money(flows.Expenses, report.Currency));
            totals.Add(ReportCell.Percent(members.Any() ? 100 : null));
            report.Totals = totals;

            if (members.Any())
                report.Chart = new ReportChart("share", Share(report, members));

            var unrecorded = spending.Where(f => f.SpenderId == null).Sum(f => f.Amount);

            if (unrecorded > 0)
            {
                report.Notes.Add(
                    $"{Money.Format(unrecorded, report.Currency)} of spending has no spender recorded, so each member's figure may be incomplete. " +
                    "Pick who spent it (\"Spent by\") on each expense to see it here.");
            }

            report.Notes.Add("Every member is shown the same way, the account holder included.");
            NoteUnconverted(report, flows.Unconverted);
        }

        /// <summary>
        /// Each habit category month by month against its limit. Months
        /// are cut to the dates chosen, so the total matches the ledger.
        /// </summary>
        private async Task HabitsAsync(Report report)
        {
            var habits = await _habits.HabitsAsync();
            var flows = await _analytics.FlowsAsync(report.Range);
            var spending = flows.Of(TransactionType.Expense).ToList();

            var months = Analytics.MonthsBetween(report.Range)
                .Select(m => new DateRange(m.Start < report.Range.Start ? report.Range.Start : m.Start, m.End > report.Range.End ? report.Range.End : m.End))
                .ToList();

            report.Columns.AddRange([new("Month"), new("Habit"), new($"Spent ({report.Currency})", true), new("Monthly limit", true), new("Above the limit", true)]);

            decimal spentTotal = 0, limitTotal = 0, aboveTotal = 0;
            var totals = new List<CategoryTotal>();

            foreach (var month in months)
            {
                foreach (var h in habits)
                {
                    var spent = spending.Where(f => f.CategoryId == h.Id && month.Contains(f.Date)).Sum(f => f.Amount);
                    var above = h.MonthlyLimit is { } limit && spent > limit ? spent - limit : 0;

                    spentTotal += spent;
                    limitTotal += h.MonthlyLimit ?? 0;
                    aboveTotal += above;

                    report.Add(
                        Analytics.Label(month, SeriesGrain.Monthly),
                        h.Name,
                        ReportCell.Money(spent, report.Currency),
                        h.MonthlyLimit is { } l ? ReportCell.Money(l, report.Currency) : "no limit",
                        h.MonthlyLimit == null ? "—" : ReportCell.Money(above, report.Currency));
                }
            }

            report.Totals =
            [
                "Total",
                "",
                ReportCell.Money(spentTotal, report.Currency),
                ReportCell.Money(limitTotal, report.Currency),
                ReportCell.Money(aboveTotal, report.Currency)
            ];

            foreach (var h in habits)
            {
                var all = spending.Where(f => f.CategoryId == h.Id).Sum(f => f.Amount);
                totals.Add(new CategoryTotal(h.Id, h.Name, h.Icon, all, spentTotal == 0 ? 0 : Math.Round(all / spentTotal * 100, 1)));

                var monthsAbove = h.MonthlyLimit is { } limit
                    ? months.Count(m => spending.Where(f => f.CategoryId == h.Id && m.Contains(f.Date)).Sum(f => f.Amount) > limit)
                    : 0;

                report.Notes.Add(h.MonthlyLimit == null
                    ? $"{h.Name} came to {Money.Format(all, report.Currency)} in the period, with no monthly limit set."
                    : $"{h.Name} came to {Money.Format(all, report.Currency)} in the period and was above its limit in {monthsAbove} of {months.Count} month{(months.Count == 1 ? "" : "s")}.");
            }

            if (totals.Any(t => t.Amount > 0))
                report.Chart = new ReportChart("share", Share(report, totals.Where(t => t.Amount > 0).OrderByDescending(t => t.Amount)));

            if (habits.Count == 0)
                report.Notes.Add("No category is marked as a habit yet. Mark one (alcohol, betting, takeaways…) on the Categories page.");
            else
                report.Notes.Add("The first and last month count only the days in the dates chosen; limits are shown for the whole month.");

            NoteUnconverted(report, flows.Unconverted);
        }

        private async Task BalancesAsync(Report report)
        {
            var day = report.Range.End;
            var rates = await _currency.LoadAsync();
            var balances = await _balances.BalancesAsync(includeArchived: true, asOf: day);

            report.Columns.AddRange([new("Account"), new("Type"), new("Currency"), new("Balance", true), new($"In {report.Currency}", true), new("Rate used", true)]);

            var total = new ConvertedTotal { Currency = report.Currency };

            foreach (var b in balances.Where(b => !b.Account.IsArchived || b.Balance != 0))
            {
                var quote = rates.Find(b.Currency, report.Currency, day);
                total.Add(b.Balance, b.Currency, rates, day);

                report.Add(
                    b.Account.Name + (b.Account.IsArchived ? " (archived)" : ""),
                    b.Account.Type.Text(),
                    b.Currency.ToString(),
                    ReportCell.Money(b.Balance, b.Currency),
                    quote == null ? "no rate" : ReportCell.Money(Money.Round(b.Balance * quote.Rate), report.Currency),
                    quote == null ? "—" : b.Currency == report.Currency ? "—" : new ReportCell($"{quote.Rate:0.########} ({quote.EffectiveDate:d MMM yyyy})", quote.Rate));
            }

            report.Totals = ["Total", "", "", "", ReportCell.Money(total.Amount, report.Currency), ""];

            foreach (var (currency, amount) in total.Unconverted)
                report.Notes.Add($"{Money.Format(amount, currency)} is left out of the total: no {currency} → {report.Currency} rate on or before this day.");

            report.Notes.Add("Balances are the opening balance plus every transaction up to and including this day.");
        }

        private async Task CashFlowAsync(Report report)
        {
            var months = Analytics.MonthsBetween(report.Range);
            var flows = await _analytics.FlowsAsync(new DateRange(months[0].Start, months[^1].End));

            report.Columns.AddRange([
                new("Month"), new("Income", true), new("Debt received", true),
                new("Expenses", true), new("Debt paid", true), new("Net cash flow", true)
            ]);

            decimal Sum(DateRange m, TransactionType type) => flows.Of(type).Where(f => m.Contains(f.Date)).Sum(f => f.Amount);

            foreach (var m in months)
            {
                var income = Sum(m, TransactionType.Income);
                var debtIn = Sum(m, TransactionType.DebtIn);
                var expenses = Sum(m, TransactionType.Expense);
                var debtOut = Sum(m, TransactionType.DebtOut);

                report.Add(
                    m.Start.ToString("MMM yyyy"),
                    ReportCell.Money(income, report.Currency),
                    ReportCell.Money(debtIn, report.Currency),
                    ReportCell.Money(expenses, report.Currency),
                    ReportCell.Money(debtOut, report.Currency),
                    ReportCell.Money(income + debtIn - expenses - debtOut, report.Currency));
            }

            report.Totals =
            [
                "Total",
                ReportCell.Money(flows.Income, report.Currency),
                ReportCell.Money(flows.DebtIn, report.Currency),
                ReportCell.Money(flows.Expenses, report.Currency),
                ReportCell.Money(flows.DebtOut, report.Currency),
                ReportCell.Money(flows.Income + flows.DebtIn - flows.Expenses - flows.DebtOut, report.Currency)
            ];

            report.Notes.Add("Transfers between your own accounts are not cash flow and are left out.");
            report.Notes.Add("Debt received and paid is principal only; interest is already in income or expenses.");
            NoteUnconverted(report, flows.Unconverted);
        }

        /// <summary>
        /// Every plan cycle that overlaps the dates, each line planned
        /// against spent, with spending no line takes as "Not in the
        /// plan", so a cycle's actual is all its spending. Whole cycles are
        /// counted, in each plan's own currency.
        /// </summary>
        private async Task PlanVsActualAsync(Report report)
        {
            var cycles = (await _plans.CyclesAsync(report.Range, UserPreferences.Today)).Where(c => c.HasPlan).ToList();

            report.Columns.AddRange([new("Cycle"), new("Line"), new("Planned", true), new("Actual", true), new("Difference", true), new("Status")]);

            if (cycles.Count == 0)
            {
                report.Notes.Add("No plan ran in these dates. Set up your monthly plan under Plan.");
                return;
            }

            foreach (var cycle in cycles)
            {
                var label = cycle.CycleStart.Year == cycle.CycleEnd.Year
                    ? $"{cycle.CycleStart:d MMM} – {cycle.CycleEnd:d MMM yyyy}"
                    : $"{cycle.CycleStart:d MMM yyyy} – {cycle.CycleEnd:d MMM yyyy}";
                var c = cycle.Currency;

                foreach (var line in cycle.Lines)
                {
                    report.Add(
                        label,
                        line.Name,
                        ReportCell.Money(line.Amount, c),
                        ReportCell.Money(line.Spent, c),
                        ReportCell.Money(line.Amount - line.Spent, c),
                        Contracts.Plans.Text(line.Status));
                }

                if (cycle.NotInPlan is { } outside)
                    report.Add(label, Contracts.Plans.NotInPlan, ReportCell.Money(0, c), ReportCell.Money(outside.Spent, c), ReportCell.Money(-outside.Spent, c), "Not planned");

                if (cycle.MissingRates.Count > 0)
                    report.Notes.Add($"{label}: {cycle.MissingRates.Count} amount(s) had no rate to {c} and are not counted.");
            }

            var currencies = cycles.Select(x => x.Currency).Distinct().ToList();

            if (currencies.Count == 1)
            {
                var c = currencies[0];
                var planned = cycles.Sum(x => x.Lines.Sum(l => l.Amount));
                var actual = cycles.Sum(x => x.Spent);

                report.Totals = ["Total", "", ReportCell.Money(planned, c), ReportCell.Money(actual, c), ReportCell.Money(planned - actual, c), ""];
            }

            report.Notes.Add("Whole cycles are shown, from payday to the day before the next, so they can start before or end after the dates chosen. " +
                "Planned includes anything carried over from the cycle before. A positive difference is money left; a negative one is spending above plan.");
        }

        private async Task BudgetsAsync(Report report)
        {
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();

            var budgets = await _context.Budgets.AsNoTracking().Include(b => b.Category).OrderBy(b => b.Name).ToListAsync();

            var spending = await _context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.Date <= report.Range.End)
                .ToListAsync();

            report.Columns.AddRange([new("Budget"), new("Period"), new("Budgeted", true), new("Spent", true), new("Remaining", true), new("Used", true), new("Status")]);

            foreach (var budget in budgets)
            {
                var window = Periods.BudgetWindow(budget, report.Range.Start);
                ReportMeter? latest = null;

                while (window.Start <= report.Range.End)
                {
                    if (Periods.BudgetRuns(budget, window))
                    {
                        var (spent, unconverted) = BudgetService.Total(
                            spending.Where(t => t.CategoryId == budget.CategoryId && window.Contains(t.Date)),
                            budget.Currency,
                            rates);

                        var status = BudgetService.Rate(budget, window, spent, unconverted, settings);

                        report.Add(
                            budget.Name,
                            $"{window.Start:d MMM yyyy} – {window.End:d MMM yyyy}",
                            ReportCell.Money(budget.Amount, budget.Currency),
                            ReportCell.Money(spent, budget.Currency),
                            ReportCell.Money(status.Remaining, budget.Currency),
                            ReportCell.Percent(status.Percent),
                            status.State switch { BudgetState.Over => "Over", BudgetState.Warning => "Near limit", _ => "On track" });

                        var left = budget.Amount - spent;
                        latest = new ReportMeter(
                            budget.Name,
                            $"{Money.Format(spent, budget.Currency)} of {Money.Format(budget.Amount, budget.Currency)} · " +
                                $"{Money.Format(Math.Abs(left), budget.Currency)} {(left < 0 ? "over" : "left")}",
                            status.Percent,
                            left < 0);

                        if (unconverted > 0)
                            report.Notes.Add($"{budget.Name}, {window.Start:MMM yyyy}: {unconverted} expense(s) had no rate to {budget.Currency} and are not counted.");
                    }

                    window = Periods.BudgetWindow(budget, window.End.AddDays(1));
                }

                // The meter shows each budget's latest period in the dates chosen.
                if (latest != null)
                    report.Meters.Add(latest);
            }

            report.Notes.Add($"Near limit from {settings.BudgetWarningPercent}%, over from {settings.BudgetLimitPercent}%. Amounts are in each budget's own currency.");
        }

        /// <summary>
        /// Saving per pay cycle, straight from the ledger: income received
        /// less spending (transfers, debt principal and goal contributions
        /// are neither), so each row adds up to the entries of its cycle.
        /// </summary>
        private async Task SavingRateAsync(Report report)
        {
            var today = UserPreferences.Today;
            var cycles = await _plans.CyclesAsync(report.Range, today, 60);

            report.Columns.AddRange([new("Cycle"), new("Income received", true), new("Spending", true), new("Saved", true), new("Saving rate", true)]);

            foreach (var cycle in cycles)
            {
                var label = cycle.CycleStart.Year == cycle.CycleEnd.Year
                    ? $"{cycle.CycleStart:d MMM} – {cycle.CycleEnd:d MMM yyyy}"
                    : $"{cycle.CycleStart:d MMM yyyy} – {cycle.CycleEnd:d MMM yyyy}";
                var c = cycle.Currency;
                var row = SavingsService.Cycle(cycle);

                report.Add(
                    cycle.IsCurrent ? label + " (running)" : label,
                    ReportCell.Money(row.Income, c),
                    ReportCell.Money(row.Spent, c),
                    ReportCell.Money(row.Saved, c),
                    ReportCell.Percent(row.Rate));

                if (cycle.MissingRates.Count > 0)
                    report.Notes.Add($"{label}: {cycle.MissingRates.Count} amount(s) had no rate to {c} and are not counted.");
            }

            var currencies = cycles.Select(x => x.Currency).Distinct().ToList();

            if (cycles.Count > 0 && currencies.Count == 1)
            {
                var c = currencies[0];
                var income = cycles.Sum(x => x.Income.Received);
                var spent = cycles.Sum(x => x.Spent);

                report.Totals = ["Total", ReportCell.Money(income, c), ReportCell.Money(spent, c), ReportCell.Money(income - spent, c), ReportCell.Percent(GoalMath.Rate(income - spent, income))];
                report.Chart = new ReportChart("line", new
                {
                    label = "Saved",
                    labels = cycles.Select(x => x.CycleStart.ToString("d MMM yyyy")).ToList(),
                    values = cycles.Select(x => x.Saving.SoFar).ToList(),
                    currency = c.ToString()
                });
            }

            report.Notes.Add("Whole pay cycles are shown, from payday to the day before the next, so they can start before or end after the dates chosen. " +
                "Saved is income received less spending in the cycle, from your entries; transfers, goal contributions and debt principal are neither. " +
                "The saving rate is saved ÷ income received.");
        }

        private async Task GoalsAsync(Report report)
        {
            var goals = await _goals.ListAsync();

            var inPeriod = await _context.GoalContributions.AsNoTracking()
                .Where(c => c.Date >= report.Range.Start && c.Date <= report.Range.End)
                .GroupBy(c => c.GoalId)
                .Select(g => new { g.Key, Total = g.Sum(c => c.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);

            report.Columns.AddRange([new("Goal"), new("Status"), new("Target", true), new("Saved", true), new("Remaining", true), new("Done", true), new("In this period", true), new("Target date")]);

            foreach (var g in goals)
            {
                report.Add(
                    g.Goal.Name,
                    g.Goal.Status.ToString(),
                    ReportCell.Money(g.Goal.TargetAmount, g.Goal.Currency),
                    ReportCell.Money(g.Saved, g.Goal.Currency),
                    ReportCell.Money(g.Remaining, g.Goal.Currency),
                    ReportCell.Percent(g.Percent),
                    ReportCell.Money(inPeriod.GetValueOrDefault(g.Goal.Id), g.Goal.Currency),
                    g.Goal.TargetDate?.ToString("d MMM yyyy") ?? "—");

                if (g.Goal.Status != GoalStatus.Cancelled)
                {
                    report.Meters.Add(new ReportMeter(
                        g.Goal.Name,
                        $"{Money.Format(g.Saved, g.Goal.Currency)} of {Money.Format(g.Goal.TargetAmount, g.Goal.Currency)}",
                        g.Percent,
                        false));
                }
            }

            report.Notes.Add("Saved is everything put towards the goal to date; each goal is in its own currency.");
        }

        private async Task DebtsAsync(Report report)
        {
            var debts = await _debts.ListAsync();

            var paid = await _context.DebtPayments.AsNoTracking()
                .Where(p => p.Date >= report.Range.Start && p.Date <= report.Range.End)
                .GroupBy(p => p.DebtId)
                .Select(g => new { g.Key, Principal = g.Sum(p => p.Principal), Interest = g.Sum(p => p.Interest) })
                .ToDictionaryAsync(x => x.Key);

            report.Columns.AddRange([
                new("Debt"), new("Direction"), new("Original", true), new("Repaid", true), new("Interest", true),
                new("Outstanding", true), new("Paid in period", true), new("Due"), new("Status")
            ]);

            foreach (var s in debts)
            {
                var d = s.Debt;
                var period = paid.TryGetValue(d.Id, out var p) ? p.Principal + p.Interest : 0;

                report.Add(
                    $"{d.Description} ({d.Counterparty})",
                    d.Direction == DebtDirection.IOwe ? "I owe" : "Owed to me",
                    ReportCell.Money(d.OriginalAmount, d.Currency),
                    ReportCell.Money(s.PrincipalPaid, d.Currency),
                    ReportCell.Money(s.InterestPaid, d.Currency),
                    ReportCell.Money(s.Outstanding, d.Currency),
                    ReportCell.Money(period, d.Currency),
                    d.DueDate?.ToString("d MMM yyyy") ?? "—",
                    s.IsOverdue ? "Overdue" : d.Status.Text());
            }

            report.Notes.Add("Repaid and interest are totals to date; paid in period covers the dates chosen. Each debt is in its own currency.");
        }

        /// <summary>
        /// Who owes whom on the day chosen: one row per person and
        /// currency, from the debts module, so on today's date it matches
        /// People and Debts and loans to the cent. Currencies are totalled
        /// apart, never added together.
        /// </summary>
        private async Task PeopleAsync(Report report)
        {
            var rows = await _people.AsOfAsync(report.Range.End);

            report.Columns.AddRange([new("Person"), new("Currency"), new("Owes you", true), new("You owe", true), new("Net", true), new("Standing")]);

            foreach (var (name, currency, owedToMe, iOwe) in rows)
            {
                var net = owedToMe - iOwe;

                report.Add(
                    name,
                    currency.ToString(),
                    ReportCell.Money(owedToMe, currency),
                    ReportCell.Money(iOwe, currency),
                    ReportCell.Money(net, currency),
                    net > 0 ? "Owes you" : net < 0 ? "You owe" : "Even");
            }

            var totals = rows.GroupBy(r => r.Currency).OrderBy(g => g.Key).ToList();

            if (totals.Count == 1)
            {
                var c = totals[0].Key;
                var owed = totals[0].Sum(r => r.OwedToMe);
                var owe = totals[0].Sum(r => r.IOwe);
                report.Totals = ["Total", c.ToString(), ReportCell.Money(owed, c), ReportCell.Money(owe, c), ReportCell.Money(owed - owe, c), ""];
            }
            else
            {
                foreach (var g in totals)
                {
                    var owed = g.Sum(r => r.OwedToMe);
                    var owe = g.Sum(r => r.IOwe);
                    report.Notes.Add($"In {g.Key}: owed to you {Money.Format(owed, g.Key)}, you owe {Money.Format(owe, g.Key)}, net {Money.Format(owed - owe, g.Key)}.");
                }
            }

            if (rows.Count == 0)
                report.Notes.Add("Nobody owed you, and you owed nobody, on this day.");

            report.Notes.Add("Each debt counts from its start date, less principal repaid by this day. Debts written off are left out. Each currency is totalled on its own.");
        }

        /// <summary>
        /// Each project month by month: spending tagged to it in the month,
        /// a business project's sales, everything spent to the end of the
        /// month, and the budget left. Straight from the ledger, in each
        /// project's own currency, so a project's months add up to its
        /// tagged spending. Months with nothing tagged are left out.
        /// </summary>
        private async Task ProjectsAsync(Report report)
        {
            var projects = await _context.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
            var entries = await _context.Transactions.AsNoTracking()
                .Where(t => t.ProjectId != null && t.Date <= report.Range.End
                    && (t.Type == TransactionType.Expense || t.Type == TransactionType.Income))
                .ToListAsync();
            var rates = await _currency.LoadAsync();

            report.Columns.AddRange([new("Project"), new("Month"), new("Spent", true), new("Sales in", true), new("Spent to date", true), new("Budget", true), new("Left", true)]);

            var spentIn = new Dictionary<Currency, decimal>();
            var salesIn = new Dictionary<Currency, decimal>();

            foreach (var p in projects)
            {
                var c = p.Currency;
                var unconverted = 0;
                var mine = new List<(Transaction Entry, decimal Amount)>();

                foreach (var t in entries.Where(e => e.ProjectId == p.Id))
                {
                    if (ProjectService.In(t, c, rates) is { } amount)
                        mine.Add((t, amount));
                    else if (t.Date >= report.Range.Start)
                        unconverted++;
                }

                var toDate = mine.Where(x => x.Entry.Type == TransactionType.Expense && x.Entry.Date < report.Range.Start).Sum(x => x.Amount);

                foreach (var month in mine.Where(x => x.Entry.Date >= report.Range.Start).GroupBy(x => Periods.MonthStart(x.Entry.Date)).OrderBy(g => g.Key))
                {
                    var spent = month.Where(x => x.Entry.Type == TransactionType.Expense).Sum(x => x.Amount);
                    var sales = month.Where(x => x.Entry.Type == TransactionType.Income).Sum(x => x.Amount);
                    toDate += spent;

                    spentIn[c] = spentIn.GetValueOrDefault(c) + spent;

                    if (p.IsBusiness)
                        salesIn[c] = salesIn.GetValueOrDefault(c) + sales;

                    report.Add(
                        p.Name,
                        month.Key.ToString("MMM yyyy"),
                        ReportCell.Money(spent, c),
                        p.IsBusiness ? ReportCell.Money(sales, c) : "—",
                        ReportCell.Money(toDate, c),
                        p.Budget > 0 ? ReportCell.Money(p.Budget, c) : "—",
                        p.Budget > 0 ? ReportCell.Money(p.Budget - toDate, c) : "—");
                }

                if (unconverted > 0)
                    report.Notes.Add($"{p.Name}: {unconverted} entr{(unconverted == 1 ? "y has" : "ies have")} no rate to {c} and {(unconverted == 1 ? "is" : "are")} not counted.");
            }

            if (spentIn.Count == 1)
            {
                var c = spentIn.Keys.Single();
                report.Totals = ["Total", "", ReportCell.Money(spentIn[c], c), salesIn.Count > 0 ? ReportCell.Money(salesIn.GetValueOrDefault(c), c) : "—", "", "", ""];
            }
            else
            {
                foreach (var (c, spent) in spentIn.OrderBy(x => x.Key))
                    report.Notes.Add($"In {c}: spent {Money.Format(spent, c)}{(salesIn.TryGetValue(c, out var sales) ? $", sales in {Money.Format(sales, c)}" : "")}.");
            }

            if (report.Rows.Count == 0)
                report.Notes.Add(projects.Count == 0 ? "No projects yet. Add one under Plan, Invest." : "Nothing was tagged to a project in this period.");

            report.Notes.Add("Spent is the spending tagged to each project, in the project's own currency; an entry in another currency counts at its stored conversion or the rate on its date. " +
                "Sales in is a business project's income. What an owner takes out is a transfer, so it is in neither. Left is the budget less everything spent to the end of that month.");
        }

        /// <summary>
        /// Each asset with money put in, month by month: what went in (the
        /// amount put in, counted from the day it was acquired, and the
        /// spending of the projects that build it), the total to the end of
        /// the month, the value then, and the gain or loss. On the last day
        /// the total equals the asset's cost on the Invest view.
        /// </summary>
        private async Task InvestmentsAsync(Report report)
        {
            var holdings = await _context.Holdings.AsNoTracking()
                .Include(h => h.Valuations)
                .Where(h => h.Kind == HoldingKind.Asset)
                .OrderBy(h => h.Name)
                .ToListAsync();
            var spending = await _context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.Project != null && t.Project.HoldingId != null && t.Date <= report.Range.End)
                .Select(t => new { HoldingId = t.Project!.HoldingId!.Value, Entry = t })
                .ToListAsync();
            var rates = await _currency.LoadAsync();

            report.Columns.AddRange([new("Asset"), new("Month"), new("Put in", true), new("From projects", true), new("Invested to date", true), new("Value", true), new("Gain or loss", true)]);

            var months = new List<DateOnly>();

            for (var m = Periods.MonthStart(report.Range.Start); m <= report.Range.End; m = m.AddMonths(1))
                months.Add(m);

            var chart = new Dictionary<Currency, decimal[]>();

            foreach (var h in holdings)
            {
                var c = h.Currency;
                var since = ProjectService.PutInOn(h.AcquiredOn, h.Valuations.Min(v => (DateOnly?)v.Date), h.CreatedAt);
                var unconverted = 0;
                var projects = new List<(DateOnly Date, decimal Amount)>();

                foreach (var t in spending.Where(s => s.HoldingId == h.Id).Select(s => s.Entry))
                {
                    if (ProjectService.In(t, c, rates) is { } amount)
                        projects.Add((t.Date, amount));
                    else
                        unconverted++;
                }

                if (h.AmountPutIn == null && projects.Count == 0)
                    continue;

                for (var i = 0; i < months.Count; i++)
                {
                    var start = months[i] < report.Range.Start ? report.Range.Start : months[i];
                    var end = months[i].AddMonths(1).AddDays(-1);

                    if (end > report.Range.End)
                        end = report.Range.End;

                    var putIn = h.AmountPutIn != null && since >= start && since <= end ? h.AmountPutIn.Value : 0;
                    var fromProjects = projects.Where(x => x.Date >= start && x.Date <= end).Sum(x => x.Amount);
                    var toDate = (h.AmountPutIn != null && since <= end ? h.AmountPutIn.Value : 0) + projects.Where(x => x.Date <= end).Sum(x => x.Amount);
                    var value = h.Valuations.Where(v => v.Date <= end).OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).Select(v => (decimal?)v.Value).FirstOrDefault();

                    // Nothing in yet and nothing to value: the asset had not started.
                    if (toDate == 0 && value == null)
                        continue;

                    report.Add(
                        h.Name,
                        months[i].ToString("MMM yyyy"),
                        ReportCell.Money(putIn + fromProjects, c),
                        ReportCell.Money(fromProjects, c),
                        ReportCell.Money(toDate, c),
                        value == null ? "—" : ReportCell.Money(value.Value, c),
                        value == null || toDate == 0 ? "—" : ReportCell.Money(value.Value - toDate, c));

                    if (!chart.TryGetValue(c, out var line))
                        chart[c] = line = new decimal[months.Count];

                    line[i] += toDate;
                }

                if (unconverted > 0)
                    report.Notes.Add($"{h.Name}: {unconverted} project entr{(unconverted == 1 ? "y has" : "ies have")} no rate to {c} and {(unconverted == 1 ? "is" : "are")} left out.");
            }

            if (chart.Count == 1 && chart.Keys.Single() == report.Currency && report.Rows.Count > 0)
            {
                var (c, values) = chart.Single();
                report.Chart = new ReportChart("line", new
                {
                    label = "Invested to date",
                    labels = months.Select(m => m.ToString("MMM yyyy")).ToList(),
                    values = values.ToList(),
                    currency = c.ToString()
                });
            }

            if (report.Rows.Count == 0)
                report.Notes.Add("No asset has an amount put in or a project building it yet.");

            report.Notes.Add("Put in is the amount put in, counted in the month the asset was acquired (or first valued), plus the spending of the projects that build it. " +
                "Each asset is in its own currency. Value is the latest valuation on or before the month end; gain or loss is the value less what was invested to date.");
        }

        /// <summary>
        /// The net worth statement laid out as a statement of financial position:
        /// assets, then liabilities, each split into current and non-current with
        /// subtotals, and the same day a year before beside it.
        /// </summary>
        private async Task FinancialPositionAsync(Report report)
        {
            var day = report.Range.End;
            var before = day.AddYears(-1);
            var now = await _netWorth.StatementAsync(day);
            var then = await _netWorth.StatementAsync(before);
            var c = report.Currency;

            report.Columns.AddRange([
                new("Item"), new("Currency"), new("Value", true),
                new($"{day:d MMM yyyy}", true), new($"{before:d MMM yyyy}", true)]);

            // An overdrawn account is money owed, so it sits with the current liabilities.
            static (bool Liability, bool Current, decimal Amount, decimal? Converted) Place(NetWorthLine l) =>
                !l.IsLiability && l.Original < 0
                    ? (true, true, -l.Original, -l.Converted)
                    : (l.IsLiability, l.Current, l.Original, l.Converted);

            // Lines are matched across the two days by the record they come from.
            var lines = now.Lines.Select(l => (Line: l, Now: true))
                .Concat(then.Lines.Where(t => !now.Lines.Any(n => Key(n) == Key(t))).Select(l => (Line: l, Now: false)))
                .Select(x => (x.Line, x.Now, Place: Place(x.Line)))
                .ToList();

            string Key(NetWorthLine l) => l.Url ?? l.Group + "|" + l.Name;

            decimal? Earlier(NetWorthLine l)
            {
                var match = then.Lines.FirstOrDefault(t => Key(t) == Key(l));
                return match == null ? null : Place(match).Converted;
            }

            ReportCell Converted(decimal? value) => value == null ? "—" : ReportCell.Money(value.Value, c);

            (decimal Now, decimal Then) Section(bool liability, bool current, string heading)
            {
                var items = lines.Where(x => x.Place.Liability == liability && x.Place.Current == current)
                    .OrderBy(x => x.Line.Group).ThenBy(x => x.Line.Name)
                    .ToList();

                if (items.Count == 0)
                    return (0, 0);

                report.AddHeading(heading);

                decimal totalNow = 0, totalThen = 0;

                foreach (var (line, isNow, place) in items)
                {
                    var earlier = Earlier(line);
                    var shownNow = isNow ? place.Converted : null;

                    totalNow += shownNow ?? 0;
                    totalThen += earlier ?? 0;

                    report.Add(
                        $"{line.Name}",
                        line.Currency.ToString(),
                        isNow ? ReportCell.Money(place.Amount, line.Currency) : "—",
                        isNow ? (shownNow == null ? "no rate" : ReportCell.Money(shownNow.Value, c)) : "—",
                        Converted(earlier));
                }

                report.AddSubtotal($"Total {heading.ToLowerInvariant()}", "", "", ReportCell.Money(totalNow, c), ReportCell.Money(totalThen, c));

                return (totalNow, totalThen);
            }

            report.AddHeading("Assets");
            var currentAssets = Section(false, true, "Current assets");
            var otherAssets = Section(false, false, "Non-current assets");
            var assets = (Now: currentAssets.Now + otherAssets.Now, Then: currentAssets.Then + otherAssets.Then);
            report.AddSubtotal("Total assets", "", "", ReportCell.Money(assets.Now, c), ReportCell.Money(assets.Then, c));

            report.AddHeading("Liabilities");
            var currentOwed = Section(true, true, "Current liabilities");
            var otherOwed = Section(true, false, "Non-current liabilities");
            var owed = (Now: currentOwed.Now + otherOwed.Now, Then: currentOwed.Then + otherOwed.Then);
            report.AddSubtotal("Total liabilities", "", "", ReportCell.Money(owed.Now, c), ReportCell.Money(owed.Then, c));

            report.Totals = ["Net worth", "", "", ReportCell.Money(assets.Now - owed.Now, c), ReportCell.Money(assets.Then - owed.Then, c)];

            if (now.Lines.Count == 0 && then.Lines.Count == 0)
            {
                report.Rows.Clear();
                report.Totals = null;
            }

            foreach (var line in now.Unconverted)
                report.Notes.Add($"{line.Name} ({Money.Format(line.Original, line.Currency)}) is left out of the totals: no rate to {c}.");

            report.Notes.Add($"Values are on {day:d MMM yyyy}, beside {before:d MMM yyyy}, in {c} at the rates recorded for each day. Value is in the item's own currency.");
            report.Notes.Add("Current means within a year: money in accounts, money owed that is due within a year (or has no due date and no repayment plan), and other obligations. " +
                "Possessions, loans and debts repaid over time are non-current. An overdrawn account counts as a current liability.");
        }

        private async Task NetWorthAsync(Report report)
        {
            var statement = await _netWorth.StatementAsync(report.Range.End);

            report.Columns.AddRange([new("Group"), new("Item"), new("Currency"), new("Value", true), new($"In {report.Currency}", true)]);

            foreach (var line in statement.Lines.OrderBy(l => l.IsLiability).ThenBy(l => l.Group))
            {
                var sign = line.IsLiability ? -1 : 1;

                report.Add(
                    line.Group,
                    line.Name,
                    line.Currency.ToString(),
                    ReportCell.Money(sign * line.Original, line.Currency),
                    line.Converted == null ? "no rate" : ReportCell.Money(sign * line.Converted.Value, report.Currency));
            }

            report.Totals = ["Net worth", "", "", "", ReportCell.Money(statement.NetWorth, report.Currency)];

            var trend = await _netWorth.TrendAsync(12);

            report.Chart = new ReportChart("line", new
            {
                label = "Net worth",
                labels = trend.Select(t => t.Month.ToString("MMM yyyy")),
                values = trend.Select(t => t.NetWorth),
                currency = report.Currency.ToString()
            });

            foreach (var line in statement.Unconverted)
                report.Notes.Add($"{line.Name} ({Money.Format(line.Original, line.Currency)}) is left out: no rate to {report.Currency}.");

            report.Notes.Add("Accounts and debts are counted from their own pages; other assets and liabilities at their latest valuation on or before the day.");
        }
    }
}
