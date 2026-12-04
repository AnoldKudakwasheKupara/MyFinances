using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services.Reporting;

namespace MyFinances.Services
{
    /// <summary>
    /// Habit spending: the categories marked as habits, this month
    /// against their limits and the total so far this year, worked out
    /// once for the website, the app and the reports. The words describe
    /// spending, never people.
    /// </summary>
    public class HabitService
    {
        private readonly ApplicationDbContext _context;
        private readonly Analytics _analytics;
        private readonly UserPreferences _preferences;

        public HabitService(ApplicationDbContext context, Analytics analytics, UserPreferences preferences)
        {
            _context = context;
            _analytics = analytics;
            _preferences = preferences;
        }

        /// <summary>The habit categories, by name; inactive ones too, so past spending still counts.</summary>
        public Task<List<Category>> HabitsAsync() =>
            _context.Categories
                .AsNoTracking()
                .Where(c => c.Kind == CategoryKind.Expense && c.IsHabit)
                .OrderBy(c => c.Name)
                .ToListAsync();

        /// <summary>Each habit in the calendar month of <paramref name="today"/>, with the calendar year so far.</summary>
        public async Task<List<HabitResponse>> ThisMonthAsync(DateOnly today)
        {
            var habits = await HabitsAsync();

            if (habits.Count == 0)
                return new List<HabitResponse>();

            var currency = (await _preferences.GetAsync()).ReportingCurrency;
            var month = Periods.Month(today);
            var year = new DateRange(new DateOnly(today.Year, 1, 1), month.End);
            var flows = await _analytics.FlowsAsync(year);
            var spending = flows.Of(TransactionType.Expense).ToList();

            return habits
                .Where(h => h.IsActive || spending.Any(f => f.CategoryId == h.Id))
                .Select(h =>
                {
                    var mine = spending.Where(f => f.CategoryId == h.Id).ToList();
                    var thisMonth = mine.Where(f => month.Contains(f.Date)).ToList();
                    var amount = thisMonth.Sum(f => f.Amount);
                    var yearToDate = mine.Sum(f => f.Amount);

                    var byMember = thisMonth
                        .GroupBy(f => f.SpenderId)
                        .Select(g => new HabitMemberAmount(g.Key, g.Key == null ? Household.NotRecorded : g.First().Spender ?? Household.NotRecorded, g.Sum(f => f.Amount)))
                        .OrderBy(m => m.MemberId == null)
                        .ThenByDescending(m => m.Amount)
                        .ToList();

                    return new HabitResponse(
                        h.Id,
                        h.Name,
                        h.Icon,
                        h.MonthlyLimit,
                        amount,
                        yearToDate,
                        currency,
                        Sentence(h.Name, amount, h.MonthlyLimit, yearToDate, currency),
                        byMember);
                })
                .ToList();
        }

        /// <summary>
        /// "Alcohol came to $90.00 this month against a limit of $40.00.
        /// So far this year it has come to $410.00." Facts about the
        /// spending, in the wording guide's words.
        /// </summary>
        public static string Sentence(string name, decimal month, decimal? limit, decimal yearToDate, Currency currency)
        {
            var first = limit == null
                ? $"{name} came to {Money.Format(month, currency)} this month."
                : $"{name} came to {Money.Format(month, currency)} this month against a limit of {Money.Format(limit.Value, currency)}.";

            return $"{first} So far this year it has come to {Money.Format(yearToDate, currency)}.";
        }
    }
}
