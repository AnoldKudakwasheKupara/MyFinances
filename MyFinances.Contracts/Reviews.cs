using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- The monthly review ----------

    /// <summary>What to do with a line that went over: raise its plan, hold it, or cut it next month.</summary>
    public enum ReviewDecision
    {
        Hold,

        Raise,

        Cut
    }

    /// <summary>A plan line in the review: planned, spent and the difference (spent less planned).</summary>
    public record ReviewLine(
        int? LineId,
        string Name,
        string Icon,
        CategoryGroup? Group,
        decimal Planned,
        decimal Spent,
        decimal Difference,
        PlanLineStatus Status);

    /// <summary>A headline group in the review, its lines added up.</summary>
    public record ReviewGroup(string Name, CategoryGroup? Group, decimal Planned, decimal Spent, decimal Difference);

    /// <summary>
    /// One of the biggest overruns: what it cost the cycle's saving, in
    /// money and in days of planned saving, and what each decision would
    /// make the line next cycle.
    /// </summary>
    public record ReviewOverrun(
        int LineId,
        string Name,
        decimal Planned,
        decimal Spent,
        decimal Over,
        decimal SavingCost,
        int? Days,
        string? Goal,
        string Text,
        decimal RaiseTo,
        decimal CutTo,
        ReviewDecision? Decided);

    /// <summary>Spending by intent: planned, unplanned, impulse and not tagged, with a sentence.</summary>
    public record IntentSplit(decimal Planned, decimal Unplanned, decimal Impulse, decimal NotTagged, decimal Total, string Text);

    /// <summary>
    /// The review of one cycle: plan against actual per group and line,
    /// ranked by the difference; the three biggest overruns and the
    /// saving they cost; planned against unplanned and impulse. A done
    /// review keeps its date and decisions.
    /// </summary>
    public record ReviewResponse(
        Currency Currency,
        DateOnly CycleStart,
        DateOnly CycleEnd,
        bool IsCurrent,
        bool HasPlan,
        DateOnly Previous,
        DateOnly? Next,
        decimal Income,
        decimal Spent,
        decimal? PlannedSaving,
        decimal Saved,
        IReadOnlyList<ReviewGroup> Groups,
        IReadOnlyList<ReviewLine> Lines,
        IReadOnlyList<ReviewOverrun> Overruns,
        IntentSplit Intent,
        string Summary,
        bool CanReview,
        DateTime? DoneAt,
        DateOnly AppliesFrom,
        IReadOnlyList<string> MissingRates);

    public class ReviewDecisionRequest
    {
        public int LineId { get; set; }

        public ReviewDecision Decision { get; set; }
    }

    /// <summary>Marks a cycle reviewed, with a decision for each overrun (none given: hold).</summary>
    public class ReviewDoneRequest
    {
        public DateOnly CycleStart { get; set; }

        public List<ReviewDecisionRequest> Decisions { get; set; } = new();
    }

    public record ReviewDone(string Message, ReviewResponse Review);

    // ---------- The year-end review ----------

    /// <summary>
    /// A table of the year-end review. The page, the phone and the PDF
    /// all print these same cells, so the PDF shows what the screen shows.
    /// </summary>
    public record ReviewSection(
        string Key,
        string Title,
        IReadOnlyList<ReportColumnResponse> Columns,
        IReadOnlyList<IReadOnlyList<ReportCellResponse>> Rows,
        IReadOnlyList<ReportCellResponse>? Totals,
        IReadOnlyList<string> Notes);

    /// <summary>Where money went beyond spending: debts, investments, projects and saving.</summary>
    public record YearWhereItWent(decimal Debts, decimal Investments, decimal Projects, decimal Saving);

    /// <summary>
    /// The year in review, in the reporting currency at each entry's own
    /// date rate: totals in and out, then the tables.
    /// </summary>
    public record YearReviewResponse(
        int Year,
        DateOnly From,
        DateOnly To,
        Currency Currency,
        decimal TotalIn,
        decimal TotalOut,
        YearWhereItWent Where,
        IReadOnlyList<ReviewSection> Sections,
        IReadOnlyList<string> Notes,
        string Warning);

    public static class Reviews
    {
        /// <summary>The overruns a review asks a decision about.</summary>
        public const int Overruns = 3;

        /// <summary>A running cycle can be reviewed in its last few days.</summary>
        public const int ReviewDaysBeforeEnd = 3;

        /// <summary>How long after a cycle ends the invitation to review it stays.</summary>
        public const int InviteDays = 14;

        /// <summary>4.16: every export of the reviews says it holds personal details.</summary>
        public const string PersonalDataWarning =
            "This file contains personal details: the people you pay and are paid by, and what passed between you. Keep it somewhere private.";

        public static string Text(ReviewDecision decision) => decision switch
        {
            ReviewDecision.Raise => "Raise the plan",
            ReviewDecision.Cut => "Cut it next month",
            _ => "Hold the plan"
        };

        public static string Text(TransactionIntent intent) => intent switch
        {
            TransactionIntent.Planned => "Planned",
            TransactionIntent.Unplanned => "Unplanned",
            TransactionIntent.Impulse => "Impulse",
            _ => "Not tagged"
        };
    }
}
