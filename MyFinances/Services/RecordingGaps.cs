using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;

namespace MyFinances.Services
{
    /// <summary>
    /// Gaps in recording, so projections built on missing entries are seen
    /// for what they are. The watch list's "nothing recorded" rule and the
    /// unrecorded-days strip near projections both read from here.
    /// </summary>
    public static class RecordingGaps
    {
        /// <summary>
        /// The last day something was recorded: the latest entry date, or the
        /// day the latest entry was made if that is later. Null with no entries.
        /// </summary>
        public static async Task<DateOnly?> LastRecordedAsync(ApplicationDbContext context, DateOnly today)
        {
            var entries = context.Transactions.AsNoTracking().Where(t => t.Date <= today);

            if (!await entries.AnyAsync())
                return null;

            var lastDate = await entries.MaxAsync(t => t.Date);
            var lastMade = DateOnly.FromDateTime(Clock.ToLocal(await entries.MaxAsync(t => t.CreatedAt)));

            return lastMade > lastDate ? lastMade : lastDate;
        }

        /// <summary>
        /// The days from <paramref name="from"/> to <paramref name="to"/>
        /// (never past today, never before the ledger start date) with no
        /// entry dated on them. Null when the span has not begun.
        /// </summary>
        public static async Task<UnrecordedDays?> UnrecordedAsync(ApplicationDbContext context, DateOnly from, DateOnly to, DateOnly today)
        {
            var start = (await context.UserSettings.AsNoTracking().Select(s => s.LedgerStartDate).FirstOrDefaultAsync()) is { } ledgerStart && ledgerStart > from
                ? ledgerStart
                : from;
            var end = to < today ? to : today;

            if (end < start)
                return null;

            var recorded = (await context.Transactions.AsNoTracking()
                .Where(t => t.Date >= start && t.Date <= end)
                .Select(t => t.Date)
                .Distinct()
                .ToListAsync()).ToHashSet();

            var missing = new List<DateOnly>();

            for (var d = start; d <= end; d = d.AddDays(1))
                if (!recorded.Contains(d))
                    missing.Add(d);

            var days = end.DayNumber - start.DayNumber + 1;
            var text = missing.Count == 0
                ? null
                : missing.Count == 1
                    ? $"1 day this cycle has no entries ({missing[0]:d MMM}), so the figures may be incomplete."
                    : $"{missing.Count} of {days} days this cycle have no entries, so the figures may be incomplete.";

            return new UnrecordedDays(missing.Count, days, start, end, missing, text);
        }
    }
}
