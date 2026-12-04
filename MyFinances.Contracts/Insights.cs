using MyFinances.Entities;

namespace MyFinances.Contracts
{
    /// <summary>One period the insights compare: a pay cycle, or a calendar month before there is a plan.</summary>
    public record InsightPeriod(string Label, DateOnly Start, DateOnly End, decimal Spent);

    /// <summary>A group's share of spending in each period, oldest first (percent, 0 to 100), with the amounts.</summary>
    public record GroupShareRow(CategoryGroup Group, string Name, IReadOnlyList<decimal> Shares, IReadOnlyList<decimal> Amounts);

    /// <summary>A category that changed the most between the last two periods.</summary>
    public record CategoryChange(int? CategoryId, string Name, string Icon, decimal Before, decimal After, decimal Change, string Text);

    /// <summary>
    /// A cost that comes at the same time each year, such as school fees in
    /// January: the usual amount in its month against a usual month. An
    /// estimate from the years recorded.
    /// </summary>
    public record SeasonalPattern(int? CategoryId, string Name, string Icon, int Month, decimal InMonth, decimal Usual, int Years, string Text);

    /// <summary>
    /// The insights, worked out once on the server: each group's share of
    /// spending over the last cycles with a sentence where one has drifted,
    /// the biggest changes since the period before, and costs that come at
    /// the same time each year (once there is a year of entries). Basis
    /// says whether periods are pay cycles or calendar months.
    /// </summary>
    public record InsightsResponse(
        Currency Currency,
        string Basis,
        IReadOnlyList<InsightPeriod> Periods,
        IReadOnlyList<GroupShareRow> Groups,
        IReadOnlyList<string> Drift,
        string? ChangesBetween,
        IReadOnlyList<CategoryChange> Changes,
        IReadOnlyList<SeasonalPattern> Patterns,
        string PatternsNote,
        int Unconverted);

    /// <summary>Limits and words for the insights, the same on the phone and the website.</summary>
    public static class Insights
    {
        /// <summary>Periods looked at, at most.</summary>
        public const int MaxPeriods = 12;

        /// <summary>Periods needed before a drift is described.</summary>
        public const int DriftPeriods = 6;

        /// <summary>A group's share has to move this many points to be called drift.</summary>
        public const decimal DriftPoints = 10;

        /// <summary>Months of entries needed before month-of-year patterns are looked for.</summary>
        public const int PatternMonths = 12;

        /// <summary>
        /// A share as people say it: "a fifth", "about a third", or "45%"
        /// when no simple fraction is close.
        /// </summary>
        public static string ShareWords(decimal percent)
        {
            (decimal At, string Words)[] fractions =
            [
                (10m, "a tenth"),
                (20m, "a fifth"),
                (25m, "a quarter"),
                (100m / 3, "a third"),
                (40m, "two fifths"),
                (50m, "half"),
                (60m, "three fifths"),
                (200m / 3, "two thirds"),
                (75m, "three quarters"),
                (80m, "four fifths")
            ];

            var (at, words) = fractions.MinBy(f => Math.Abs(f.At - percent));
            var gap = Math.Abs(at - percent);

            return gap <= 1.5m ? words
                : gap <= 3.5m ? "about " + words
                : $"{Math.Round(percent, 0):0}%";
        }

        public static string MonthName(int month) =>
            System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);
    }
}
