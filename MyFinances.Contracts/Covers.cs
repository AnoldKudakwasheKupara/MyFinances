using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- What covered an overspend ----------

    /// <summary>
    /// What a person can pick when an entry takes a line past its ceiling
    /// (or past its plan, with no ceiling): "Cover the extra $50.00 from:".
    /// Extra is what this entry took beyond the limit that nothing covers
    /// yet, in the plan currency. Lines are those with room this cycle
    /// (only while the cycle runs); Emergency and Goals hold money in the
    /// plan currency. CanBorrow when the next cycle's plan has the same
    /// line. Existing lists what already covers this entry. Days on a goal
    /// is how much later the first goal is reached if it pays.
    /// </summary>
    public record CoverOffer(
        int TransactionId,
        int? LineId,
        string Line,
        decimal Extra,
        Currency Currency,
        string Text,
        IReadOnlyList<CoverLineOption> Lines,
        CoverGoalOption? Emergency,
        IReadOnlyList<CoverGoalOption> Goals,
        bool CanBorrow,
        DateOnly? NextCycleStart,
        IReadOnlyList<DrawdownResponse> Existing);

    /// <summary>A line with room this cycle: Room is what it has left.</summary>
    public record CoverLineOption(int LineId, string Name, decimal Room);

    /// <summary>
    /// A goal with money in it. Covers is how much of the extra it can pay
    /// (the extra, or its balance if less); Days how much that delays the
    /// first goal, an estimate; MonthsOfCoverAfter, for the emergency
    /// fund, what it would cover then.
    /// </summary>
    public record CoverGoalOption(int GoalId, string Name, decimal Balance, decimal Covers, int? Days, decimal? MonthsOfCoverAfter = null);

    /// <summary>The chips under "Cover the extra from:".</summary>
    public enum CoverChoice
    {
        [System.ComponentModel.DataAnnotations.Display(Name = "Another line")]
        Line,

        [System.ComponentModel.DataAnnotations.Display(Name = "Emergency fund")]
        EmergencyFund,

        [System.ComponentModel.DataAnnotations.Display(Name = "A savings goal")]
        Goal,

        [System.ComponentModel.DataAnnotations.Display(Name = "Next month's plan")]
        NextCycle,

        [System.ComponentModel.DataAnnotations.Display(Name = "Leave it over")]
        LeaveOver
    }

    /// <summary>
    /// Covers some or all of an entry's extra (Amount; empty for all of
    /// it). Name the entry by id or by the id the phone gave it. LineId for
    /// another line, GoalId for a savings goal. LeaveOver records nothing.
    /// </summary>
    public class CoverRequest
    {
        public int? TransactionId { get; set; }

        public Guid? ClientId { get; set; }

        public CoverChoice Choice { get; set; }

        public int? LineId { get; set; }

        public int? GoalId { get; set; }

        public decimal? Amount { get; set; }

        public string? Reason { get; set; }
    }

    /// <summary>
    /// A drawdown: the link between an entry and what paid for its extra.
    /// From names the line, goal or "next cycle's plan". A drawdown from a
    /// goal recorded a withdrawal from it; CanRepay until it is put back
    /// (RepaidOn). CanUndo while it can still be taken back.
    /// </summary>
    public record DrawdownResponse(
        int Id,
        DateOnly Date,
        int TransactionId,
        string Entry,
        DrawdownSource Source,
        string Line,
        string From,
        int? GoalId,
        decimal Amount,
        Currency Currency,
        string? Reason,
        DateOnly? RepaidOn,
        bool CanRepay,
        bool CanUndo,
        string Text);

    /// <summary>What a cover did, in words, and the offer as it now stands.</summary>
    public record CoverDone(string Message, DrawdownResponse? Drawdown, CoverOffer? Offer);

    /// <summary>Drawdowns in one cycle, for the watch list (Phase 7).</summary>
    public record DrawdownCycle(DateOnly Start, DateOnly End, int Count, decimal Amount, decimal Repaid);

    /// <summary>
    /// What the watch list needs about savings used for spending:
    /// drawdowns from goals per cycle (oldest first), how many cycles in a
    /// row up to now had one, the total this year, and the emergency fund's
    /// months of cover against the months it aims for.
    /// </summary>
    public record SavingsWatchData(
        Currency Currency,
        IReadOnlyList<DrawdownCycle> Cycles,
        int CyclesInARow,
        decimal DrawnThisYear,
        decimal? MonthsOfCover,
        int CoverMonths);

    public static class Covers
    {
        public const int MaxReason = 200;

        public static string Text(CoverChoice choice) => choice switch
        {
            CoverChoice.Line => "Another line",
            CoverChoice.EmergencyFund => "Emergency fund",
            CoverChoice.Goal => "A savings goal",
            CoverChoice.NextCycle => "Next month's plan",
            _ => "Leave it over"
        };

        public const string NextCyclePlan = "next cycle's plan";
    }
}
