using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Household sharing, the partner's side: accepting an invite, leaving,
    /// and the shared household view.
    ///
    /// This is the one place that reads another person's records. The
    /// global query filters stay as they are for everything else; here,
    /// and only here, queries use IgnoreQueryFilters, and every one of
    /// them names the owner explicitly (UserId == ownerId) and, for lines
    /// and goals, the Shared visibility. The owner is only ever found
    /// from an Active share whose partner is the signed-in person, so with
    /// no such share (never accepted, stopped, left) nothing is read. The
    /// view returns shared figures only, as their own records: no ids, no
    /// accounts, entries, notes, income or anything kept private.
    ///
    /// The share row belongs to the owner, so the partner's accept and
    /// leave are single narrow updates (ExecuteUpdate) on that one row,
    /// conditioned on its current state; they never go through a general
    /// save, which would refuse to touch another person's row.
    /// </summary>
    public class SharedHouseholdService
    {
        private readonly ApplicationDbContext _context;
        private readonly CurrentUser _currentUser;

        public SharedHouseholdService(ApplicationDbContext context, CurrentUser currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        /// <summary>Every share row, whoever owns it. Only used with an explicit condition on the row.</summary>
        private IQueryable<HouseholdShare> AllShares() => _context.HouseholdShares.IgnoreQueryFilters();

        /// <summary>The households shared with the signed-in person, active ones only.</summary>
        public async Task<List<SharedWithMe>> SharedWithMeAsync()
        {
            var me = _currentUser.RequiredUserId;

            var rows = await AllShares()
                .AsNoTracking()
                .Where(s => s.PartnerUserId == me && s.Status == ShareStatus.Active)
                .OrderBy(s => s.AcceptedAt)
                .Select(s => new { s.Id, s.UserId, s.AcceptedAt, s.CreatedAt })
                .ToListAsync();

            var owners = await OwnerNamesAsync(rows.Select(r => r.UserId));

            return rows.Select(r => new SharedWithMe(r.Id, owners.GetValueOrDefault(r.UserId, "Someone"), r.AcceptedAt ?? r.CreatedAt)).ToList();
        }

        private async Task<Dictionary<int, string>> OwnerNamesAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();

            return (await _context.Users.AsNoTracking()
                    .Where(u => list.Contains(u.Id))
                    .Select(u => new { u.Id, u.FullName, u.Email })
                    .ToListAsync())
                .ToDictionary(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "Someone" : u.FullName);
        }

        /// <summary>The token from a link or on its own.</summary>
        public static string TokenOf(string? tokenOrLink)
        {
            var text = (tokenOrLink ?? string.Empty).Trim();
            var at = text.IndexOf("token=", StringComparison.OrdinalIgnoreCase);

            if (at >= 0)
            {
                text = text[(at + "token=".Length)..];
                var end = text.IndexOfAny(['&', '#']);

                if (end >= 0)
                    text = text[..end];

                text = Uri.UnescapeDataString(text);
            }

            return text.Trim();
        }

        /// <summary>What the accept page shows: whose household, and whether the link can still be used.</summary>
        public async Task<ShareInvitePreview> PreviewAsync(string? tokenOrLink)
        {
            var (share, problem) = await FindInviteAsync(tokenOrLink);

            if (share == null)
                return new ShareInvitePreview(false, null, null, problem);

            var owner = (await OwnerNamesAsync([share.UserId])).GetValueOrDefault(share.UserId, "Someone");

            return new ShareInvitePreview(problem == null, owner, Sharing.Mask(share.InviteEmail), problem);
        }

        /// <summary>
        /// Accepts an invite for the signed-in person. The link works once,
        /// for seven days, for the account with the address it was sent to.
        /// </summary>
        public async Task<(ServiceResult Result, SharedWithMe? Share)> AcceptAsync(string? tokenOrLink)
        {
            var (share, problem) = await FindInviteAsync(tokenOrLink);

            if (share == null || problem != null)
                return (ServiceResult.Refused(problem ?? "This invite link does not work."), null);

            var me = _currentUser.RequiredUserId;
            var hash = share.TokenHash!;
            var now = DateTime.UtcNow;

            // One narrow update, only while the row is still this unused invite:
            // a second use of the link, or one racing this, changes nothing.
            var changed = await AllShares()
                .Where(s => s.Id == share.Id && s.TokenHash == hash && s.Status == ShareStatus.Invited && s.TokenExpiresAt > now)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.PartnerUserId, me)
                    .SetProperty(s => s.Status, ShareStatus.Active)
                    .SetProperty(s => s.AcceptedAt, now)
                    .SetProperty(s => s.TokenHash, (string?)null)
                    .SetProperty(s => s.TokenExpiresAt, (DateTime?)null)
                    .SetProperty(s => s.UpdatedAt, now));

            if (changed == 0)
                return (ServiceResult.Refused("This invite link has already been used."), null);

            var owner = (await OwnerNamesAsync([share.UserId])).GetValueOrDefault(share.UserId, "Someone");

            return (ServiceResult.Ok($"You can now see what {owner} shares."), new SharedWithMe(share.Id, owner, now));
        }

        /// <summary>The unused invite a token belongs to, and why it cannot be accepted by me, if it cannot.</summary>
        private async Task<(HouseholdShare? Share, string? Problem)> FindInviteAsync(string? tokenOrLink)
        {
            var token = TokenOf(tokenOrLink);

            if (token.Length == 0)
                return (null, "Paste the whole invite link, or the code from it.");

            var hash = SharingService.Hash(token);
            var share = await AllShares().AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == hash);

            if (share == null || share.Status != ShareStatus.Invited)
                return (null, "This invite link does not work. It may have been used already or stopped. Ask for a new one.");

            if (share.TokenExpiresAt == null || share.TokenExpiresAt <= DateTime.UtcNow)
                return (share, "This invite link has expired. Ask for a new one.");

            var me = _currentUser.RequiredUserId;

            if (share.UserId == me)
                return (share, "This is your own invite. The person you invited accepts it with their own account.");

            var myEmail = await _context.Users.AsNoTracking().Where(u => u.Id == me).Select(u => u.Email).FirstOrDefaultAsync();

            if (!string.Equals(myEmail, share.InviteEmail, StringComparison.OrdinalIgnoreCase))
                return (share, $"This invite was sent to {Sharing.Mask(share.InviteEmail)}. Sign in with the account that uses that address to accept it.");

            var already = await AllShares().AnyAsync(s => s.UserId == share.UserId && s.PartnerUserId == me && s.Status == ShareStatus.Active);

            if (already)
                return (share, "You can already see this household.");

            return (share, null);
        }

        /// <summary>The partner stops seeing a household. The owner sees that they left.</summary>
        public async Task<ServiceResult> LeaveAsync(int shareId)
        {
            var me = _currentUser.RequiredUserId;
            var now = DateTime.UtcNow;

            var changed = await AllShares()
                .Where(s => s.Id == shareId && s.PartnerUserId == me && s.Status == ShareStatus.Active)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.Status, ShareStatus.Left)
                    .SetProperty(s => s.EndedAt, now)
                    .SetProperty(s => s.UpdatedAt, now));

            return changed == 0 ? ServiceResult.Missing() : ServiceResult.Ok("You no longer see this household.");
        }

        /// <summary>
        /// Closing an account: every share it is the partner of ends, and the
        /// link to it goes. (Its own shares go with its records.)
        /// </summary>
        public static Task<int> EndForPartnerAsync(ApplicationDbContext context, int userId)
        {
            var now = DateTime.UtcNow;

            return context.HouseholdShares
                .IgnoreQueryFilters()
                .Where(s => s.PartnerUserId == userId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.Status, s => s.Status == ShareStatus.Active ? ShareStatus.Left : s.Status)
                    .SetProperty(s => s.EndedAt, s => s.EndedAt ?? now)
                    .SetProperty(s => s.PartnerUserId, (int?)null)
                    .SetProperty(s => s.UpdatedAt, now));
        }

        /// <summary>
        /// The shared household view for one share, or null (shown as 404)
        /// unless it is Active and the signed-in person is its partner.
        /// </summary>
        public async Task<SharedHouseholdResponse?> ViewAsync(int shareId, DateOnly today)
        {
            var me = _currentUser.RequiredUserId;

            var share = await AllShares()
                .AsNoTracking()
                .Where(s => s.Id == shareId && s.PartnerUserId == me && s.Status == ShareStatus.Active)
                .Select(s => new { s.Id, s.UserId, s.MemberId, s.AcceptedAt, s.CreatedAt })
                .FirstOrDefaultAsync();

            if (share == null)
                return null;

            var ownerId = share.UserId;
            var owner = (await OwnerNamesAsync([ownerId])).GetValueOrDefault(ownerId, "Someone");

            // The owner's records, each query naming the owner.
            var settings = await _context.UserSettings.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(s => s.UserId == ownerId);
            var reporting = settings?.ReportingCurrency ?? Currency.USD;

            var versions = await _context.Plans
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AsSplitQuery()
                .Where(p => p.UserId == ownerId)
                .Include(p => p.Incomes).ThenInclude(i => i.Source)
                .Include(p => p.Lines).ThenInclude(l => l.Category)
                .Include(p => p.Lines).ThenInclude(l => l.Member)
                .Include(p => p.Lines).ThenInclude(l => l.Counterparty)
                .OrderBy(p => p.EffectiveFrom)
                .ToListAsync();

            var rates = new RateBook(await _context.ExchangeRates.IgnoreQueryFilters().AsNoTracking().Where(r => r.UserId == ownerId).ToListAsync());
            var members = await _context.HouseholdMembers.IgnoreQueryFilters().AsNoTracking().Where(m => m.UserId == ownerId).ToListAsync();
            var cycle = PlanMath.CycleOf(versions, today);
            var plan = cycle.Plan;
            var currency = plan?.Currency ?? reporting;
            var daysLeft = cycle.Contains(today) ? cycle.End.DayNumber - today.DayNumber + 1 : today > cycle.End ? 0 : cycle.Days;

            var lines = new List<SharedLine>();
            var memberRows = new List<SharedMember>();
            var limits = new List<SharedLimit>();

            if (plan != null)
            {
                var shared = plan.Lines
                    .Where(l => l.ParentId == null && l.Visibility == ShareVisibility.Shared)
                    .ToDictionary(l => l.Id);

                if (shared.Count > 0)
                {
                    var adjustments = await _context.PlanAdjustments.IgnoreQueryFilters().AsNoTracking().Where(a => a.UserId == ownerId).ToListAsync();
                    var covers = await PlanService.CoversAsync(_context.Drawdowns.IgnoreQueryFilters().Where(d => d.UserId == ownerId));
                    var ledger = _context.Transactions.IgnoreQueryFilters().Where(t => t.UserId == ownerId);
                    var entries = await PlanService.EntriesAsync(ledger, PlanService.Back(versions, cycle).Start, cycle.End);
                    var month = PlanService.Evaluate(versions, cycle, today, rates, reporting, entries, adjustments, covers).Month;

                    var categoryIds = entries.Where(e => e.CategoryId != null).Select(e => e.CategoryId!.Value).Distinct().ToList();
                    var categoryNames = await _context.Categories
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(c => c.UserId == ownerId && categoryIds.Contains(c.Id))
                        .ToDictionaryAsync(c => c.Id, c => c.Name);

                    // This cycle's spending on the shared lines, each entry on the line it counts on.
                    var spending = entries
                        .Where(e => e.Type == TransactionType.Expense && cycle.Contains(e.Date))
                        .Select(e => (Entry: e, Line: PlanMath.LineFor(plan, e.CategoryId, e.Group, e.SpenderId, e.CounterpartyId, PlanMath.TextOf(e.Description, e.CategoryName)), Amount: PlanMath.Convert(e, currency, rates)))
                        .Where(x => x.Line is { } id && shared.ContainsKey(id) && x.Amount != null)
                        .Select(x => (x.Entry, Line: shared[x.Line!.Value], Amount: x.Amount!.Value))
                        .ToList();

                    foreach (var row in month.Lines.Where(r => r.LineId is { } id && shared.ContainsKey(id)))
                    {
                        var line = shared[row.LineId!.Value];
                        var privateTotal = line.IsPrivateAllowance && SharingService.IsAllowance(line);

                        var byCategory = privateTotal
                            ? []
                            : spending
                                .Where(s => s.Line.Id == line.Id)
                                .GroupBy(s => s.Entry.CategoryId is { } c ? categoryNames.GetValueOrDefault(c, "Uncategorised") : "Uncategorised")
                                .Select(g => new SharedAmount(g.Key, Money.Round(g.Sum(s => s.Amount))))
                                .OrderByDescending(a => a.Amount)
                                .ToList();

                        lines.Add(new SharedLine(
                            row.Name,
                            row.Icon,
                            line.Member?.Name,
                            row.Amount,
                            row.Ceiling,
                            row.Spent,
                            row.Left,
                            row.Status,
                            Plans.Text(row.Status),
                            privateTotal,
                            byCategory));

                        if (line.MemberId != null && line.Member != null)
                        {
                            limits.Add(new SharedLimit(
                                "Personal allowance",
                                row.Name,
                                line.Member.Name,
                                row.Amount,
                                row.Spent,
                                currency,
                                owner,
                                line.CreatedAt,
                                AllowanceSentence(line.Member.Name, row.Amount, row.Spent, currency)));
                        }
                    }

                    // Each person's spending on the shared lines, by line.
                    foreach (var group in spending.GroupBy(s => s.Entry.SpenderId))
                    {
                        var member = group.Key is { } id ? members.FirstOrDefault(m => m.Id == id) : null;

                        memberRows.Add(new SharedMember(
                            member?.Name ?? Household.NotRecorded,
                            member?.Role ?? HouseholdRole.Other,
                            member != null && member.Id == share.MemberId,
                            Money.Round(group.Sum(s => s.Amount)),
                            group
                                .GroupBy(s => s.Line.Id)
                                .Select(g => new SharedAmount(PlanMath.Name(g.First().Line), Money.Round(g.Sum(s => s.Amount))))
                                .OrderByDescending(a => a.Amount)
                                .ToList()));
                    }

                    memberRows = memberRows
                        .OrderBy(m => m.Name == Household.NotRecorded)
                        .ThenBy(m => m.Role != HouseholdRole.AccountHolder)
                        .ThenByDescending(m => m.Spent)
                        .ToList();
                }
            }

            // Shared goals, with what has been put in.
            var goals = await _context.SavingsGoals
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(g => g.UserId == ownerId && g.Visibility == ShareVisibility.Shared)
                .OrderBy(g => g.Order)
                .ThenBy(g => g.Id)
                .ToListAsync();

            var goalIds = goals.Select(g => g.Id).ToList();
            var saved = await _context.GoalContributions
                .IgnoreQueryFilters()
                .Where(c => c.UserId == ownerId && goalIds.Contains(c.GoalId))
                .GroupBy(c => c.GoalId)
                .Select(g => new { g.Key, Total = g.Sum(c => c.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);

            var goalRows = goals
                .Select(g =>
                {
                    var s = saved.GetValueOrDefault(g.Id);
                    var percent = g.TargetAmount <= 0 ? 0 : Math.Min(100, Math.Round(s / g.TargetAmount * 100, 0));

                    return new SharedGoal(g.Name, g.Icon, g.Kind, g.Status, g.TargetAmount, s, percent, g.Currency, g.DueDate);
                })
                .ToList();

            // Habit limits, when the owner shares them: this calendar month against each limit.
            if (settings?.ShareHabitLimits == true)
            {
                var monthStart = new DateOnly(today.Year, today.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);

                var habits = await _context.Categories
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(c => c.UserId == ownerId && c.Kind == CategoryKind.Expense && c.IsHabit && c.MonthlyLimit != null)
                    .OrderBy(c => c.Name)
                    .ToListAsync();

                var habitIds = habits.Select(h => h.Id).ToList();
                var habitSpent = await _context.Transactions
                    .IgnoreQueryFilters()
                    .Where(t => t.UserId == ownerId && t.Type == TransactionType.Expense && t.CategoryId != null && habitIds.Contains(t.CategoryId.Value)
                        && t.Date >= monthStart && t.Date <= monthEnd && t.ReportingCurrency == reporting)
                    .GroupBy(t => t.CategoryId!.Value)
                    .Select(g => new { g.Key, Total = g.Sum(t => t.ReportingAmount ?? 0) })
                    .ToDictionaryAsync(x => x.Key, x => x.Total);

                foreach (var h in habits)
                {
                    var spent = habitSpent.GetValueOrDefault(h.Id);

                    limits.Add(new SharedLimit(
                        "Habit limit",
                        h.Name,
                        null,
                        h.MonthlyLimit!.Value,
                        spent,
                        reporting,
                        owner,
                        h.LimitSetAt ?? h.CreatedAt,
                        $"{h.Name} came to {Money.Format(spent, reporting)} this month against a limit of {Money.Format(h.MonthlyLimit.Value, reporting)}."));
                }
            }

            var sharedList = SharingService.SharedList(
                plan == null ? [] : plan.Lines.Where(l => l.ParentId == null).Select(l => new ShareableLine(0, PlanMath.Name(l), "", null, l.Visibility, l.IsPrivateAllowance && SharingService.IsAllowance(l), false)).ToList(),
                goals.Select(g => new ShareableGoal(0, g.Name, g.Icon, g.Status, g.Visibility)).ToList(),
                settings?.ShareHabitLimits == true);

            return new SharedHouseholdResponse(
                share.Id,
                owner,
                share.AcceptedAt ?? share.CreatedAt,
                plan != null,
                cycle.Start,
                cycle.End,
                daysLeft,
                currency,
                lines.Sum(l => l.Planned),
                lines.Sum(l => l.Spent),
                lines.Sum(l => l.Left),
                lines,
                goalRows,
                memberRows,
                limits,
                $"You see what {owner} chose to share, read-only, and nothing else: not their accounts, entries, notes or income. {owner} can see that you have this view.",
                sharedList);
        }

        /// <summary>The wording guide's sentence for a personal allowance: facts about the spending, never the person.</summary>
        public static string AllowanceSentence(string member, decimal allowance, decimal spent, Currency currency) =>
            spent > allowance
                ? $"Personal spending for {member} was {Money.Format(spent - allowance, currency)} above its agreed allowance this cycle."
                : $"Personal spending for {member} was {Money.Format(spent, currency)} of its agreed allowance of {Money.Format(allowance, currency)} this cycle.";
    }
}
