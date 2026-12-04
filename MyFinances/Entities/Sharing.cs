namespace MyFinances.Entities
{
    /// <summary>
    /// The owner (UserId) lets a partner, who signs in with their own
    /// account, see the household's shared lines and goals, read-only.
    /// The invite link's token is kept only as a SHA-256 hash, works once
    /// and for seven days. PartnerUserId is empty until the partner
    /// accepts. Only an Active share with the partner signed in opens the
    /// shared view, and that view is built by SharedHouseholdService
    /// alone. The row is the owner's: the partner's accept and leave are
    /// narrow updates made by that service, never a general save.
    /// </summary>
    public class HouseholdShare : IUserOwned
    {
        public int Id { get; set; }

        /// <summary>The owner: the household whose figures are shared.</summary>
        public int UserId { get; set; }

        /// <summary>The partner's own account, once they accept.</summary>
        public int? PartnerUserId { get; set; }

        public string InviteEmail { get; set; } = string.Empty;

        /// <summary>SHA-256 of the invite token, as hex; empty once used or stopped.</summary>
        public string? TokenHash { get; set; }

        public DateTime? TokenExpiresAt { get; set; }

        public ShareStatus Status { get; set; } = ShareStatus.Invited;

        /// <summary>The household member the partner is, so their own totals read "you". Optional.</summary>
        public int? MemberId { get; set; }

        public HouseholdMember? Member { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime? AcceptedAt { get; set; }

        /// <summary>When it was stopped by the owner, or left by the partner.</summary>
        public DateTime? EndedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
