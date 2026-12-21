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
        int? CounterpartyId,
        bool IntoSavings = false,
        string? CategoryName = null);

    /// <summary>One cycle and the plan version that runs it (none before the first plan).</summary>
    public sealed record PlanCycle(DateOnly Start, DateOnly End, Plan? Plan)
    {
        public bool Contains(DateOnly date) => date >= Start && date <= End;

        public int Days => End.DayNumber - Start.DayNumber + 1;
    }

    /// <summary>Asks the month view to put each cost in days of planned saving, naming the first goal (none: days of saving).</summary>
    public sealed record PlanGoalDays(string? FirstGoal);

    /// <summary>
    /// A drawdown as the month view reads it: what covered spending beyond
    /// a line (by its key) in the cycle starting CycleStart. A borrow from
    /// the next cycle (NextCycle) adds to the line in its own cycle and
    /// takes the same from that line in NextCycleStart's cycle. A goal
    /// cover (Goal) leaves the line's amount alone and is counted as drawn
    /// from savings. A line cover (Line) is a move, already in the line's
    /// amount; it is here for the words.
    /// </summary>
    public sealed record PlanCover(
        int Id,
        DrawdownSource Source,
        string LineKey,
        DateOnly CycleStart,
        DateOnly? NextCycleStart,
        decimal Amount,
        string From,
        bool Repaid);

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

            if (plan.FirstCycleEnd is { } firstEnd && firstEnd >= plan.EffectiveFrom)
            {
                // A first cycle the person set: from the start of this version to the day they chose.
                if (date <= firstEnd)
                {
                    start = plan.EffectiveFrom;
                    normalEnd = firstEnd;
                }
                else if (start <= firstEnd)
                {
                    // The cycles after it follow the pay day, never overlapping it.
                    start = firstEnd.AddDays(1);
                }
            }
            else if (start < plan.EffectiveFrom)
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

        /// <summary>
        /// Income as the monthly figure the plan works with, in the plan
        /// currency at the rate of the given day (null with no rate): the
        /// lowest usual amount when it is set and the money is counted on,
        /// else the expected amount; nothing for money that comes whenever.
        /// </summary>
        public static decimal? IncomeMonthly(PlanIncome income, Currency to, RateBook rates, DateOnly on)
        {
            var monthly = IncomeKinds.Monthly(income.ExpectedAmount, income.Frequency, income.IsGuaranteed, income.LowestUsualAmount);
            return income.Currency == to ? monthly : rates.Convert(monthly, income.Currency, to, on);
        }

        /// <summary>Income counted on, per income (null where there is no rate), and in total.</summary>
        public static (Dictionary<PlanIncome, decimal?> PerIncome, decimal Guaranteed) Incomes(Plan plan, RateBook rates, DateOnly on)
        {
            var per = plan.Incomes.ToDictionary(i => i, i => IncomeMonthly(i, plan.Currency, rates, on));
            var guaranteed = per.Where(p => IncomeKinds.IsCounted(p.Key.IsGuaranteed, p.Key.Frequency)).Sum(p => p.Value ?? 0);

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

        /// <summary>
        /// A line with only a name (no category, group or person) counts the
        /// entries that say its name in their description: "Home groceries"
        /// goes to the line named Home Groceries. Whole words, any case.
        /// </summary>
        public static bool NamedIn(PlanLine line, string? description)
        {
            var name = Words(line.Name);

            return name.Count > 0 && ContainsWords(Words(description), name);
        }

        private static List<string> Words(string? text) =>
            string.IsNullOrWhiteSpace(text)
                ? []
                : text.ToLowerInvariant()
                    .Split(new[] { ' ', '-', '_', '.', ',', ';', ':', '/', '\\', '(', ')', '\'', '"', '&' }, StringSplitOptions.RemoveEmptyEntries)
                    .ToList();

        private static bool ContainsWords(List<string> haystack, List<string> needle)
        {
            for (var i = 0; i + needle.Count <= haystack.Count; i++)
            {
                if (haystack.Skip(i).Take(needle.Count).SequenceEqual(needle))
                    return true;
            }

            return false;
        }

        /// <summary>What a named line reads: the entry's description and its category's name.</summary>
        public static string TextOf(string? description, string? categoryName) => $"{description} {categoryName}";

        /// <summary>A line named for saving, which a move into a savings account counts on.</summary>
        public static bool IsSavingLine(PlanLine line) =>
            Specificity(line) == 0 && Words(line.Name).Any(w => w is "saving" or "savings");

        /// <summary>The line an expense counts on, or null for "Not in the plan".</summary>
        public static PlanLine? Match(IEnumerable<PlanLine> lines, int? categoryId, CategoryGroup? group, int? spenderId, string? description = null) =>
            lines
                .Where(l => Specificity(l) == 0 && NamedIn(l, description))
                .OrderBy(l => l.SortOrder)
                .FirstOrDefault()
            ?? lines
                .Where(l => Specificity(l) > 0)
                .Where(l => l.MemberId == null || l.MemberId == spenderId)
                .Where(l => l.CategoryId == null || l.CategoryId == categoryId)
                .Where(l => l.Group == null || (group != null && l.Group == group))
                .OrderByDescending(Specificity)
                .ThenBy(l => l.SortOrder)
                .FirstOrDefault();

        /// <summary>
        /// The same line from one version to the next, for rollover and for
        /// moves: what it plans for. A sub-line for a payee is that payee; a
        /// line with only a name (a parent of sub-lines) is that name.
        /// </summary>
        public static string Key(PlanLine line) =>
            line.CounterpartyId != null ? $"p:{line.CounterpartyId}"
            : line.Counterparty != null ? $"p:{Counterparties.Normalize(line.Counterparty.Name)}"
            : Specificity(line) == 0 ? $"n:{Counterparties.Normalize(line.Name)}"
            : $"{line.MemberId}|{line.CategoryId}|{line.Group}";

        /// <summary>The main line of a plan an expense counts on (a sub-line's parent), or null for none.</summary>
        public static int? LineFor(Plan plan, int? categoryId, CategoryGroup? group, int? spenderId, int? counterpartyId, string? description = null)
        {
            var lines = plan.Lines.Where(l => !IsSubLine(l)).ToList();
            var subs = plan.Lines.Where(IsSubLine).ToList();

            if (MatchSub(subs, categoryId, counterpartyId) is { } sub)
                return ParentOf(sub, lines)?.Id;

            return Match(lines, categoryId, group, spenderId, description)?.Id;
        }

        public static bool IsSubLine(PlanLine line) => line.ParentId != null || line.Parent != null;

        /// <summary>The line a sub-line sits under, by reference before it is saved and by id after.</summary>
        public static PlanLine? ParentOf(PlanLine child, IEnumerable<PlanLine> lines) =>
            child.Parent ?? lines.FirstOrDefault(l => l.Id != 0 && l.Id == child.ParentId);

        /// <summary>
        /// The sub-line an expense counts on: one for its payee first, then
        /// one for its category. Sub-lines come before every other line,
        /// because they name a person or a category exactly.
        /// </summary>
        public static PlanLine? MatchSub(IEnumerable<PlanLine> subLines, int? categoryId, int? counterpartyId)
        {
            var list = subLines.OrderBy(l => l.SortOrder).ToList();

            return (counterpartyId == null ? null : list.FirstOrDefault(l => l.CounterpartyId == counterpartyId))
                ?? (categoryId == null ? null : list.FirstOrDefault(l => l.CounterpartyId == null && l.CategoryId == categoryId));
        }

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

            if (line.Counterparty != null)
                return line.Counterparty.Name;

            var what = line.Category?.Name ?? (line.Group is { } g ? CategoryGroups.Text(g) : null);

            if (line.MemberId != null)
            {
                var who = line.Member?.Name ?? "Someone";
                return what == null ? $"{who}: own spending" : $"{who}: {what}";
            }

            return what ?? "A line";
        }

        public static string Icon(PlanLine line) =>
            line.CounterpartyId != null || line.Counterparty != null ? "person"
            : Specificity(line) == 0 && line.Category == null ? "diagram-3"
            : line.Category?.Icon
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
            DateOnly? next,
            IReadOnlyList<PlanAdjustment>? adjustments = null,
            PlanGoalDays? goalDays = null,
            IReadOnlyList<PlanCover>? covers = null)
        {
            var plan = cycle.Plan;
            var currency = plan?.Currency ?? fallbackCurrency;
            var inCycle = entries.Where(e => cycle.Contains(e.Date) && e.Type is TransactionType.Income or TransactionType.Expense).ToList();
            var savingMoves = entries.Where(e => cycle.Contains(e.Date) && e.Type == TransactionType.Transfer && e.IntoSavings).ToList();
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
            var hasGuaranteed = plan.Incomes.Any(i => IncomeKinds.IsCounted(i.IsGuaranteed, i.Frequency));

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
                    IncomeKinds.IsCounted(income.IsGuaranteed, income.Frequency),
                    expected,
                    mine,
                    IncomeKinds.IsCounted(income.IsGuaranteed, income.Frequency) ? Math.Max(0, expected - mine) : 0));
            }

            var noSource = received.Where(r => r.Entry.CounterpartyId == null || !claimed.Contains(r.Entry.CounterpartyId.Value)).Sum(r => r.Amount);
            var extra = noSource
                + sources.Where(s => !s.IsGuaranteed).Sum(s => s.Received)
                + sources.Where(s => s.IsGuaranteed).Sum(s => Math.Max(0, s.Received - s.Expected));
            var stillExpected = isPast ? 0 : sources.Sum(s => s.StillExpected);
            var incomeBlock = new PlanMonthIncomeBlock(guaranteed, receivedTotal, stillExpected, noSource, extra, sources);

            // Lines and the spending each takes. Sub-lines take theirs first
            // and pass it up to their parent; only the parents are lines of
            // the plan in their own right.
            var all = plan.Lines.OrderBy(l => l.SortOrder).ToList();
            var lines = all.Where(l => !IsSubLine(l)).ToList();
            var subs = all.Where(IsSubLine).ToList();
            var parentOf = subs.ToDictionary(c => c, c => ParentOf(c, lines));
            var spentBy = lines.ToDictionary(l => l, _ => 0m);
            var subSpent = subs.ToDictionary(l => l, _ => 0m);
            var unplanned = 0m;
            var unmatched = new List<(PlanEntry Entry, decimal Amount)>();

            foreach (var (entry, amount) in expenses)
            {
                if (MatchSub(subs.Where(c => parentOf[c] != null), entry.CategoryId, entry.CounterpartyId) is { } sub)
                {
                    subSpent[sub] += amount;
                    spentBy[parentOf[sub]!] += amount;
                    continue;
                }

                var line = Match(lines, entry.CategoryId, entry.Group, entry.SpenderId, TextOf(entry.Description, entry.CategoryName));

                if (line == null)
                {
                    unplanned += amount;
                    unmatched.Add((entry, amount));
                }
                else
                    spentBy[line] += amount;
            }

            // Money moved into a savings account counts on the line named for saving, if the plan has one.
            if (lines.FirstOrDefault(IsSavingLine) is { } savingLine)
            {
                foreach (var move in savingMoves)
                {
                    if (Convert(move, currency, rates) is { } moved)
                        spentBy[savingLine] += moved;
                }
            }

            // Moves between lines for this cycle: the plan stays as it is.
            var names = lines.Where(l => l.Id != 0).ToDictionary(l => l.Id, Name);
            var moves = (adjustments ?? [])
                .Where(a => a.PlanId == plan.Id && a.CycleStart == cycle.Start)
                .Where(a => (a.FromLineId == null || names.ContainsKey(a.FromLineId.Value)) && (a.ToLineId == null || names.ContainsKey(a.ToLineId.Value)))
                .Where(a => a.FromLineId != null || a.ToLineId != null)
                .OrderBy(a => a.CreatedAt)
                .ThenBy(a => a.Id)
                .ToList();
            var savingMoved = moves.Where(a => a.ToLineId == null).Sum(a => a.Amount) - moves.Where(a => a.FromLineId == null).Sum(a => a.Amount);

            // What covered spending beyond a line: borrowed from the next
            // cycle (or lent to the one before), drawn from goals, or moved.
            var coverList = covers ?? [];
            var drawnCovers = coverList.Where(c => c.Source == DrawdownSource.Goal && c.CycleStart == cycle.Start).ToList();

            var rows = new List<PlanMonthLine>();
            var keyed = new Dictionary<string, (decimal Amount, decimal Spent)>();
            var plannedLines = 0m;

            foreach (var line in lines)
            {
                var planned = Amount(line, plan, perIncome, guaranteed);
                var carry = line.Rollover ? carried.GetValueOrDefault(Key(line)) : 0;
                var moved = line.Id == 0 ? 0
                    : moves.Where(a => a.ToLineId == line.Id).Sum(a => a.Amount) - moves.Where(a => a.FromLineId == line.Id).Sum(a => a.Amount);
                var key = Key(line);
                var borrowed =
                    coverList.Where(c => c.Source == DrawdownSource.NextCycle && c.CycleStart == cycle.Start && c.LineKey == key).Sum(c => c.Amount)
                    - coverList.Where(c => c.Source == DrawdownSource.NextCycle && c.NextCycleStart == cycle.Start && c.LineKey == key).Sum(c => c.Amount);
                var covered = drawnCovers.Where(c => c.LineKey == key).Sum(c => c.Amount);
                var amount = planned + carry + moved + borrowed;
                var spent = spentBy[line];
                // Money set aside in one go is not spent at a pace: a saving line stays what it planned (or what was moved, if more).
                var projected = Project(IsSavingLine(line) ? PlanLineBehaviour.Fixed : line.Behaviour, amount, spent, elapsed);
                var status = Status(spent, amount, line.Ceiling);
                PlanLineStatus? projectedStatus = projected == null ? null : Status(projected.Value, amount, line.Ceiling);
                var name = Name(line);

                plannedLines += planned;
                keyed[Key(line)] = (amount, spent);

                var children = subs
                    .Where(c => parentOf[c] == line)
                    .Select(c =>
                    {
                        var share = Money.Round(c.Value);
                        var cs = subSpent[c];
                        return new PlanMonthSubLine(c.Id, Name(c), Icon(c), c.CategoryId, c.CounterpartyId, share, cs, share > 0 ? Math.Max(0, cs - share) : 0);
                    })
                    .ToList();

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
                    Hint(status, projectedStatus, amount, spent, line.Ceiling, projected, currency, isCurrent ? daysLeft : null),
                    moved,
                    MovedNote(line.Id, moves, names, currency),
                    Cost(amount, spent, projected, isPast, currency),
                    children.Count == 0 ? null : children,
                    borrowed,
                    covered,
                    CoverNote(name, key, cycle.Start, coverList, currency)));
            }

            var carriedTotal = rows.Sum(r => r.Carried);
            decimal? plannedSaving = hasGuaranteed ? guaranteed - plannedLines : null;

            // What each line beyond its plan costs in days of planned saving,
            // for a cycle still running or to come: how much later the first goal is reached.
            if (goalDays != null && !isPast)
                rows = rows.Select(r => r.Cost is { } c ? r with { Cost = WithDays(c, plannedSaving, goalDays.FirstGoal) } : r).ToList();

            // Where saving is heading: income received and still expected,
            // plus what last cycle carried over (it was set aside then),
            // less every line's projection (or what it plans, if more, for
            // lines that are not projected) and spending outside the plan.
            var projectedSpending = rows.Sum(r => r.Projected ?? Math.Max(r.Spent, r.Amount)) + unplanned;
            var projectedSaving = receivedTotal + stillExpected + carriedTotal - projectedSpending;
            var saving = new PlanMonthSaving(plannedSaving, projectedSaving, receivedTotal - spentTotal, savingMoved);

            var unallocated = Math.Max(0, extra - unplanned);
            var leftToSpend = rows.Sum(r => r.Left) + unallocated;
            decimal? perDay = isCurrent && daysLeft > 0 ? Money.Round(leftToSpend / daysLeft) : null;

            var drawnTotal = drawnCovers.Sum(c => c.Amount);
            var drawnOpen = drawnCovers.Where(c => !c.Repaid).Sum(c => c.Amount);
            var (verdict, reasons) = Verdict(rows, plannedSaving, saving.Projected!.Value, unplanned, missing.Count, currency, isPast, receivedTotal + stillExpected > 0, savingMoved, drawnTotal);

            var moveRows = moves
                .Select(a => new PlanMonthMove(
                    a.Id,
                    a.FromLineId,
                    a.FromLineId is { } f ? names[f] : Plans.Saving,
                    a.ToLineId,
                    a.ToLineId is { } t ? names[t] : Plans.Saving,
                    a.Amount,
                    a.Notes,
                    a.CreatedAt,
                    isCurrent))
                .ToList();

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
                missing,
                moveRows,
                isCurrent ? Suggest(rows, plannedSaving is { } ps ? ps + savingMoved : null, currency) : [],
                null,
                null,
                drawnOpen,
                VerdictText(verdict, drawnOpen, currency));

            // Lines the plan could add: the categories of spending no line takes, biggest first.
            month = month with
            {
                LineSuggestions = unmatched
                    .Where(u => u.Entry.CategoryId != null && !string.IsNullOrWhiteSpace(u.Entry.CategoryName))
                    .GroupBy(u => (Id: u.Entry.CategoryId!.Value, Name: u.Entry.CategoryName!))
                    .Select(g => new PlanLineSuggestion(g.Key.Id, g.Key.Name, g.Count(), Money.Round(g.Sum(u => u.Amount)), Math.Ceiling(g.Sum(u => u.Amount) / 5) * 5))
                    .OrderByDescending(s => s.Spent)
                    .ToList()
            };

            return new PlanEvaluation(month, keyed);
        }

        private static PlanMonthLine Unplanned(decimal spent) => new(
            null, Plans.NotInPlan, "dash-circle", null, null, null, PlanLineBehaviour.Lumpy,
            0, 0, 0, null, spent, 0, spent, null, PlanLineStatus.OnTrack, null, 0,
            "Spending no line of the plan takes.");

        /// <summary>
        /// The verdict in words, honest about savings used: "On track, with
        /// $50.00 drawn from savings", not a quiet "On track".
        /// </summary>
        public static string VerdictText(PlanVerdict verdict, decimal drawn, Currency currency) =>
            drawn > 0 ? $"{Plans.Text(verdict)}, with {Money.Format(drawn, currency)} drawn from savings" : Plans.Text(verdict);

        /// <summary>
        /// What covered a line this cycle, in plain words: "Groceries is
        /// $50.00 over. Covered from the emergency fund." Borrowing shows on
        /// both cycles: "$50.00 borrowed from next cycle's plan" here, and
        /// "$50.00 went to last cycle's Groceries" there.
        /// </summary>
        public static string? CoverNote(string name, string key, DateOnly cycleStart, IReadOnlyList<PlanCover> covers, Currency currency)
        {
            string M(decimal v) => Money.Format(v, currency);

            var mine = covers.Where(c => c.LineKey == key && c.CycleStart == cycleStart).ToList();
            var lent = covers.Where(c => c.Source == DrawdownSource.NextCycle && c.LineKey == key && c.NextCycleStart == cycleStart).Sum(c => c.Amount);
            var notes = new List<string>();

            if (mine.Count > 0)
            {
                var total = mine.Sum(c => c.Amount);
                var from = mine
                    .GroupBy(c => c.From)
                    .Select(g => mine.Select(c => c.From).Distinct().Count() == 1 ? g.Key : $"{g.Key} ({M(g.Sum(c => c.Amount))})")
                    .ToList();
                var sources = from.Count == 1 ? from[0] : string.Join(", ", from.Take(from.Count - 1)) + " and " + from[^1];

                notes.Add($"{name} is {M(total)} over. Covered from {sources}.");

                var back = mine.Where(c => c.Source == DrawdownSource.Goal && c.Repaid).Sum(c => c.Amount);

                if (back > 0)
                    notes.Add($"{M(back)} has been put back since.");
            }

            if (lent > 0)
                notes.Add($"{M(lent)} of this went to last cycle's {name}, so it plans less.");

            return notes.Count == 0 ? null : string.Join(" ", notes);
        }

        /// <summary>"+$50.00 moved from Transport", for each move into or out of a line this cycle.</summary>
        public static string? MovedNote(int lineId, IReadOnlyList<PlanAdjustment> moves, IReadOnlyDictionary<int, string> names, Currency currency)
        {
            if (lineId == 0)
                return null;

            var notes = new List<string>();

            foreach (var a in moves)
            {
                if (a.ToLineId == lineId)
                    notes.Add($"+{Money.Format(a.Amount, currency)} moved from {(a.FromLineId is { } f ? names[f] : "saving")}");
                else if (a.FromLineId == lineId)
                    notes.Add($"−{Money.Format(a.Amount, currency)} moved to {(a.ToLineId is { } t ? names[t] : "saving")}");
            }

            return notes.Count == 0 ? null : string.Join("; ", notes);
        }

        /// <summary>
        /// What a line beyond its plan does to this cycle's saving: the
        /// amount its projection (or, unprojected, what was spent) is above
        /// its amount, which is exactly how much lower the projected saving
        /// is for it. Null when it costs nothing.
        /// </summary>
        public static PlanSavingCost? Cost(decimal amount, decimal spent, decimal? projected, bool isPast, Currency currency)
        {
            var heading = projected ?? Math.Max(spent, amount);
            var cost = Math.Max(0, heading - amount);

            if (cost <= 0)
                return null;

            var estimate = !isPast && heading > spent;
            var text = estimate
                ? $"At this pace this lowers this cycle's saving by about {Money.Format(cost, currency)} (an estimate)."
                : isPast
                    ? $"This lowered the cycle's saving by {Money.Format(cost, currency)}."
                    : $"This lowers this cycle's saving by {Money.Format(cost, currency)}.";

            return new PlanSavingCost(cost, estimate, text);
        }

        /// <summary>
        /// A cost with its days of planned saving (amount ÷ monthly planned
        /// saving × 30.4) and the goal they delay, added to its words.
        /// </summary>
        public static PlanSavingCost WithDays(PlanSavingCost cost, decimal? plannedSaving, string? firstGoal)
        {
            if (Savings.DaysOf(cost.Amount, plannedSaving) is not { } days)
                return cost;

            return cost with { Days = days, Goal = firstGoal, Text = $"{cost.Text} {Savings.Delay(days, firstGoal)}" };
        }

        /// <summary>
        /// Offers to move money while a cycle runs: for each line heading
        /// beyond its amount (most first), from the line with the most room
        /// left at its pace (a variable line heading under). When no line
        /// has room and the line is already beyond its plan, from saving,
        /// which lowers it and needs a confirmation. At most three.
        /// </summary>
        public static List<PlanMoveSuggestion> Suggest(IReadOnlyList<PlanMonthLine> rows, decimal? savingForCycle, Currency currency)
        {
            string M(decimal v) => Money.Format(v, currency);

            var room = rows
                .Where(r => r.LineId != null && r.Behaviour == PlanLineBehaviour.Variable && r.Projected != null)
                .ToDictionary(r => r, r => Math.Min(r.Left, r.Amount - Math.Max(r.Spent, r.Projected!.Value)));

            var needing = rows
                .Where(r => r.LineId != null)
                .Select(r => (Row: r, Need: (r.Projected ?? r.Spent) - r.Amount))
                .Where(x => x.Need > 0)
                .OrderByDescending(x => x.Need)
                .ToList();

            var saving = savingForCycle ?? 0;
            var list = new List<PlanMoveSuggestion>();

            foreach (var (to, need) in needing)
            {
                if (list.Count == 3)
                    break;

                var donor = room.Where(x => x.Key != to && Math.Floor(x.Value) >= 1).OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault();

                if (donor != null)
                {
                    var amount = Math.Min(Math.Ceiling(need), Math.Floor(room[donor]));
                    room[donor] -= amount;

                    list.Add(new PlanMoveSuggestion(donor.LineId, donor.Name, to.LineId!.Value, to.Name, amount, false, null,
                        $"Want to move {M(amount)} of the unused {donor.Name} to {to.Name}?"));
                    continue;
                }

                // Saving pays only for spending that has already gone beyond the plan.
                if (to.Status == PlanLineStatus.OnTrack || savingForCycle == null || Math.Floor(saving) < 1)
                    continue;

                var fromSaving = Math.Min(Math.Ceiling(need), Math.Floor(saving));
                saving -= fromSaving;

                list.Add(new PlanMoveSuggestion(null, Plans.Saving, to.LineId!.Value, to.Name, fromSaving, true, saving,
                    $"Move {M(fromSaving)} from saving to {to.Name}? This cycle's planned saving would go to {M(saving)}."));
            }

            return list;
        }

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
            bool hasIncome,
            decimal moved = 0,
            decimal drawn = 0)
        {
            string M(decimal v) => Money.Format(v, currency);

            var reasons = new List<string>();
            // A line whose spending past its limit was covered from savings is not over for the verdict; the drawdown is said instead.
            var over = lines.Where(l => l.Status == PlanLineStatus.Over && Uncovered(l) > 0.005m).OrderByDescending(l => l.Over).ToList();
            var coveredLines = lines.Where(l => l.Status == PlanLineStatus.Over && l.Covered > 0 && Uncovered(l) <= 0.005m).ToList();
            var stretch = lines.Where(l => l.Status == PlanLineStatus.Stretch).OrderByDescending(l => l.Over).ToList();
            var heading = lines
                .Where(l => l.Status == PlanLineStatus.OnTrack && l.ProjectedStatus is PlanLineStatus.Over or PlanLineStatus.Stretch)
                .OrderByDescending(l => l.Projected!.Value - l.Amount)
                .ToList();
            // Moves this cycle change what this cycle plans to save; the plan itself stays.
            // Savings drawn to cover spending explain that much of a shortfall.
            decimal? target = plannedSaving is { } p ? p + moved - drawn : null;
            var shortfall = target is { } t && projectedSaving < t - 0.005m;

            if (plannedSaving < 0)
                reasons.Add($"The plan is {M(-plannedSaving.Value)} short each month: its lines come to more than the income it counts on. Remove something or lower an amount.");

            foreach (var l in over.Take(2))
            {
                reasons.Add(l.Amount > 0
                    ? $"{l.Name} is {Percent(l.Over, l.Amount)} above plan this cycle ({M(l.Over)})."
                    : $"{l.Name} has {M(l.Spent)} spent with nothing planned.");
            }

            foreach (var l in stretch.Take(1))
                reasons.Add($"{l.Name} is {M(l.Over)} above plan, within its ceiling.{(l.Cost is { } cost ? " " + cost.Text : "")}");

            if (!isPast)
            {
                foreach (var l in heading.Take(1))
                {
                    reasons.Add(l.Amount > 0
                        ? $"{l.Name} is heading {Percent(l.Projected!.Value - l.Amount, l.Amount)} above plan at this pace."
                        : $"{l.Name} is heading above plan at this pace.");
                }
            }

            foreach (var l in coveredLines.Take(1))
            {
                if (l.CoverNote != null)
                    reasons.Add(l.CoverNote);
            }

            if (unplanned > 0)
                reasons.Add($"{M(unplanned)} was spent outside the plan's lines.");

            if (shortfall)
            {
                reasons.Add(projectedSaving < 0
                    ? $"Spending is heading {M(-projectedSaving)} above income this cycle."
                    : isPast
                        ? $"Saving came to {M(projectedSaving)}, not the planned {M(target!.Value)}."
                        : $"Saving is heading for {M(projectedSaving)}, not the planned {M(target!.Value)}.");
            }

            if (plannedSaving == null)
                reasons.Add("Add the income you can count on to see what you can save.");

            if (missingRates > 0)
                reasons.Add($"{missingRates} {(missingRates == 1 ? "amount has" : "amounts have")} no exchange rate to {currency} and {(missingRates == 1 ? "is" : "are")} left out.");

            var verdict =
                plannedSaving < 0 || (hasIncome && projectedSaving < 0) || (over.Count > 0 && shortfall) ? PlanVerdict.OffPlan
                : over.Count > 0 || stretch.Count > 0 || (!isPast && heading.Count > 0) || shortfall ? PlanVerdict.AtRisk
                : PlanVerdict.OnTrack;

            if (verdict == PlanVerdict.OnTrack && coveredLines.Count == 0)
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

        /// <summary>Spending past a line's limit (its ceiling, or its amount with none) that no goal covered.</summary>
        public static decimal Uncovered(PlanMonthLine line)
        {
            var limit = line.Ceiling is { } c && c > line.Amount ? c : line.Amount;
            return Math.Max(0, line.Spent - limit - line.Covered);
        }

        private static string Percent(decimal part, decimal whole) =>
            $"{Math.Round(part / whole * 100, 0, MidpointRounding.AwayFromZero):0}%";
    }
}
