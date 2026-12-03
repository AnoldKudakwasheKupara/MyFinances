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
        decimal? MonthlyNeeded);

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
        string? ToAccountName)
    {
        public bool MovedMoney => TransactionId != null;
    }

    /// <summary>A goal with its history, newest first. Message says what a change just did, such as "Goal reached!".</summary>
    public record GoalDetailResponse(GoalResponse Goal, IReadOnlyList<GoalContributionResponse> Contributions, string? Message = null);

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
