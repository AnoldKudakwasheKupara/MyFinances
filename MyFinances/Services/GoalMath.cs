using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// A goal as the timeline reads it. Remaining is in the plan currency
    /// (null when its currency has no rate to it); RemainingOwn in its own.
    /// </summary>
    public sealed record GoalState(
        int Id,
        string Name,
        string Icon,
        GoalKind Kind,
        GoalStatus Status,
        int Order,
        decimal Target,
        decimal Saved,
        Currency Currency,
        DateOnly? DueDate,
        decimal? Remaining)
    {
        public decimal RemainingOwn => Math.Max(0, Target - Saved);

        public bool IsFunded => Saved >= Target;
    }

    /// <summary>
    /// The savings rules of section 7, from plain inputs with no database,
    /// so the Save view, the month view, the reports and the tests share
    /// them.
    ///
    /// - Order: planned saving goes to the first goal that is active, not
    ///   funded and not a sinking fund, then the next. Paused goals wait.
    /// - Sinking funds take their monthly set-aside (remaining ÷ months
    ///   left; all of it once due) off the top; the rest goes to goals.
    /// - Plan date: everything still to save for this goal and the goals
    ///   before it ÷ (planned saving − set-asides). Pace date: the same ÷
    ///   (average saved over the last three whole cycles − set-asides).
    ///   Zero or less: "not reachable at this pace".
    /// - Months are turned into days at 30.4 a month.
    /// </summary>
    public static class GoalMath
    {
        /// <summary>The goals planned saving reaches, in order.</summary>
        public static List<GoalState> Queue(IEnumerable<GoalState> goals) =>
            goals
                .Where(g => g.Status == GoalStatus.Active && g.Kind != GoalKind.SinkingFund && !g.IsFunded)
                .OrderBy(g => g.Order)
                .ThenBy(g => g.Id)
                .ToList();

        /// <summary>The goal planned saving goes to now, if any.</summary>
        public static GoalState? First(IEnumerable<GoalState> goals) => Queue(goals).FirstOrDefault();

        /// <summary>Whole calendar months from today to a date (0 or less once it is this month or gone).</summary>
        public static int MonthsUntil(DateOnly today, DateOnly date) =>
            (date.Year - today.Year) * 12 + date.Month - today.Month;

        /// <summary>
        /// What a sinking fund needs set aside each month to be ready by its
        /// due date: what remains ÷ months left. In the month it falls due,
        /// or once the date has gone, it is all of what remains.
        /// </summary>
        public static decimal SetAside(decimal remaining, DateOnly? due, DateOnly today)
        {
            if (remaining <= 0)
                return 0;

            if (due == null)
                return 0;

            var months = MonthsUntil(today, due.Value);

            return months <= 0 ? Money.Round(remaining) : Money.Round(remaining / months);
        }

        /// <summary>Due date gone with money still to find.</summary>
        public static bool PastDue(decimal remaining, DateOnly? due, DateOnly today) =>
            remaining > 0 && due != null && due.Value < today;

        /// <summary>Months of cover × planned essential spending.</summary>
        public static decimal EmergencyTarget(int months, decimal essentials) =>
            Money.Round(Math.Max(0, months) * Math.Max(0, essentials));

        /// <summary>What the emergency fund holds ÷ planned monthly essentials; null with no essentials planned.</summary>
        public static decimal? MonthsOfCover(decimal saved, decimal essentials) =>
            essentials > 0 ? Math.Round(saved / essentials, 1) : null;

        /// <summary>Saved ÷ income received, as a percent to one place; null with no income.</summary>
        public static decimal? Rate(decimal saved, decimal income) =>
            income > 0 ? Math.Round(saved / income * 100, 1) : null;

        /// <summary>The average of up to the last three whole cycles' saving (oldest first); null with none.</summary>
        public static decimal? Pace(IReadOnlyList<decimal> wholeCycles)
        {
            var last = wholeCycles.TakeLast(Savings.PaceCycles).ToList();

            return last.Count == 0 ? null : Money.Round(last.Average());
        }

        /// <summary>A number of months from today, as a day.</summary>
        public static DateOnly DateAfter(DateOnly today, decimal months) =>
            today.AddDays((int)Math.Min(36_500, Math.Ceiling(months * Savings.DaysPerMonth)));

        /// <summary>
        /// Each goal's months to go at a monthly flow, following the
        /// order: a goal is reached once it and every goal before it are.
        /// Null for goals not in the queue, after a goal with no rate, or
        /// when the flow is zero or less.
        /// </summary>
        public static Dictionary<int, decimal?> Waterfall(IReadOnlyList<GoalState> queue, decimal? flow)
        {
            var months = new Dictionary<int, decimal?>();
            decimal? before = 0;

            foreach (var g in queue)
            {
                before = before == null || g.Remaining == null ? null : before + g.Remaining;
                months[g.Id] = before == null || flow is not { } f || f <= 0 ? null : Math.Round(before.Value / f, 1);
            }

            return months;
        }

        /// <summary>
        /// Every goal's two dates, with the words to show. Planned and pace
        /// are monthly saving before the sinking funds' set-aside.
        /// </summary>
        public static Dictionary<int, GoalTimeline> Timelines(
            IReadOnlyList<GoalState> goals,
            decimal? planned,
            decimal? pace,
            int paceCycles,
            decimal setAside,
            Currency currency,
            DateOnly today)
        {
            string M(decimal v) => Money.Format(v, currency);

            var queue = Queue(goals);
            decimal? planFlow = planned is { } p ? p - setAside : null;
            decimal? paceFlow = pace is { } a ? a - setAside : null;
            var byPlan = Waterfall(queue, planFlow);
            var byPace = Waterfall(queue, paceFlow);
            var result = new Dictionary<int, GoalTimeline>();
            var afterSinking = setAside > 0 ? $", after {M(setAside)} for sinking funds" : "";

            foreach (var g in goals)
            {
                if (g.IsFunded || g.Status == GoalStatus.Achieved)
                {
                    result[g.Id] = new GoalTimeline(currency, 0, null, null, true, "Reached", null, null, true, "Reached", "The target has been reached.");
                    continue;
                }

                if (g.Status == GoalStatus.Cancelled)
                {
                    result[g.Id] = new GoalTimeline(currency, g.Remaining, null, null, false, "Cancelled", null, null, false, "Cancelled", "A cancelled goal gets no saving.");
                    continue;
                }

                if (g.Status == GoalStatus.Paused)
                {
                    result[g.Id] = new GoalTimeline(currency, g.Remaining, null, null, false, "Paused", null, null, false, "Paused",
                        "Paused: planned saving goes to the goals after it until it is started again.");
                    continue;
                }

                if (g.Kind == GoalKind.SinkingFund)
                {
                    var due = g.DueDate is { } d ? $"Due {d:d MMM yyyy}" : "No due date";
                    result[g.Id] = new GoalTimeline(currency, g.Remaining, g.DueDate, null, true, due, g.DueDate, null, true, due,
                        "A sinking fund is set aside each month to be ready by its due date, before the goals.");
                    continue;
                }

                if (g.Remaining == null || !byPlan.ContainsKey(g.Id))
                {
                    result[g.Id] = new GoalTimeline(currency, null, null, null, false, "No date", null, null, false, "No date",
                        $"{g.Currency} has no exchange rate to {currency}, so this goal and the ones after it have no dates. Add a rate under Settings.");
                    continue;
                }

                var position = queue.FindIndex(q => q.Id == g.Id);
                var stillToSave = queue.Take(position + 1).Sum(q => q.Remaining ?? 0);
                var ahead = position > 0 ? $" for it and the {position} {(position == 1 ? "goal" : "goals")} before it" : "";

                var planMonths = byPlan[g.Id];
                var paceMonths = byPace.GetValueOrDefault(g.Id);
                DateOnly? planDate = planMonths is { } pm ? DateAfter(today, pm) : null;
                DateOnly? paceDate = paceMonths is { } am ? DateAfter(today, am) : null;

                var planText = planned == null
                    ? "No plan yet"
                    : planDate is { } pd ? $"About {pd:MMM yyyy}" : "Not reachable at the planned saving";
                var paceText = pace == null
                    ? "Not enough history yet"
                    : paceDate is { } ad ? $"About {ad:MMM yyyy}" : "Not reachable at this pace";

                var parts = new List<string> { $"Estimates. {M(stillToSave)} still to save{ahead}." };

                if (planned != null)
                    parts.Add($"Plan date: at {M(planned.Value)} a month of planned saving{afterSinking}.");

                if (pace != null)
                    parts.Add($"Pace date: at {M(pace.Value)} a month, the average saved over the last {paceCycles} {(paceCycles == 1 ? "cycle" : "cycles")}{afterSinking}.");
                else
                    parts.Add("The pace date needs one whole cycle of entries.");

                result[g.Id] = new GoalTimeline(currency, g.Remaining, planDate, planMonths, planDate != null, planText,
                    paceDate, paceMonths, paceDate != null, paceText, string.Join(" ", parts));
            }

            return result;
        }
    }
}
