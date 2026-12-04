using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services.Reporting;

namespace MyFinances.Services
{
    /// <summary>
    /// The monthly review (plan against actual for one cycle, the biggest
    /// overruns and a decision for each) and the year-end review. Every
    /// figure comes from the services that already work it out: the
    /// month view, the flows at each entry's own rate, the giving rows
    /// and the goal timelines.
    /// </summary>
    public class ReviewService
    {
        private readonly ApplicationDbContext _context;
        private readonly PlanService _plans;
        private readonly Analytics _analytics;
        private readonly ArrangementService _arrangements;
        private readonly SavingsService _savings;
        private readonly CurrencyService _currency;
        private readonly UserPreferences _preferences;

        public ReviewService(
            ApplicationDbContext context,
            PlanService plans,
            Analytics analytics,
            ArrangementService arrangements,
            SavingsService savings,
            CurrencyService currency,
            UserPreferences preferences)
        {
            _context = context;
            _plans = plans;
            _analytics = analytics;
            _arrangements = arrangements;
            _savings = savings;
            _currency = currency;
            _preferences = preferences;
        }

        // ---------- Cycles ----------

        private async Task<List<Plan>> VersionsAsync() =>
            await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();

        /// <summary>
        /// The ended cycles with a plan since the last review (or since the
        /// plan began), newest first: what the "plan not reviewed" rule
        /// counts and the review invitation offers.
        /// </summary>
        public async Task<List<PlanCycle>> UnreviewedAsync(DateOnly today, int max = 12)
        {
            var versions = await VersionsAsync();

            if (versions.Count == 0)
                return [];

            var last = await _context.Reviews.AsNoTracking().MaxAsync(r => (DateOnly?)r.CycleStart);
            var list = new List<PlanCycle>();
            var cycle = PlanMath.CycleOf(versions, PlanMath.CycleOf(versions, today).Start.AddDays(-1));

            while (list.Count < max && cycle.Plan != null && (last == null || cycle.Start > last))
            {
                list.Add(cycle);
                cycle = PlanMath.CycleOf(versions, cycle.Start.AddDays(-1));
            }

            return list;
        }

        /// <summary>
        /// The cycle that just ended, when it has a plan, is not reviewed
        /// yet and ended in the last two weeks: the invitation to review it.
        /// </summary>
        public async Task<PlanCycle?> InvitationAsync(DateOnly today)
        {
            var versions = await VersionsAsync();

            if (versions.Count == 0)
                return null;

            var ended = PlanMath.CycleOf(versions, PlanMath.CycleOf(versions, today).Start.AddDays(-1));

            if (ended.Plan == null || today.DayNumber - ended.End.DayNumber > Reviews.InviteDays)
                return null;

            return await _context.Reviews.AnyAsync(r => r.CycleStart == ended.Start) ? null : ended;
        }

        // ---------- The monthly review ----------

        /// <summary>The review of the cycle holding <paramref name="date"/>.</summary>
        public async Task<ReviewResponse> MonthAsync(DateOnly date, DateOnly today)
        {
            var month = await _plans.MonthAsync(date, today);
            var versions = await VersionsAsync();
            var appliesFrom = PlanMath.CycleOf(versions, today).End.AddDays(1);
            var stored = await _context.Reviews.AsNoTracking().FirstOrDefaultAsync(r => r.CycleStart == month.CycleStart);
            var decided = Decisions(stored?.Decisions);
            var c = month.Currency;
            string M(decimal v) => Money.Format(v, c);

            var flows = await _analytics.FlowsAsync(new DateRange(month.CycleStart, month.CycleEnd));
            var intent = Analytics.ByIntent(flows.Rows, c, month.IsCurrent ? "this cycle" : "the cycle");

            if (!month.HasPlan)
            {
                return new ReviewResponse(c, month.CycleStart, month.CycleEnd, month.IsCurrent, false, month.Previous, month.Next,
                    month.Income.Received, month.Spent, null, month.Saving.SoFar, [], [], [], intent,
                    "There was no plan for this cycle, so there is nothing to review against.", false, stored?.DoneAt, appliesFrom,
                    month.MissingRates.Select(m => $"{m.Description} on {m.Date:d MMM} has no rate to {c}, so it is left out.").ToList());
            }

            var groups = await GroupsAsync();
            var lines = month.Lines
                .Concat(month.NotInPlan is { Spent: > 0 } extra ? [extra] : [])
                .Select(l => new ReviewLine(l.LineId, l.Name, l.Icon, GroupOf(l, groups), l.Amount, l.Spent, l.Spent - l.Amount, l.Status))
                .OrderByDescending(l => Math.Abs(l.Difference))
                .ThenBy(l => l.Name)
                .ToList();

            var byGroup = lines
                .GroupBy(l => l.Group)
                .Select(g => new ReviewGroup(g.Key is { } k ? CategoryGroups.Text(k) : "Not in a group", g.Key,
                    g.Sum(l => l.Planned), g.Sum(l => l.Spent), g.Sum(l => l.Difference)))
                .OrderByDescending(g => Math.Abs(g.Difference))
                .ToList();

            // The biggest overruns, with what they cost the saving in money and days.
            var states = await GoalService.StatesAsync(_context, c, await _currency.LoadAsync(), today);
            var firstGoal = GoalMath.First(states)?.Name;

            var overruns = month.Lines
                .Where(l => l.LineId != null && l.Spent > l.Amount)
                .OrderByDescending(l => l.Spent - l.Amount)
                .Take(Reviews.Overruns)
                .Select(l =>
                {
                    var over = l.Spent - l.Amount;
                    var cost = l.Cost ?? PlanMath.Cost(l.Amount, l.Spent, null, !month.IsCurrent, c)!;
                    cost = cost.Days == null ? PlanMath.WithDays(cost, month.Saving.Planned, firstGoal) : cost;

                    return new ReviewOverrun(
                        l.LineId!.Value, l.Name, l.Amount, l.Spent, over, cost.Amount, cost.Days, cost.Goal,
                        $"{l.Name} was {M(over)} above plan. {cost.Text}",
                        Money.Round(l.Spent),
                        Math.Max(0, Money.Round(l.Planned - over)),
                        decided.TryGetValue(l.LineId.Value, out var d) ? d : null);
                })
                .ToList();

            var summary = month.Saving.Planned is not { } planned
                ? "The plan had no saving set for this cycle."
                : month.Saving.SoFar >= planned
                    ? $"Saving was {M(month.Saving.SoFar)} against {M(planned)} planned."
                    : overruns.Count > 0
                        ? $"Saving was below plan: {M(month.Saving.SoFar)} against {M(planned)}. The main cause was {overruns[0].Name}."
                        : $"Saving was below plan: {M(month.Saving.SoFar)} against {M(planned)}.";

            return new ReviewResponse(
                c, month.CycleStart, month.CycleEnd, month.IsCurrent, true, month.Previous, month.Next,
                month.Income.Received, month.Spent, month.Saving.Planned, month.Saving.SoFar,
                byGroup, lines, overruns, intent, summary,
                CanReview(month, today), stored?.DoneAt, appliesFrom,
                month.MissingRates.Select(m => $"{m.Description} on {m.Date:d MMM} has no rate to {c}, so it is left out.").ToList());
        }

        private static bool CanReview(PlanMonthResponse month, DateOnly today) =>
            month.HasPlan && month.CycleStart <= today && (month.CycleEnd < today || month.CycleEnd.DayNumber - today.DayNumber < Reviews.ReviewDaysBeforeEnd);

        /// <summary>
        /// Marks a cycle reviewed and applies a decision for each overrun:
        /// raise sets the line to what was spent, cut lowers it by the
        /// overrun, hold leaves it. Changes go through the plan's versions
        /// from the cycle after the one running today, never earlier.
        /// </summary>
        public async Task<(ServiceResult Result, ReviewResponse? Review)> DoneAsync(ReviewDoneRequest request, DateOnly today)
        {
            var review = await MonthAsync(request.CycleStart, today);

            if (!review.HasPlan)
                return (ServiceResult.Refused("There was no plan for this cycle, so there is nothing to review."), null);

            if (!review.CanReview)
                return (ServiceResult.Refused($"A cycle can be reviewed in its last {Reviews.ReviewDaysBeforeEnd} days or once it has ended."), null);

            var choices = request.Decisions
                .Where(d => review.Overruns.Any(o => o.LineId == d.LineId))
                .GroupBy(d => d.LineId)
                .ToDictionary(g => g.Key, g => g.Last().Decision);

            if (choices.Values.Any(d => !Enum.IsDefined(d)))
                return (ServiceResult.Refused("Pick raise, hold or cut for each line."), null);

            // The lines by what they plan for, so the next cycle's version finds the same line.
            var versions = await _plans.VersionsAsync();
            var plan = PlanMath.CycleOf(versions, review.CycleStart).Plan;
            var amounts = new Dictionary<string, decimal>();
            var words = new List<string>();
            var c = review.Currency;

            foreach (var o in review.Overruns)
            {
                var decision = choices.GetValueOrDefault(o.LineId, ReviewDecision.Hold);
                var line = plan?.Lines.FirstOrDefault(l => l.Id == o.LineId);

                if (decision != ReviewDecision.Hold && line != null)
                    amounts[PlanMath.Key(line)] = decision == ReviewDecision.Raise ? o.RaiseTo : o.CutTo;

                words.Add(decision switch
                {
                    ReviewDecision.Raise => $"{o.Name} raised to {Money.Format(o.RaiseTo, c)}",
                    ReviewDecision.Cut => $"{o.Name} cut to {Money.Format(o.CutTo, c)}",
                    _ => $"{o.Name} held"
                });
            }

            DateOnly? appliedFrom = null;

            if (amounts.Count > 0)
            {
                var (result, from) = await _plans.SetFromNextCycleAsync(amounts, today);

                if (!result.Succeeded)
                    return (result, null);

                appliedFrom = from;
            }

            var stored = await _context.Reviews.FirstOrDefaultAsync(r => r.CycleStart == review.CycleStart);

            if (stored == null)
            {
                stored = new Review { CycleStart = review.CycleStart, CycleEnd = review.CycleEnd };
                _context.Reviews.Add(stored);
            }

            stored.DoneAt = DateTime.UtcNow;
            stored.Decisions = string.Join(";", review.Overruns.Select(o => $"{o.LineId}:{choices.GetValueOrDefault(o.LineId, ReviewDecision.Hold)}"));
            stored.AppliedFrom = appliedFrom ?? stored.AppliedFrom;
            await _context.SaveChangesAsync();

            var message = words.Count == 0
                ? "Review saved."
                : appliedFrom is { } f
                    ? $"Review saved. {string.Join("; ", words)}. The plan changes from {f:d MMM yyyy}; this cycle and past ones stay as they were."
                    : $"Review saved. {string.Join("; ", words)}.";

            return (ServiceResult.Ok(message), await MonthAsync(request.CycleStart, today));
        }

        private static Dictionary<int, ReviewDecision> Decisions(string? text)
        {
            var map = new Dictionary<int, ReviewDecision>();

            foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = part.Split(':');

                if (bits.Length == 2 && int.TryParse(bits[0], out var id) && Enum.TryParse<ReviewDecision>(bits[1], out var d))
                    map[id] = d;
            }

            return map;
        }

        public async Task<Dictionary<int, CategoryGroup?>> GroupsAsync() =>
            (await _context.Categories.AsNoTracking().Select(c => new { c.Id, c.Kind, c.Group, c.Name }).ToListAsync())
            .ToDictionary(c => c.Id, c => CategoryGroups.Of(c.Kind, c.Group, c.Name));

        /// <summary>A line's headline group: its own, else its category's.</summary>
        public static CategoryGroup? GroupOf(PlanMonthLine line, IReadOnlyDictionary<int, CategoryGroup?> categories) =>
            line.Group ?? (line.CategoryId is { } id && categories.TryGetValue(id, out var g) ? g : null);

        // ---------- The year-end review ----------

        /// <summary>
        /// The year starting in <paramref name="year"/> (the financial year
        /// in Settings): totals in and out by source, group, category and
        /// recipient; giving and family support per person and month; what
        /// went to debts, investments, projects and saving; the months each
        /// line was over plan; goal progress against the original dates.
        /// Every amount is in the reporting currency at its entry's own rate.
        /// </summary>
        public async Task<YearReviewResponse> YearAsync(int year, DateOnly today)
        {
            var settings = await _preferences.GetAsync();
            var c = settings.ReportingCurrency;
            var range = Periods.FinancialYear(new DateOnly(year, settings.FinancialYearStartMonth, 1), settings.FinancialYearStartMonth);
            var flows = await _analytics.FlowsAsync(range);
            var notes = new List<string>();
            var sections = new List<ReviewSection>();

            ReportCellResponse Money(decimal v) => new(Services.Money.Format(v, c), v);
            ReportCellResponse Text(string t) => new(t, null);
            ReportCellResponse Share(decimal v) => new($"{v:0.#}%", v);
            ReportColumnResponse Col(string h, bool n = false) => new(h, n);

            void Totals(string key, string title, string first, IReadOnlyList<CategoryTotal> totals, string note)
            {
                sections.Add(new ReviewSection(key, title,
                    [Col(first), Col($"Amount ({c})", true), Col("Share", true)],
                    totals.Select(t => (IReadOnlyList<ReportCellResponse>)[Text(t.Name), Money(t.Amount), Share(t.Share)]).ToList(),
                    [Text("Total"), Money(totals.Sum(t => t.Amount)), Text("")],
                    [note]));
            }

            var totalIn = flows.Income;
            var totalOut = flows.Expenses;

            // What went to debts, investments, projects and saving.
            var cycles = await _plans.CyclesAsync(range, today, 14);
            var where = await WhereAsync(range, flows, cycles);

            sections.Add(new ReviewSection("totals", "The year in total",
                [Col("What"), Col($"Amount ({c})", true)],
                [
                    [Text("Money in"), Money(totalIn)],
                    [Text("Money out (spending)"), Money(totalOut)],
                    [Text("In less out"), Money(totalIn - totalOut)],
                    [Text("Repaid on debts you owe"), Money(where.Debts)],
                    [Text("Put into investments"), Money(where.Investments)],
                    [Text("Spent on projects"), Money(where.Projects)],
                    [Text("Saved (income received less spending, per cycle)"), Money(where.Saving)]
                ],
                null,
                ["Money in and out are income and spending only; transfers between accounts and debt principal are neither.",
                 "Debts: principal repaid on what you owe. Investments: transfers into investment accounts. Projects: spending tagged to a project (part of money out). Saved: as on the Save view."]));

            Totals("sources", "Money in, by source", "Source", Analytics.ByParty(flows, TransactionType.Income), "Who the money came from.");
            Totals("groups", "Money out, by group", "Group", Analytics.ByGroup(flows), "Needs, family support, giving, wants and the rest.");
            Totals("categories-in", "Money in, by category", "Category", Analytics.ByCategory(flows, TransactionType.Income), "Income by category.");
            Totals("categories-out", "Money out, by category", "Category", Analytics.ByCategory(flows, TransactionType.Expense), "Spending by category.");
            Totals("recipients", "Money out, by recipient", "Recipient", Analytics.ByParty(flows, TransactionType.Expense), "Who the money went to.");

            // Giving and family support per person and month: the Phase 3 report's rows.
            var months = Analytics.MonthsBetween(range);
            var (giving, givingUnconverted) = await _arrangements.GivingAsync(range);
            var people = giving.GroupBy(r => r.Person).OrderByDescending(g => g.Sum(r => r.Total)).ThenBy(g => g.Key).ToList();

            sections.Add(new ReviewSection("giving", "Giving and family support, per person and month",
                [Col("Person"), .. months.Select(m => Col(m.Start.ToString("MMM"), true)), Col($"Total ({c})", true)],
                people.Select(g => (IReadOnlyList<ReportCellResponse>)
                [
                    Text(g.Key),
                    .. months.Select(m => Money(g.Where(r => r.Month >= m.Start && r.Month <= m.End).Sum(r => r.Total))),
                    Money(g.Sum(r => r.Total))
                ]).ToList(),
                [Text("Total"), .. months.Select(m => Money(giving.Where(r => r.Month >= m.Start && r.Month <= m.End).Sum(r => r.Total))), Money(giving.Sum(r => r.Total))],
                ["Everyone with a standing arrangement, and anyone paid from the Giving or Family support groups, as in the Family support and giving report."]));

            if (givingUnconverted > 0)
                notes.Add($"{givingUnconverted} giving payment(s) have no rate to {c} and are left out of that table.");

            // The months each line was over plan.
            var over = cycles
                .Where(m => m.HasPlan)
                .SelectMany(m => m.Lines.Where(l => l.Spent > l.Amount).Select(l => (l.Name, Month: m.CycleStart, Over: l.Spent - l.Amount)))
                .GroupBy(x => x.Name)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Sum(x => x.Over))
                .ToList();

            sections.Add(new ReviewSection("lines-over", "Months each line was over plan",
                [Col("Line"), Col("Cycles over plan"), Col("Times", true), Col($"Over in all ({c})", true)],
                over.Select(g => (IReadOnlyList<ReportCellResponse>)
                [
                    Text(g.Key),
                    Text(string.Join(", ", g.OrderBy(x => x.Month).Select(x => x.Month.ToString("MMM")))),
                    new ReportCellResponse(g.Count().ToString(), g.Count()),
                    Money(g.Sum(x => x.Over))
                ]).ToList(),
                null,
                [cycles.Any(m => m.HasPlan) ? "Each pay cycle is named by the month it starts in." : "There was no plan in this year, so no line was over one."]));

            // Goal progress against the original dates (re-target history keeps the first one).
            var goals = await _savings.GoalsAsync(today);
            var firstDates = await _context.GoalTargetChanges.AsNoTracking()
                .OrderBy(t => t.ChangedOn).ThenBy(t => t.Id)
                .Select(t => new { t.GoalId, t.OldDate })
                .ToListAsync();

            DateOnly? Original(GoalResponse g) =>
                firstDates.FirstOrDefault(t => t.GoalId == g.Id) is { } first ? first.OldDate : g.TargetDate;

            string D(DateOnly? d) => d is { } v ? v.ToString("MMM yyyy") : "None";

            var shown = goals.Where(g => g.Status != GoalStatus.Cancelled && g.Kind != GoalKind.SinkingFund).ToList();

            sections.Add(new ReviewSection("goals", "Goals against their original dates",
                [Col("Goal"), Col("Target", true), Col("Saved", true), Col("Done", true), Col("Original date"), Col("Date now"), Col("Plan date (estimate)")],
                shown.Select(g => (IReadOnlyList<ReportCellResponse>)
                [
                    Text(g.Name),
                    new ReportCellResponse(Services.Money.Format(g.TargetAmount, g.Currency), g.TargetAmount),
                    new ReportCellResponse(Services.Money.Format(g.Saved, g.Currency), g.Saved),
                    Share(g.Percent),
                    Text(D(Original(g))),
                    Text(D(g.TargetDate)),
                    Text(g.Status == GoalStatus.Achieved ? "Reached" : g.Timeline?.PlanText ?? "No date")
                ]).ToList(),
                null,
                ["Goals keep their own currency. The original date is the one set first; changes are kept on the goal's page."]));

            if (flows.Unconverted > 0)
                notes.Add($"{flows.Unconverted} transaction(s) in the year have no exchange rate to {c} and are left out of these figures.");

            notes.Add($"Amounts are in {c}, each at the rate recorded for its own date.");

            return new YearReviewResponse(year, range.Start, range.End, c, totalIn, totalOut, where, sections, notes, Reviews.PersonalDataWarning);
        }

        /// <summary>Debt principal repaid on what is owed, transfers into investment accounts, project spending and the year's saving.</summary>
        private async Task<YearWhereItWent> WhereAsync(DateRange range, FlowSet flows, IReadOnlyList<PlanMonthResponse> cycles)
        {
            var reporting = (await _preferences.GetAsync()).ReportingCurrency;

            var debts = await _context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.DebtOut && t.Date >= range.Start && t.Date <= range.End)
                .Where(t => t.ReportingCurrency == reporting && t.ReportingAmount != null)
                .Where(t => (t.DebtPayment != null && t.DebtPayment.Debt!.Direction == DebtDirection.IOwe)
                            || (t.Debt != null && t.Debt.Direction == DebtDirection.IOwe))
                .SumAsync(t => (decimal?)t.ReportingAmount) ?? 0;

            var invested = await _context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Transfer && t.Date >= range.Start && t.Date <= range.End)
                .Where(t => t.ToAccount != null && t.ToAccount.Type == AccountType.Investment && t.Account!.Type != AccountType.Investment)
                .Where(t => t.ReportingCurrency == reporting && t.ReportingAmount != null)
                .SumAsync(t => (decimal?)t.ReportingAmount) ?? 0;

            var projects = flows.Of(TransactionType.Expense).Where(f => f.ProjectId != null).Sum(f => f.Amount);

            var saved = cycles.Where(m => m.CycleStart >= range.Start && m.CycleStart <= range.End && m.Currency == reporting).Sum(m => m.Saving.SoFar);

            return new YearWhereItWent(Money.Round(debts), Money.Round(invested), Money.Round(projects), Money.Round(saved));
        }
    }
}
