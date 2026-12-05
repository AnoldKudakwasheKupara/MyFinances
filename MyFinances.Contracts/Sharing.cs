using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- The owner's side: Settings › Sharing ----------

    /// <summary>
    /// One share the owner made: who it went to, where it stands and when.
    /// The partner's name shows once they have accepted. No token is ever
    /// sent back; the link is shown once, when the invite is made.
    /// </summary>
    public record ShareResponse(
        int Id,
        string InviteEmail,
        ShareStatus Status,
        string? PartnerName,
        string? PartnerEmail,
        int? MemberId,
        string? MemberName,
        DateTime CreatedAt,
        DateTime? AcceptedAt,
        DateTime? EndedAt,
        DateTime? InviteExpiresAt,
        bool InviteExpired);

    /// <summary>A plan line of the running plan, and whether it is shared.</summary>
    public record ShareableLine(
        int LineId,
        string Name,
        string Icon,
        string? MemberName,
        ShareVisibility Visibility,
        bool PrivateAllowance,
        bool CanBePrivateAllowance);

    /// <summary>A goal, and whether it is shared.</summary>
    public record ShareableGoal(int GoalId, string Name, string Icon, GoalStatus Status, ShareVisibility Visibility);

    /// <summary>
    /// Settings › Sharing: the owner's shares, what the partner can see
    /// (in words and item by item), and the households shared with this
    /// person. Statement is the plain sentence both sides read.
    /// </summary>
    public record SharingResponse(
        IReadOnlyList<ShareResponse> Shares,
        IReadOnlyList<ShareableLine> Lines,
        IReadOnlyList<ShareableGoal> Goals,
        bool ShareHabitLimits,
        string Statement,
        IReadOnlyList<string> Shared,
        IReadOnlyList<string> NeverShared,
        IReadOnlyList<SharedWithMe> SharedWithMe,
        bool EmailEnabled);

    /// <summary>An invite to make: the partner's email and, optionally, who they are in the household.</summary>
    public class ShareInviteRequest
    {
        public string Email { get; set; } = string.Empty;

        /// <summary>The household member the partner is, so their own totals are marked "you".</summary>
        public int? MemberId { get; set; }
    }

    /// <summary>
    /// An invite made. Link carries the one-time token: it is shown once,
    /// to the owner, and only its hash is kept. EmailSent is false when
    /// email is not set up, so the owner sends the link themselves.
    /// </summary>
    public record ShareInviteResponse(ShareResponse Share, string Link, bool EmailSent);

    /// <summary>Whether one plan line is shared, and for a personal allowance whether it shows as one total.</summary>
    public class ShareLineRequest
    {
        public bool Shared { get; set; }

        /// <summary>
        /// A private allowance the household agreed: the partner sees its
        /// total only, never what it went on. Only for a member's allowance.
        /// </summary>
        public bool PrivateAllowance { get; set; }
    }

    /// <summary>Whether a goal, or the habit limits, are shared.</summary>
    public class ShareSwitchRequest
    {
        public bool Shared { get; set; }
    }

    // ---------- The partner's side ----------

    /// <summary>A household someone shared with this person.</summary>
    public record SharedWithMe(int ShareId, string OwnerName, DateTime SharedSince);

    /// <summary>Accepting an invite: the token from the link (or the whole link).</summary>
    public class ShareAcceptRequest
    {
        public string Token { get; set; } = string.Empty;
    }

    /// <summary>
    /// What the accept page shows before the partner says yes: whose
    /// household, the address it was sent to (partly hidden), and why it
    /// cannot be used if it cannot.
    /// </summary>
    public record ShareInvitePreview(bool Usable, string? OwnerName, string? SentTo, string? Problem);

    /// <summary>An amount with its label: spending in a category, or on a line.</summary>
    public record SharedAmount(string Name, decimal Amount);

    /// <summary>
    /// A shared plan line this cycle. ByCategory says where the money went;
    /// it is empty for a private allowance, which shows as one total only.
    /// </summary>
    public record SharedLine(
        string Name,
        string Icon,
        string? MemberName,
        decimal Planned,
        decimal? Ceiling,
        decimal Spent,
        decimal Left,
        PlanLineStatus Status,
        string StatusText,
        bool PrivateAllowance,
        IReadOnlyList<SharedAmount> ByCategory);

    /// <summary>A shared goal and how far it has come.</summary>
    public record SharedGoal(
        string Name,
        string Icon,
        GoalKind Kind,
        GoalStatus Status,
        decimal Target,
        decimal Saved,
        decimal Percent,
        Currency Currency,
        DateOnly? DueDate);

    /// <summary>
    /// A household member's spending this cycle on the shared lines, by
    /// line. A private allowance is one row, its total.
    /// </summary>
    public record SharedMember(string Name, HouseholdRole Role, bool IsYou, decimal Spent, IReadOnlyList<SharedAmount> ByLine);

    /// <summary>
    /// A limit the household works to: a personal allowance (a shared line
    /// for a member) or a habit's monthly limit, with who set it and when.
    /// </summary>
    public record SharedLimit(
        string Kind,
        string Name,
        string? MemberName,
        decimal Limit,
        decimal Spent,
        Currency Currency,
        string SetBy,
        DateTime SetOn,
        string Sentence);

    /// <summary>
    /// The shared household view, read-only: the owner's running cycle,
    /// the lines and goals they shared, spending per member on those lines,
    /// and the limits. Nothing else of the owner's is in it: no accounts,
    /// entries, notes, income or anything kept private.
    /// </summary>
    public record SharedHouseholdResponse(
        int ShareId,
        string OwnerName,
        DateTime SharedSince,
        bool HasPlan,
        DateOnly CycleStart,
        DateOnly CycleEnd,
        int DaysLeft,
        Currency Currency,
        decimal Planned,
        decimal Spent,
        decimal Left,
        IReadOnlyList<SharedLine> Lines,
        IReadOnlyList<SharedGoal> Goals,
        IReadOnlyList<SharedMember> Members,
        IReadOnlyList<SharedLimit> Limits,
        string Statement,
        IReadOnlyList<string> Shared);

    /// <summary>Words and limits for household sharing, the same on the phone and the website.</summary>
    public static class Sharing
    {
        /// <summary>How long an invite link works.</summary>
        public const int InviteDays = 7;

        /// <summary>Open shares (invited or active) one person may have at a time.</summary>
        public const int MaxOpen = 5;

        public const int MaxEmail = 256;

        public static string Text(ShareStatus status) => status switch
        {
            ShareStatus.Invited => "Invited",
            ShareStatus.Active => "Sharing",
            ShareStatus.Revoked => "Stopped",
            ShareStatus.Left => "Left",
            _ => status.ToString()
        };

        /// <summary>What a partner never sees, whatever is shared.</summary>
        public static readonly IReadOnlyList<string> NeverShared =
        [
            "Accounts and balances",
            "Entries, their notes and receipts",
            "Income and saving",
            "Payers, payees, debts and people",
            "Lines and goals you have not shared"
        ];

        /// <summary>The address an invite went to, partly hidden: "r***@example.com".</summary>
        public static string Mask(string email)
        {
            var at = email.IndexOf('@');

            if (at <= 0)
                return "***";

            return email[0] + "***" + email[at..];
        }
    }
}
