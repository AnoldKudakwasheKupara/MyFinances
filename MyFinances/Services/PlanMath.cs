using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>An income or expense as the plan reads it, before it is converted to the plan currency.</summary>
    public sealed record PlanEntry(
        int Id,
        DateOnly Date,
        TransactionType Type,
        decimal Amount,
        Currency Currency,
        Currency? ReportingCurrency,
        decimal? ReportingAmount,
        string Description,
        int? CategoryId,
        CategoryGroup? Group,
        int? SpenderId,
        int? CounterpartyId);

    /// <summary>One cycle and the plan version that runs it (none before the first plan).</summary>
    public sealed record PlanCycle(DateOnly Start, DateOnly End, Plan? Plan)
    {
        public bool Contains(DateOnly date) => date >= Start && date <= End;

        public int Days => End.DayNumber - Start.DayNumber + 1;
    }

    /// <summary>A cycle worked out: the month view, and each line's amount and spending for the next cycle's rollover.</summary>
    public sealed record PlanEvaluation(PlanMonthResponse Month, IReadOnlyDictionary<string, (decimal Amount, decimal Spent)> Lines);

    /// <summary>
    /// The plan's rules (section 7 of the improvement plan), worked out
    /// from plain inputs with no database, so web, app and reports share
    /// them and the tests can feed them fixed figures.
    ///
    /// - Cycle: payday to the day before the next payday. A cycle uses the
    ///   latest version that started on or before it; when a version
    ///   starts, the cycle before it stops the day before.
    /// - Planned saving = income counted on − the lines. Percent lines are
    ///   that share of their income (or of all income counted on).
    /// - Each expense counts on the most specific line that takes it: a
    ///   member's line narrowed to a category, then to a group, then the
    ///   member's line, then a category line, then a group line.
    ///   Expenses no line takes are "Not in the plan".
    /// - Projection: fixed lines are their amount once due or paid;
    ///   variable lines follow the pace, but only after a quarter of the
    ///   cycle (before that, the plan); lumpy lines are not projected.
    /// - Status: on track up to the amount, stretch above it up to the
    ///   ceiling, over above the ceiling (or the amount with none).
    /// - Left to spend: what each line has left, never below zero, plus
    ///   extra income not already taken by spending outside the plan.
    /// - Rollover: what a line left unspent last cycle is added to it.
    /// - Money in another currency is converted at the rate of its own
    ///   date; anything with no rate is listed, never guessed.
    /// </summary>
    public static class PlanMath
    {
        /// <summary>Before this share of the cycle has passed, variable lines are not extrapolated.</summary>
        public const decimal ProjectAfter = 0.25m;

        /// <summary>The cycle holding a date, given every version, oldest first.</summary>
        public static PlanCycle CycleOf(IReadOnlyList<Plan> versions, DateOnly date)
        {
            if (versions.Count == 0)
            {
                var (s, e) = Plans.Cycle(date, 1);
                return new PlanCycle(s, e, null);
            }

            var plan = versions.LastOrDefault(v => v.EffectiveFrom <= date);

            if (plan == null)
            {
                var first = versions[0];
                var (s, e) = Plans.Cycle(date, first.PayDay);
                var end = e < first.EffectiveFrom ? e : first.EffectiveFrom.AddDays(-1);

                return new PlanCycle(s, end, null);
            }

            var (start, normalEnd) = Plans.Cycle(date, plan.PayDay);

            if (start < plan.EffectiveFrom)
                start = plan.EffectiveFrom;

            var next = versions.FirstOrDefault(v => v.EffectiveFrom > plan.EffectiveFrom);
            var stop = next != null && next.EffectiveFrom.AddDays(-1) < normalEnd ? next.EffectiveFrom.AddDays(-1) : normalEnd;

            return new PlanCycle(start, stop, plan);
        }

        /// <summary>The plan currency figure for an entry: as it is, its own stored conversion, or the rate of its date.</summary>
        public static decimal? Convert(PlanEntry e, Currency to, RateBook rates) =>
            e.Currency == to ? e.Amount
            : e.ReportingCurrency == to && e.ReportingAmount != null ? e.ReportingAmount
            : rates.Convert(e.Amount, e.Currency, to, e.Date);

        /// <summary>Expected income as a monthly figure in the plan currency, at the rate of the given day; null with no rate.</summary>
        public static decimal? IncomeMonthly(PlanIncome income, Currency to, RateBook rates, DateOnly on)
        {
            var monthly = Plans.Monthly(income.ExpectedAmount, income.Frequency);
            return income.Currency == to ? monthly : rates.Convert(monthly, income.Currency, to, on);
        }

        /// <summary>Income counted on, per income (null where there is no rate), and in total.</summary>
        public static (Dictionary<PlanIncome, decimal?> PerIncome, decimal Guaranteed) Incomes(Plan plan, RateBook rates, DateOnly on)
        {
            var per = plan.Incomes.ToDictionary(i => i, i => IncomeMonthly(i, plan.Currency, rates, on));
            var guaranteed = per.Where(p => p.Key.IsGuaranteed).Sum(p => p.Value ?? 0);

            return (per, guaranteed);
        }

        /// <summary>What a line plans for one cycle in the plan currency: its value, or its percent of its income.</summary>
        public static decimal Amount(PlanLine line, Plan plan, IReadOnlyDictionary<PlanIncome, decimal?> perIncome, decimal guaranteed)
        {
            if (line.Mode == PlanLineMode.Fixed)
                return Money.Round(line.Value);

            var basis = guaranteed;

            if (line.PlanIncomeId != null || line.PlanIncome != null)
            {
                // The plan's own copy of the income, found by reference before it is saved and by id after.
                var source = line.PlanIncome != null && perIncome.ContainsKey(line.PlanIncome)
                    ? line.PlanIncome
                    : plan.Incomes.FirstOrDefault(i => i.Id == line.PlanIncomeId);
                basis = source != null && perIncome.TryGetValue(source, out var monthly) ? monthly ?? 0 : 0;
            }

            return Money.Round(line.Value / 100m * basis);
        }

        /// <summary>Lines with no category, group or member take nothing.</summary>
        public static int Specificity(PlanLine line) =>
            (line.MemberId != null ? 4 : 0) + (line.CategoryId != null ? 2 : line.Group != null ? 1 : 0);

        /// <summary>The line an expense counts on, or null for "Not in the plan".</summary>
        public static PlanLine? Match(IEnumerable<PlanLine> lines, int? categoryId, CategoryGroup? group, int? spenderId) =>
            lines
                .Where(l => Specificity(l) > 0)
                .Where(l => l.MemberId == null || l.MemberId == spenderId)
                .Where(l => l.CategoryId == null || l.CategoryId == categoryId)
                .Where(l => l.Group == null || (group != null && l.Group == group))
                .OrderByDescending(Specificity)
                .ThenBy(l => l.SortOrder)
                .FirstOrDefault();

        /// <summary>The same line from one version to the next, for rollover: what it plans for.</summary>
        public static string Key(PlanLine line) => $"{line.MemberId}|{line.CategoryId}|{line.Group}";

        public static PlanLineStatus Status(decimal value, decimal amount, decimal? ceiling) =>
            value <= amount ? PlanLineStatus.OnTrack
            : ceiling is { } c && c > amount && value <= c ? PlanLineStatus.Stretch
            : PlanLineStatus.Over;

        /// <summary>
        /// Where a line is heading by the cycle's end. Past cycles are what
        /// was spent; lumpy lines are not projected.
        /// </summary>
        public static decimal? Project(PlanLineBehaviour behaviour, decimal amount, decimal spent, decimal elapsedFraction)
        {
            if (behaviour == PlanLineBehaviour.Lumpy)
                return null;

            if (elapsedFraction >= 1)
                return spent;

            if (behaviour == PlanLineBehaviour.Fixed || elapsedFraction < ProjectAfter)
                return Math.Max(spent, amount);

            return Math.Max(spent, Money.Round(spent / elapsedFraction));
        }

        /// <summary>The share of the cycle gone by today: 0 before it starts, 1 once it is over.</summary>
        public static decimal Elapsed(DateOnly start, DateOnly end, DateOnly today)
        {
            if (today < start)
                return 0;

            if (today >= end)
                return 1;

            var days = end.DayNumber - start.DayNumber + 1;
            return (decimal)(today.DayNumber - start.DayNumber + 1) / days;
        }

        public static string Name(PlanLine line)
        {
            if (!string.IsNullOrWhiteSpace(line.Name))
                return line.Name;

            var what = line.Category?.Name ?? (line.Group is { } g ? CategoryGroups.Text(g) : null);

            if (line.MemberId != null)
            {
                var who = line.Member?.Name ?? "Someone";
                return what == null ? $"{who}: own spending" : $"{who}: {what}";
            }

            return what ?? "A line";
        }

        public static string Icon(PlanLine line) =>
            line.Category?.Icon
            ?? (line.Group is { } g ? GroupIcon(g) : line.MemberId != null ? "person" : "tag");

        public static string GroupIcon(CategoryGroup group) => group switch
        {
            CategoryGroup.Needs => "house",
            CategoryGroup.Household => "house-heart",
            CategoryGroup.Giving => "gift",
            CategoryGroup.FamilySupport => "people",
            CategoryGroup.Wants => "bag",
            CategoryGroup.SavingsInvesting => "piggy-bank",
            CategoryGroup.DebtRepayment => "cash-coin",
            _ => "tag"
        };

        /// <summary>
        /// One cycle worked out. <paramref name="carried"/> is what each
        /// rollover line left last cycle, by <see cref="Key"/>.
        /// </summary>
        public static PlanEvaluation Evaluate(
            PlanCycle cycle,
            bool anyPlan,
            DateOnly today,
            IEnumerable<PlanEntry> entries,
            RateBook rates,
            IReadOnlyDictionary<string, decimal> carried,
            Currency fallbackCurrency,
            DateOnly? next)
        {
            var plan = cycle.Plan;
            var currency = plan?.Currency ?? fallbackCurrency;
            var inCycle = entries.Where(e => cycle.Contains(e.Date) && e.Type is TransactionType.Income or TransactionType.Expense).ToList();
            var elapsed = Elapsed(cycle.Start, cycle.End, today);
            var isCurrent = cycle.Contains(today);
            var isPast = today > cycle.End;
            var daysLeft = isCurrent ? cycle.End.DayNumber - today.DayNumber + 1 : isPast ? 0 : cycle.Days;

            // Convert once; anything with no rate is listed and left out.
            var missing = new List<PlanMissingRate>();
            var converted = new List<(PlanEntry Entry, decimal Amount)>();

            foreach (var e in inCycle.OrderBy(e => e.Date).ThenBy(e => e.Id))
            {
                var amount = Convert(e, currency, rates);

                if (amount == null)
                    missing.Add(new PlanMissingRate(e.Id, e.Date, e.Type, e.Description, e.Amount, e.Currency));
                else
                    converted.Add((e, amount.Value));
            }

            var expenses = converted.Where(c => c.Entry.Type == TransactionType.Expense).ToList();
            var received = converted.Where(c => c.Entry.Type == TransactionType.Income).ToList();
            var spentTotal = expenses.Sum(c => c.Amount);
            var receivedTotal = received.Sum(c => c.Amount);

            if (plan == null)
            {
                var none = new PlanMonthResponse(
                    anyPlan, false, null, null, currency, cycle.Start, cycle.End, isCurrent, cycle.Days, daysLeft,
                    cycle.Start.AddDays(-1), next, PlanVerdict.OnTrack,
                    [anyPlan ? "Your plan starts after this cycle." : "You have no plan yet."],
                    0, null,
                    new PlanMonthIncomeBlock(0, receivedTotal, 0, receivedTotal, receivedTotal, []),
                    new PlanMonthSaving(null, null, receivedTotal - spentTotal),
                    [],
                    spentTotal > 0 ? Unplanned(spentTotal) : null,
                    spentTotal,
                    missing);

                return new PlanEvaluation(none, new Dictionary<string, (decimal, decimal)>());
            }

            // Income: expected at the rate of the cycle's first day.
            var (perIncome, guaranteed) = Incomes(plan, rates, cycle.Start);
            var hasGuaranteed = plan.Incomes.Any(i => i.IsGuaranteed);

            foreach (var gap in perIncome.Where(p => p.Value == null))
                missing.Insert(0, new PlanMissingRate(0, cycle.Start, TransactionType.Income, $"Expected from {gap.Key.Source?.Name ?? "a source"}", gap.Key.ExpectedAmount, gap.Key.Currency));

            var sources = new List<PlanMonthIncome>();
            var claimed = new HashSet<int>();

            foreach (var income in plan.Incomes.OrderBy(i => i.SortOrder))
            {
                var mine = claimed.Add(income.CounterpartyId)
                    ? received.Where(r => r.Entry.CounterpartyId == income.CounterpartyId).Sum(r => r.Amount)
                    : 0;
                var expected = perIncome[income] ?? 0;

                sources.Add(new PlanMonthIncome(
                    income.Id,
                    income.CounterpartyId,
                    income.Source?.Name ?? "A source",
                    income.IsGuaranteed,
                    expected,
                    mine,
                    income.IsGuaranteed ? Math.Max(0, expected - mine) : 0));
            }

            var noSource = received.Where(r => r.Entry.CounterpartyId == null || !claimed.Contains(r.Entry.CounterpartyId.Value)).Sum(r => r.Amount);
            var extra = noSource
                + sources.Where(s => !s.IsGuaranteed).Sum(s => s.Received)
                + sources.Where(s => s.IsGuaranteed).Sum(s => Math.Max(0, s.Received - s.Expected));
            var stillExpected = isPast ? 0 : sources.Sum(s => s.StillExpected);
            var incomeBlock = new PlanMonthIncomeBlock(guaranteed, receivedTotal, stillExpected, noSource, extra, sources);

            // Lines and the spending each takes.
            var lines = plan.Lines.OrderBy(l => l.SortOrder).ToList();
            var spentBy = lines.ToDictionary(l => l, _ => 0m);
            var unplanned = 0m;

            foreach (var (entry, amount) in expenses)
            {
                var line = Match(lines, entry.CategoryId, entry.Group, entry.SpenderId);

                if (line == null)
                    unplanned += amount;
                else
                    spentBy[line] += amount;
            }

            var rows = new List<PlanMonthLine>();
            var keyed = new Dictionary<string, (decimal Amount, decimal Spent)>();
            var plannedLines = 0m;

            foreach (var line in lines)
            {
                var planned = Amount(line, plan, perIncome, guaranteed);
                var carry = line.Rollover ? carried.GetValueOrDefault(Key(line)) : 0;
                var amount = planned + carry;
                var spent = spentBy[line];
                var projected = Project(line.Behaviour, amount, spent, elapsed);
                var status = Status(spent, amount, line.Ceiling);
                PlanLineStatus? projectedStatus = projected == null ? null : Status(projected.Value, amount, line.Ceiling);
                var name = Name(line);

                plannedLines += planned;
                keyed[Key(line)] = (amount, spent);

                rows.Add(new PlanMonthLine(
                    line.Id,
                    name,
                    Icon(line),
                    line.CategoryId,
                    line.Group,
                    line.MemberId,
                    line.Behaviour,
                    planned,
                    carry,
                    amount,
                    line.Ceiling,
                    spent,
                    Math.Max(0, amount - spent),
                    Math.Max(0, spent - amount),
                    projected,
                    status,
                    projectedStatus,
                    amount > 0 ? Math.Round(spent / amount * 100, 1) : spent > 0 ? 100 : 0,
                    Hint(status, projectedStatus, amount, spent, line.Ceiling, projected, currency, isCurrent ? daysLeft : null)));
            }

            var carriedTotal = rows.Sum(r => r.Carried);
            decimal? plannedSaving = hasGuaranteed ? guaranteed - plannedLines : null;

            // Where saving is heading: income received and still expected,
            // plus what last cycle carried over (it was set aside then),
            // less every line's projection (or what it plans, if more, for
            // lines that are not projected) and spending outside the plan.
            var projectedSpending = rows.Sum(r => r.Projected ?? Math.Max(r.Spent, r.Amount)) + unplanned;
            var projectedSaving = receivedTotal + stillExpected + carriedTotal - projectedSpending;
            var saving = new PlanMonthSaving(plannedSaving, projectedSaving, receivedTotal - spentTotal);

            var unallocated = Math.Max(0, extra - unplanned);
            var leftToSpend = rows.Sum(r => r.Left) + unallocated;
            decimal? perDay = isCurrent && daysLeft > 0 ? Money.Round(leftToSpend / daysLeft) : null;

            var (verdict, reasons) = Verdict(rows, plannedSaving, saving.Projected!.Value, unplanned, missing.Count, currency, isPast, receivedTotal + stillExpected > 0);

            var month = new PlanMonthResponse(
                anyPlan,
                true,
                plan.Id,
                plan.Name,
                currency,
                cycle.Start,
                cycle.End,
                isCurrent,
                cycle.Days,
                daysLeft,
                cycle.Start.AddDays(-1),
                next,
                verdict,
                reasons,
                leftToSpend,
                perDay,
                incomeBlock,
                saving,
                rows,
                unplanned > 0 ? Unplanned(unplanned) : null,
                spentTotal,
                missing);

            return new PlanEvaluation(month, keyed);
        }

        private static PlanMonthLine Unplanned(decimal spent) => new(
            null, Plans.NotInPlan, "dash-circle", null, null, null, PlanLineBehaviour.Lumpy,
            0, 0, 0, null, spent, 0, spent, null, PlanLineStatus.OnTrack, null, 0,
            "Spending no line of the plan takes.");

        /// <summary>The words under a line, in the wording guide's way: the number, and what it means.</summary>
        public static string Hint(PlanLineStatus status, PlanLineStatus? projected, decimal amount, decimal spent, decimal? ceiling, decimal? projection, Currency currency, int? daysLeft)
        {
            string M(decimal v) => Money.Format(v, currency);

            return status switch
            {
                PlanLineStatus.Over when ceiling is { } c && c > amount => $"{M(spent - c)} above its ceiling of {M(c)}",
                PlanLineStatus.Over => $"{M(spent - amount)} above plan",
                PlanLineStatus.Stretch => $"{M(spent - amount)} above plan, within its ceiling of {M(ceiling!.Value)}",
                _ when projected is PlanLineStatus.Over or PlanLineStatus.Stretch && projection != null =>
                    $"{M(amount - spent)} left · heading for {M(projection.Value)} at this pace (an estimate)",
                _ => daysLeft is { } d && d > 0
                    ? $"{M(amount - spent)} left · {d} {(d == 1 ? "day" : "days")} to go"
                    : $"{M(amount - spent)} left"
            };
        }

        /// <summary>
        /// On track, at risk or off plan, with the one or two reasons that
        /// matter most. Off plan: the plan spends more than its income, or
        /// spending is heading above income, or a line is over and saving
        /// is heading below plan. At risk: a line is over, stretching or
        /// heading over, or saving is heading below plan.
        /// </summary>
        public static (PlanVerdict Verdict, List<string> Reasons) Verdict(
            IReadOnlyList<PlanMonthLine> lines,
            decimal? plannedSaving,
            decimal projectedSaving,
            decimal unplanned,
            int missingRates,
            Currency currency,
            bool isPast,
            bool hasIncome)
        {
            string M(decimal v) => Money.Format(v, currency);

            var reasons = new List<string>();
            var over = lines.Where(l => l.Status == PlanLineStatus.Over).OrderByDescending(l => l.Over).ToList();
            var stretch = lines.Where(l => l.Status == PlanLineStatus.Stretch).OrderByDescending(l => l.Over).ToList();
            var heading = lines
                .Where(l => l.Status == PlanLineStatus.OnTrack && l.ProjectedStatus is PlanLineStatus.Over or PlanLineStatus.Stretch)
                .OrderByDescending(l => l.Projected!.Value - l.Amount)
                .ToList();
            var shortfall = plannedSaving is { } p && projectedSaving < p - 0.005m;

            if (plannedSaving < 0)
                reasons.Add($"The plan is {M(-plannedSaving.Value)} short each month: its lines come to more than the income it counts on. Remove something or lower an amount.");

            foreach (var l in over.Take(2))
            {
                reasons.Add(l.Amount > 0
                    ? $"{l.Name} is {Percent(l.Over, l.Amount)} above plan this cycle ({M(l.Over)})."
                    : $"{l.Name} has {M(l.Spent)} spent with nothing planned.");
            }

            foreach (var l in stretch.Take(1))
                reasons.Add($"{l.Name} is {M(l.Over)} above plan, within its ceiling.");

            if (!isPast)
            {
                foreach (var l in heading.Take(1))
                {
                    reasons.Add(l.Amount > 0
                        ? $"{l.Name} is heading {Percent(l.Projected!.Value - l.Amount, l.Amount)} above plan at this pace."
                        : $"{l.Name} is heading above plan at this pace.");
                }
            }

            if (unplanned > 0)
                reasons.Add($"{M(unplanned)} was spent outside the plan's lines.");

            if (shortfall)
            {
                reasons.Add(projectedSaving < 0
                    ? $"Spending is heading {M(-projectedSaving)} above income this cycle."
                    : isPast
                        ? $"Saving came to {M(projectedSaving)}, not the planned {M(plannedSaving!.Value)}."
                        : $"Saving is heading for {M(projectedSaving)}, not the planned {M(plannedSaving!.Value)}.");
            }

            if (plannedSaving == null)
                reasons.Add("Add the income you can count on to see what you can save.");

            if (missingRates > 0)
                reasons.Add($"{missingRates} {(missingRates == 1 ? "amount has" : "amounts have")} no exchange rate to {currency} and {(missingRates == 1 ? "is" : "are")} left out.");

            var verdict =
                plannedSaving < 0 || (hasIncome && projectedSaving < 0) || (over.Count > 0 && shortfall) ? PlanVerdict.OffPlan
                : over.Count > 0 || stretch.Count > 0 || (!isPast && heading.Count > 0) || shortfall ? PlanVerdict.AtRisk
                : PlanVerdict.OnTrack;

            if (verdict == PlanVerdict.OnTrack)
            {
                reasons.Insert(0, lines.Count == 0
                    ? "The plan has no lines yet."
                    : isPast ? "Spending stayed within the plan." : "Spending is within the plan so far.");

                // Saving comes second only when nothing else needs saying.
                if (plannedSaving != null && lines.Count > 0 && reasons.Count == 1)
                {
                    reasons.Add(isPast
                        ? $"Saving came to {M(projectedSaving)}."
                        : $"Saving is on course for {M(projectedSaving)} (an estimate).");
                }
            }

            return (verdict, reasons.Take(2).ToList());
        }

        private static string Percent(decimal part, decimal whole) =>
            $"{Math.Round(part / whole * 100, 0, MidpointRounding.AwayFromZero):0}%";
    }
}
