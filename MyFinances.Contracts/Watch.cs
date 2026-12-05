using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- The watch list: what needs attention ----------

    /// <summary>How soon an item wants a look; the list is ranked by it first.</summary>
    public enum WatchLevel
    {
        Info,

        Warning,

        Urgent
    }

    /// <summary>
    /// Where an item's one tap goes. The website follows the item's link;
    /// the phone opens its own screen for the action (and the id, if any).
    /// </summary>
    public enum WatchAction
    {
        Plan,
        Review,
        Goal,
        Savings,
        Bill,
        Debt,
        Person,
        Habits,
        Household,
        QuickAdd,
        Transactions,
        Report
    }

    /// <summary>One of the numbers an item is based on, as words and a figure.</summary>
    public record WatchFigure(string Label, string Value);

    /// <summary>
    /// Something that needs attention: a fact in a sentence, the numbers
    /// it comes from, and one action. <see cref="Rule"/> is the rule that
    /// raised it, so muting the item mutes the rule.
    /// </summary>
    public record WatchItemResponse(
        string Key,
        string Rule,
        WatchLevel Level,
        string Icon,
        string Title,
        string Reason,
        IReadOnlyList<WatchFigure> Figures,
        string ActionText,
        WatchAction Action,
        int? ActionId,
        string Link);

    /// <summary>At most five items, ranked; how many more there were; how many rules are muted.</summary>
    public record WatchListResponse(IReadOnlyList<WatchItemResponse> Items, int More, int Muted);

    /// <summary>A rule as the settings page shows it: on or muted, and its threshold.</summary>
    public record WatchRuleResponse(
        string Rule,
        string Name,
        string Description,
        bool Muted,
        decimal? Threshold,
        decimal? DefaultThreshold,
        string? ThresholdLabel,
        decimal? Min,
        decimal? Max);

    /// <summary>Mutes or turns on a rule, and sets its threshold (empty: the default).</summary>
    public class WatchRuleRequest
    {
        public bool Muted { get; set; }

        public decimal? Threshold { get; set; }
    }

    /// <summary>A rule: its key, words, and the threshold it starts with.</summary>
    public record WatchRuleDefinition(
        string Rule,
        string Name,
        string Description,
        decimal? DefaultThreshold,
        string? ThresholdLabel,
        decimal? Min,
        decimal? Max);

    public static class Watch
    {
        /// <summary>Home and the phone show at most this many, ranked.</summary>
        public const int MaxItems = 5;

        public const string LineRunsOut = "line-runs-out";
        public const string IncomeLate = "income-late";
        public const string SavingRateFalling = "saving-rate-falling";
        public const string FamilySupportOver = "family-support-over";
        public const string UnplannedGrowing = "unplanned-growing";
        public const string DebtOverdue = "debt-overdue";
        public const string NotSetAside = "not-set-aside";
        public const string NoEntries = "no-entries";
        public const string PlanNotReviewed = "plan-not-reviewed";
        public const string HabitOver = "habit-over";
        public const string AllowanceUsed = "allowance-used";
        public const string MemberShareGrowing = "member-share-growing";
        public const string SavingsCovering = "savings-covering";
        public const string EmergencyLow = "emergency-low";
        public const string DrawdownsThisYear = "drawdowns-this-year";

        /// <summary>Every rule, in the order the list ranks them within a level.</summary>
        public static readonly IReadOnlyList<WatchRuleDefinition> Rules =
        [
            new(DebtOverdue, "A debt is overdue", "Money owed to you, or by you, past its due date.", 1, "Days past the due date", 1, 90),
            new(LineRunsOut, "A line runs out early", "A plan line that is over, or will run out before the cycle ends at this pace.", 10, "Percent over the plan", 0, 100),
            new(NotSetAside, "Money not set aside", "A bill or sinking fund that is due soon, and the money for it is not there yet.", 14, "Days ahead", 1, 60),
            new(IncomeLate, "Income is late or lower", "Income the plan counts on that has not all come in.", 5, "Days into the cycle", 1, 28),
            new(FamilySupportOver, "Family support above its allowance", "A family support line above its allowance or its ceiling.", null, null, null, null),
            new(AllowanceUsed, "A personal allowance is used up early", "A household member's allowance spent before the cycle ends.", 3, "Days still left in the cycle", 1, 28),
            new(HabitOver, "A habit is above its limit or growing", "A habit category over its monthly limit, or higher several months running.", 3, "Months in a row", 2, 12),
            new(SavingsCovering, "Savings covering spending", "Savings were used to cover spending several cycles in a row.", 3, "Cycles in a row", 2, 12),
            new(SavingRateFalling, "Saving rate falling", "The saving rate fell several cycles in a row.", 2, "Cycles in a row", 2, 6),
            new(UnplannedGrowing, "Unplanned spending growing", "Unplanned and impulse spending higher than the months before.", 20, "Percent higher", 5, 200),
            new(MemberShareGrowing, "A member's share growing", "One person's share of household spending rising.", 10, "Percentage points", 5, 50),
            new(EmergencyLow, "Emergency fund below its cover", "The emergency fund covers fewer months of essentials than this.", 3, "Months of cover", 1, 24),
            new(DrawdownsThisYear, "Drawdowns this year", "Money taken from savings to cover spending this year, above this amount.", 0, "Amount", 0, null),
            new(NoEntries, "No entries for a few days", "Nothing recorded for several days, so the figures may be incomplete.", 4, "Days", 2, 30),
            new(PlanNotReviewed, "Plan not reviewed", "Cycles ended without a review.", 2, "Cycles", 1, 12)
        ];

        public static WatchRuleDefinition? Find(string? rule) =>
            Rules.FirstOrDefault(r => string.Equals(r.Rule, rule, StringComparison.OrdinalIgnoreCase));
    }
}
