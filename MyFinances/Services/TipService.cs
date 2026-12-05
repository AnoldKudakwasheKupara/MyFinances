using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Tips (4.20): at most one a week on Home and the phone, each with its
    /// reason in the person's own numbers and one action. A tip waits for
    /// enough data (three entries and about a month). "Not now" hides its
    /// kind for a month; "Don't show this kind" mutes it. General guidance,
    /// never a product and never personal financial advice.
    /// </summary>
    public class TipService
    {
        private readonly ApplicationDbContext _context;
        private readonly SavingsService _savings;
        private readonly UserPreferences _preferences;

        public TipService(ApplicationDbContext context, SavingsService savings, UserPreferences preferences)
        {
            _context = context;
            _savings = savings;
            _preferences = preferences;
        }

        /// <summary>
        /// The tip for this week, or none. A tip shown in the last seven days
        /// stays until it is snoozed or muted (then none until the week is
        /// over); after that, the first kind that applies, in a set order.
        /// </summary>
        public async Task<TipResponse?> CurrentAsync(DateOnly today, DateTime? now = null)
        {
            var settings = await _preferences.GetAsync();

            if (!settings.TipsEnabled || !await EnoughDataAsync(today))
                return null;

            var at = now ?? DateTime.UtcNow;
            var tips = await _context.Tips.ToListAsync();
            var latest = tips.Where(t => t.ShownAt != null).OrderByDescending(t => t.ShownAt).FirstOrDefault();

            if (latest != null && at - latest.ShownAt!.Value < TimeSpan.FromDays(Tips.EveryDays))
                return Active(latest, today) ? await BuildAsync(latest.Kind, today) : null;

            foreach (var kind in Tips.Kinds)
            {
                var stored = tips.FirstOrDefault(t => t.Kind == kind);

                if (stored != null && !Active(stored, today))
                    continue;

                var tip = await BuildAsync(kind, today);

                if (tip == null)
                    continue;

                if (stored == null)
                {
                    stored = new Tip { Kind = kind };
                    _context.Tips.Add(stored);
                }

                stored.ShownAt = at;
                await _context.SaveChangesAsync();

                return tip;
            }

            return null;
        }

        private static bool Active(Tip tip, DateOnly today) =>
            !tip.IsMuted && (tip.SnoozedUntil == null || tip.SnoozedUntil <= today);

        /// <summary>Three entries, the first about a month ago.</summary>
        public async Task<bool> EnoughDataAsync(DateOnly today)
        {
            var entries = _context.Transactions.AsNoTracking().Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.Expense);

            if (await entries.CountAsync() < Tips.MinEntries)
                return false;

            var first = await entries.MinAsync(t => t.Date);

            return today.DayNumber - first.DayNumber >= Tips.MinDays;
        }

        /// <summary>"Not now": this kind stays away for a month.</summary>
        public async Task<ServiceResult> SnoozeAsync(string kind, DateOnly today)
        {
            var tip = await FindAsync(kind);

            if (tip == null)
                return ServiceResult.Missing();

            tip.SnoozedUntil = today.AddDays(Tips.SnoozeDays);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"Hidden until {tip.SnoozedUntil:d MMM}.");
        }

        /// <summary>"Don't show this kind": muted until turned on again in Settings.</summary>
        public async Task<ServiceResult> MuteAsync(string kind, bool muted = true)
        {
            var tip = await FindAsync(kind);

            if (tip == null)
                return ServiceResult.Missing();

            tip.IsMuted = muted;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok(muted ? $"Tips about {Tips.Name(kind).ToLowerInvariant()} will not show again." : "Shown again.");
        }

        /// <summary>The kinds the person muted, for Settings.</summary>
        public async Task<List<string>> MutedAsync() =>
            await _context.Tips.AsNoTracking().Where(t => t.IsMuted).Select(t => t.Kind).ToListAsync();

        private async Task<Tip?> FindAsync(string kind)
        {
            var known = Tips.Kinds.FirstOrDefault(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));

            if (known == null)
                return null;

            var tip = await _context.Tips.FirstOrDefaultAsync(t => t.Kind == known);

            if (tip == null)
            {
                tip = new Tip { Kind = known };
                _context.Tips.Add(tip);
            }

            return tip;
        }

        /// <summary>The tip of a kind, worded from the person's own numbers, or null when it does not apply.</summary>
        public async Task<TipResponse?> BuildAsync(string kind, DateOnly today)
        {
            var s = await _savings.SummaryAsync(today);
            var c = s.Currency;
            string M(decimal v) => Money.Format(v, c);
            var first = s.Goals.Where(g => g.Status == GoalStatus.Active && g.Kind != GoalKind.SinkingFund && g.Remaining > 0).OrderBy(g => g.Order).FirstOrDefault();
            var situation = s.Advice?.Situation ?? Tips.Situation(IncomeKind.Job);

            TipResponse Tip(string title, string reason, string action, TipAction what, string link) =>
                new(kind, title, reason, action, what, link, Tips.Guidance);

            switch (kind)
            {
                case Tips.Windfall when s.Extra is { Available: > 0 } extra:
                {
                    var goalPart = extra.Suggested?.FirstOrDefault(p => p.GoalId != null);

                    return Tip("A strong month",
                        $"You took in {M(extra.Available)} more than your plan expected this cycle. " +
                        (goalPart != null ? $"Put {M(goalPart.Amount)} of it toward {goalPart.Name}, and some in the buffer?" : "Put some of it in the buffer before it gets spent?"),
                        "Split the extra", TipAction.Split, "/Goals#split");
                }

                case Tips.EmergencyFund when s.Emergency.GoalId == null && s.Emergency.Essentials > 0:
                    return Tip("An emergency fund",
                        $"There is no emergency fund yet. {s.Emergency.CoverMonths} months of your planned essentials is about {M(s.Emergency.SuggestedTarget)}. " +
                        $"For {situation.Name.ToLowerInvariant()} a common aim is {situation.EmergencyFund}.",
                        "Start an emergency fund", TipAction.EmergencyFund, "/Goals/Create?kind=Emergency");

                case Tips.PayYourselfFirst when situation.Kind is IncomeKind.Job or IncomeKind.Benefit
                                               && s.Transfers.Count == 0 && first != null && s.ForGoals is { } forGoals && forGoals > 0:
                {
                    var payDay = (await _savings.MainIncomeAsync(today))?.PayDay ?? 1;

                    return Tip("Pay yourself first",
                        $"Your pay lands around the {Ordinal(payDay)}. Moving {M(forGoals)} to {first.Name} that day means it is saved before it can be spent.",
                        "Move on payday", TipAction.Payday, $"/Goals/Details/{first.Id}");
                }

                case Tips.StartingRate when s.Advice is { Rate: { } rate, Situation.StartPercent: { } start } advice && rate < start:
                    return Tip("A starting rate for saving",
                        $"You saved {rate:0.#}% of what came in {(advice.RateLabel.EndsWith("year") ? "this year" : "this cycle")}. " +
                        $"A common starting point for {situation.Name.ToLowerInvariant()} is {situation.Start}" +
                        (advice.StartAmount is { } amount ? $", about {M(amount)} a month." : "."),
                        "See what saving more does", TipAction.WhatIf, "/Goals#what-if");

                case Tips.Jar when situation.Kind is IncomeKind.Allowance or IncomeKind.Support && first == null:
                    return Tip("Start a jar",
                        situation.Kind == IncomeKind.Allowance
                            ? "Save 2 of every 10 you get. A goal you can reach soon, like something for next month, makes it easier to keep going."
                            : "A small regular amount matters more than its size. A goal you can reach soon makes it easier to keep going.",
                        "Start a goal", TipAction.Savings, "/Goals/Create");
            }

            return null;
        }

        private static string Ordinal(int day) => day + (day % 100 is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
    }
}
