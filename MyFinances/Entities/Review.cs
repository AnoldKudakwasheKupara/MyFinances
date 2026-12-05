namespace MyFinances.Entities
{
    /// <summary>
    /// A watch-list rule the person changed: muted, or a threshold of
    /// their own. A rule with no row is on, at its default threshold.
    /// </summary>
    public class WatchSetting : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>The rule's key, as in <c>Contracts.Watch.Rules</c>.</summary>
        public string Rule { get; set; } = string.Empty;

        public bool IsMuted { get; set; }

        /// <summary>Empty: the rule's default.</summary>
        public decimal? Threshold { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// A cycle the person reviewed: when, and what they decided for each
    /// overrun (kept as text, "line id:decision" pairs). The "plan not
    /// reviewed" watch rule reads it.
    /// </summary>
    public class Review : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public DateOnly CycleStart { get; set; }

        public DateOnly CycleEnd { get; set; }

        public DateTime DoneAt { get; set; }

        /// <summary>What was decided, e.g. "Groceries: Raise to 450; Transport: Hold".</summary>
        public string? Decisions { get; set; }

        /// <summary>The cycle the decisions changed the plan from, if any did.</summary>
        public DateOnly? AppliedFrom { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// A kind of tip and how it stands for this person: when it was last
    /// shown, until when it is snoozed ("Not now"), and whether the kind
    /// is muted ("Don't show this kind").
    /// </summary>
    public class Tip : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>The tip's kind, as in <c>Contracts.Tips.Kinds</c>.</summary>
        public string Kind { get; set; } = string.Empty;

        public DateTime? ShownAt { get; set; }

        public DateOnly? SnoozedUntil { get; set; }

        public bool IsMuted { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
