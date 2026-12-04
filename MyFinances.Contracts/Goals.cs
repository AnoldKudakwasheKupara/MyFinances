using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Savings goals ----------

    /// <summary>
    /// A savings goal and how far it has come. Remaining never goes
    /// below zero; MonthlyNeeded is what to put away each month to reach
    /// the target date, when there is one and something is still to go.
    /// </summary>
    public record GoalResponse(
        int Id,
        string Name,
        string? Description,
        string Icon,
        decimal TargetAmount,
        Currency Currency,
        DateOnly? TargetDate,
        int? AccountId,
        string? AccountName,
        GoalStatus Status,
        decimal Saved,
        decimal Remaining,
        decimal Percent,
        decimal? MonthlyNeeded,
        GoalKind Kind = GoalKind.Standard,
        int Order = 0,
        DateOnly? DueDate = null,
        int? CoverMonths = null,
        decimal? MonthlySetAside = null,
        bool PastDue = false,
        DateOnly? ReviewedOn = null,
        bool NeedsReview = false,
        GoalTimeline? Timeline = null,
        int? PaydayBillId = null,
        decimal? MonthsOfCover = null,
        decimal Drawn = 0);

    /// <summary>
    /// When a goal is reached, two ways, both estimates: at the planned
    /// saving (PlanDate) and at the pace of the last cycles (PaceDate).
    /// A date is null when it cannot be reached (Reachable false: saving
    /// is zero or below) or cannot be known (no rate, paused, a sinking
    /// fund, reached). The texts are ready to show; Assumption says what
    /// the dates rest on. Remaining is in the plan currency.
    /// </summary>
    public record GoalTimeline(
        Currency Currency,
        decimal? Remaining,
        DateOnly? PlanDate,
        decimal? PlanMonths,
        bool PlanReachable,
        string PlanText,
        DateOnly? PaceDate,
        decimal? PaceMonths,
        bool PaceReachable,
        string PaceText,
        string Assumption);

    /// <summary>A goal's target (and date) before and after a change.</summary>
    public record GoalTargetChangeResponse(int Id, DateOnly ChangedOn, decimal OldTarget, decimal NewTarget, DateOnly? OldDate, DateOnly? NewDate);

    /// <summary>
    /// Money put towards a goal (positive) or taken back out (negative).
    /// When money moved between accounts for it, the transfer's accounts
    /// are named; otherwise it only earmarked money already held.
    /// </summary>
    public record GoalContributionResponse(
        int Id,
        DateOnly Date,
        decimal Amount,
        string? Notes,
        int? TransactionId,
        string? FromAccountName,
        string? ToAccountName,
        bool IsOpening = false,
        int? DrawdownId = null)
    {
        public bool MovedMoney => TransactionId != null;
    }

    /// <summary>A goal with its history, newest first. Message says what a change just did, such as "Goal reached!".</summary>
    public record GoalDetailResponse(
        GoalResponse Goal,
        IReadOnlyList<GoalContributionResponse> Contributions,
        string? Message = null,
        IReadOnlyList<GoalTargetChangeResponse>? TargetChanges = null,
        IReadOnlyList<DrawdownResponse>? Drawdowns = null);

    /// <summary>A suggestion the website offers for a new goal: its icon and an example name.</summary>
    public record GoalIdea(string Icon, string Example);

    /// <summary>A new goal or a change to one. Status is only read on a change; new goals start Active.</summary>
    public class GoalRequest
    {
        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        public decimal TargetAmount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        public DateOnly? TargetDate { get; set; }

        /// <summary>The account the goal's money is kept in, in the goal's currency.</summary>
        public int? AccountId { get; set; }

        public GoalStatus Status { get; set; } = GoalStatus.Active;

        /// <summary>One of the ideas' icons; anything else becomes the piggy bank.</summary>
        public string Icon { get; set; } = "piggy-bank";

        /// <summary>Empty keeps what the goal is (a new goal is Standard).</summary>
        public GoalKind? Kind { get; set; }

        /// <summary>A sinking fund's due date; empty keeps the one it has. Needed for a new sinking fund.</summary>
        public DateOnly? DueDate { get; set; }

        /// <summary>An emergency fund's months of cover, 1 to 24; empty keeps it (3 for a new one).</summary>
        public int? CoverMonths { get; set; }
    }

    /// <summary>The goals in the order planned saving should reach them, first first. Goals left out keep their places after these.</summary>
    public class GoalOrderRequest
    {
        public List<int> Ids { get; set; } = new();
    }

    /// <summary>
    /// A payday saving transfer for a goal, set up like a bill: due on
    /// NextDueDate and every Frequency after, from FromAccountId (into the
    /// goal's account, when it has one). It waits to be confirmed; nothing
    /// is ever posted on its own.
    /// </summary>
    public class PaydayTransferRequest
    {
        public decimal Amount { get; set; }

        public int? FromAccountId { get; set; }

        public DateOnly NextDueDate { get; set; }

        public Frequency Frequency { get; set; } = Frequency.Monthly;

        public int ReminderDays { get; set; } = 1;
    }

    /// <summary>
    /// Money put towards a goal, or with Withdraw (or a negative amount)
    /// taken back out. With OtherAccountId, a transfer between that
    /// account and the goal's own is recorded too.
    /// </summary>
    public class ContributionRequest
    {
        public DateOnly Date { get; set; }

        public decimal Amount { get; set; }

        public bool Withdraw { get; set; }

        public int? OtherAccountId { get; set; }

        public string? Notes { get; set; }
    }
}
