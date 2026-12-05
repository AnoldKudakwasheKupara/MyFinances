using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Household sharing, the owner's side (Settings › Sharing): invite a
    /// partner by email, stop a share, and choose what is shared, line by
    /// line and goal by goal. Everything here reads and writes the signed-in
    /// person's own rows through the usual query filters. Nothing is shared
    /// until the owner shares it. The partner's side, which reads the
    /// owner's records, is <see cref="SharedHouseholdService"/> alone.
    /// </summary>
    public class SharingService
    {
        private readonly ApplicationDbContext _context;
        private readonly CurrentUser _currentUser;
        private readonly UserPreferences _preferences;
        private readonly EmailService _email;
        private readonly PlanService _plans;
        private readonly SharedHouseholdService _shared;

        public SharingService(
            ApplicationDbContext context,
            CurrentUser currentUser,
            UserPreferences preferences,
            EmailService email,
            PlanService plans,
            SharedHouseholdService shared)
        {
            _context = context;
            _currentUser = currentUser;
            _preferences = preferences;
            _email = email;
            _plans = plans;
            _shared = shared;
        }

        /// <summary>The invite token's SHA-256, as lower-case hex: the only form it is kept in.</summary>
        public static string Hash(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim()))).ToLowerInvariant();

        /// <summary>A new token: 32 random bytes, safe in a link.</summary>
        public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        /// <summary>The accept page on the website, with the token.</summary>
        public static string LinkFor(string siteRoot, string token) =>
            $"{siteRoot.TrimEnd('/')}/Sharing/Accept?token={Uri.EscapeDataString(token)}";

        /// <summary>Settings › Sharing: the shares, what is shared, and the households shared with me.</summary>
        public async Task<SharingResponse> OverviewAsync(DateOnly today)
        {
            var shares = await ListAsync();
            var (lines, goals) = await ShareablesAsync(today);
            var settings = await _preferences.GetAsync();
            var active = shares.Where(s => s.Status == ShareStatus.Active).ToList();
            var invited = shares.Where(s => s.Status == ShareStatus.Invited && !s.InviteExpired).ToList();

            var statement = active.Count > 0
                ? $"{Names(active.Select(s => s.PartnerName ?? s.InviteEmail))} can see what is listed below as shared, and nothing else. They see the same figures you do."
                : invited.Count > 0
                    ? "Once your invite is accepted, they will see what is listed below as shared, and nothing else."
                    : "Nothing is shared. Invite someone with their email, then choose the lines and goals they can see.";

            return new SharingResponse(
                shares,
                lines,
                goals,
                settings.ShareHabitLimits,
                statement,
                SharedList(lines, goals, settings.ShareHabitLimits),
                Sharing.NeverShared,
                await _shared.SharedWithMeAsync(),
                _email.IsEnabled);
        }

        /// <summary>The owner's shares, newest first, with the partner's name once accepted.</summary>
        public async Task<List<ShareResponse>> ListAsync()
        {
            var shares = await _context.HouseholdShares
                .AsNoTracking()
                .Include(s => s.Member)
                .OrderByDescending(s => s.CreatedAt)
                .ToListAsync();

            var ids = shares.Where(s => s.PartnerUserId != null).Select(s => s.PartnerUserId!.Value).Distinct().ToList();
            var partners = await _context.Users
                .AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.FullName, u.Email })
                .ToDictionaryAsync(u => u.Id);

            return shares
                .Select(s =>
                {
                    var partner = s.PartnerUserId is { } p ? partners.GetValueOrDefault(p) : null;
                    return Map(s, partner == null ? null : string.IsNullOrWhiteSpace(partner.FullName) ? partner.Email : partner.FullName, partner?.Email);
                })
                .ToList();
        }

        private static ShareResponse Map(HouseholdShare s, string? partnerName, string? partnerEmail) => new(
            s.Id,
            s.InviteEmail,
            s.Status,
            partnerName,
            partnerEmail,
            s.MemberId,
            s.Member?.Name,
            s.CreatedAt,
            s.AcceptedAt,
            s.EndedAt,
            s.Status == ShareStatus.Invited ? s.TokenExpiresAt : null,
            s.Status == ShareStatus.Invited && (s.TokenExpiresAt == null || s.TokenExpiresAt <= DateTime.UtcNow));

        /// <summary>
        /// Invites a partner: a one-time link that works for seven days,
        /// emailed when email is set up. The link is handed back once, so the
        /// owner can send it themselves; only its hash is kept.
        /// </summary>
        public async Task<(ServiceResult Result, ShareInviteResponse? Invite)> InviteAsync(ShareInviteRequest request, string siteRoot)
        {
            var email = (request.Email ?? string.Empty).Trim();

            if (email.Length == 0)
                return (ServiceResult.Refused("Enter the email address of the person to invite."), null);

            if (email.Length > Sharing.MaxEmail || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
                return (ServiceResult.Refused("That does not look like an email address."), null);

            var userId = _currentUser.RequiredUserId;
            var me = await _context.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.FullName, u.Email }).FirstAsync();

            if (string.Equals(me.Email, email, StringComparison.OrdinalIgnoreCase))
                return (ServiceResult.Refused("That is your own address. Invite the other person with theirs."), null);

            var now = DateTime.UtcNow;
            var open = await _context.HouseholdShares
                .Where(s => s.Status == ShareStatus.Active || (s.Status == ShareStatus.Invited && s.TokenExpiresAt > now))
                .ToListAsync();

            if (open.Any(s => string.Equals(s.InviteEmail, email, StringComparison.OrdinalIgnoreCase)))
                return (ServiceResult.Refused("That address already has an invite or a share. Stop it first to send a new one."), null);

            if (open.Count >= Sharing.MaxOpen)
                return (ServiceResult.Refused($"You can share with up to {Sharing.MaxOpen} people at a time. Stop a share to invite someone else."), null);

            HouseholdMember? member = null;

            if (request.MemberId is { } memberId)
            {
                member = await _context.HouseholdMembers.FirstOrDefaultAsync(m => m.Id == memberId);

                if (member == null)
                    return (ServiceResult.Refused("Pick someone in your household, or no one."), null);
            }

            var token = NewToken();
            var share = new HouseholdShare
            {
                InviteEmail = email,
                TokenHash = Hash(token),
                TokenExpiresAt = now.AddDays(Sharing.InviteDays),
                Status = ShareStatus.Invited,
                MemberId = member?.Id
            };

            _context.HouseholdShares.Add(share);
            await _context.SaveChangesAsync();

            var owner = string.IsNullOrWhiteSpace(me.FullName) ? me.Email ?? "Someone" : me.FullName;
            var link = LinkFor(siteRoot, token);

            var sent = await _email.SendAsync(new OutgoingEmail(
                email,
                null,
                $"{owner} shared their household plan with you",
                $"{owner} invited you to see their household plan on MyFinances: the lines and goals they chose to share, read-only. " +
                $"Sign in with your own MyFinances account, or make one with this address, then accept. The link works once, for {Sharing.InviteDays} days. " +
                "If you did not expect this, you can ignore it.",
                link,
                "See the invite"));

            share.Member = member;

            return (ServiceResult.Ok(sent ? $"Invite sent to {email}." : $"Invite made for {email}. Send them the link."),
                new ShareInviteResponse(Map(share, null, null), link, sent));
        }

        /// <summary>Stops a share or an invite at once. The partner sees nothing more.</summary>
        public async Task<ServiceResult> RevokeAsync(int id)
        {
            var share = await _context.HouseholdShares.FirstOrDefaultAsync(s => s.Id == id);

            if (share == null)
                return ServiceResult.Missing();

            if (share.Status is ShareStatus.Revoked or ShareStatus.Left)
                return ServiceResult.Ok("This share had already ended.");

            share.Status = ShareStatus.Revoked;
            share.EndedAt = DateTime.UtcNow;
            share.TokenHash = null;
            share.TokenExpiresAt = null;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok("Sharing stopped. Nothing of yours is shown to them any more.");
        }

        /// <summary>
        /// Shares a plan line, or keeps it private, from the running plan on
        /// (the same line in later versions too). A personal allowance can be
        /// kept as one total: the partner sees the total, never what it went on.
        /// </summary>
        public async Task<ServiceResult> SetLineAsync(int lineId, ShareLineRequest request)
        {
            var line = await _context.PlanLines.Include(l => l.Counterparty).Include(l => l.Plan).FirstOrDefaultAsync(l => l.Id == lineId);

            if (line == null || PlanMath.IsSubLine(line))
                return ServiceResult.Missing();

            if (request.PrivateAllowance && !IsAllowance(line))
                return ServiceResult.Refused("Only a personal allowance (a line for one person in the household) can be shown as one total.");

            var key = PlanMath.Key(line);
            var from = line.Plan!.EffectiveFrom;
            var same = (await _context.PlanLines
                    .Include(l => l.Counterparty)
                    .Where(l => l.ParentId == null && l.Plan!.EffectiveFrom >= from)
                    .ToListAsync())
                .Where(l => PlanMath.Key(l) == key)
                .ToList();

            foreach (var l in same)
            {
                l.Visibility = request.Shared ? ShareVisibility.Shared : ShareVisibility.Private;
                l.IsPrivateAllowance = request.PrivateAllowance && IsAllowance(l);
            }

            await _context.SaveChangesAsync();

            var name = PlanMath.Name(line);

            return ServiceResult.Ok(!request.Shared ? $"{name} is private."
                : request.PrivateAllowance ? $"{name} is shared as one total."
                : $"{name} is shared.");
        }

        /// <summary>Shares a goal and its progress, or keeps it private.</summary>
        public async Task<ServiceResult> SetGoalAsync(int goalId, bool shared)
        {
            var goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == goalId);

            if (goal == null)
                return ServiceResult.Missing();

            goal.Visibility = shared ? ShareVisibility.Shared : ShareVisibility.Private;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok(shared ? $"{goal.Name} is shared." : $"{goal.Name} is private.");
        }

        /// <summary>Shares the habit limits and this month's spending against them, or stops.</summary>
        public async Task<ServiceResult> SetHabitsAsync(bool shared)
        {
            var settings = await _context.UserSettings.FirstOrDefaultAsync();

            if (settings == null)
                return ServiceResult.Missing();

            settings.ShareHabitLimits = shared;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok(shared ? "Habit limits are shared." : "Habit limits are private.");
        }

        /// <summary>A line for one person and nothing narrower: a personal allowance.</summary>
        public static bool IsAllowance(PlanLine line) =>
            line.MemberId != null && line.CategoryId == null && line.Group == null && !PlanMath.IsSubLine(line);

        /// <summary>The running plan's main lines and every goal, each with whether it is shared.</summary>
        private async Task<(List<ShareableLine> Lines, List<ShareableGoal> Goals)> ShareablesAsync(DateOnly today)
        {
            var versions = await _plans.VersionsAsync();
            var plan = PlanMath.CycleOf(versions, today).Plan ?? versions.LastOrDefault();

            var lines = plan == null
                ? []
                : plan.Lines
                    .Where(l => !PlanMath.IsSubLine(l))
                    .OrderBy(l => l.SortOrder)
                    .Select(l => new ShareableLine(l.Id, PlanMath.Name(l), PlanMath.Icon(l), l.Member?.Name, l.Visibility, l.IsPrivateAllowance, IsAllowance(l)))
                    .ToList();

            var goals = await _context.SavingsGoals
                .AsNoTracking()
                .OrderBy(g => g.Order)
                .ThenBy(g => g.Id)
                .Select(g => new ShareableGoal(g.Id, g.Name, g.Icon, g.Status, g.Visibility))
                .ToListAsync();

            return (lines, goals);
        }

        /// <summary>What a partner sees, in words, for both sides.</summary>
        public static List<string> SharedList(IReadOnlyList<ShareableLine> lines, IReadOnlyList<ShareableGoal> goals, bool habits)
        {
            var shared = new List<string>();
            var sharedLines = lines.Where(l => l.Visibility == ShareVisibility.Shared).ToList();
            var sharedGoals = goals.Where(g => g.Visibility == ShareVisibility.Shared).ToList();

            if (sharedLines.Count > 0)
            {
                shared.Add($"Plan lines, with planned, spent, left and where the money went: {string.Join(", ", sharedLines.Select(l => l.Name))}");
                shared.Add("Spending on those lines by each person in the household");
            }

            var totals = sharedLines.Where(l => l.PrivateAllowance).ToList();

            if (totals.Count > 0)
                shared.Add($"Shown as one total only, never what it went on: {string.Join(", ", totals.Select(l => l.Name))}");

            if (sharedGoals.Count > 0)
                shared.Add($"Goals and how far each has come: {string.Join(", ", sharedGoals.Select(g => g.Name))}");

            if (habits)
                shared.Add("Habit limits, and this month's spending against them");

            if (shared.Count == 0)
                shared.Add("Nothing yet: no line or goal is shared");

            return shared;
        }

        private static string Names(IEnumerable<string> names)
        {
            var list = names.Distinct().ToList();

            return list.Count <= 1 ? list.FirstOrDefault() ?? "They" : string.Join(", ", list[..^1]) + " and " + list[^1];
        }
    }
}
