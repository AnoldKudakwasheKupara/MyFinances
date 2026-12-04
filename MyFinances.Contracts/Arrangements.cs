using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Contracts
{
    // ---------- Standing arrangements ----------

    /// <summary>
    /// What has gone to someone in one period of their arrangement, in
    /// the arrangement's currency. Inside is what the arrangement covers;
    /// Outside is the rest (beyond the agreed amount, or marked as
    /// outside the usual arrangement). Left is what can still go inside
    /// it this period: for case by case, the most for one request.
    /// </summary>
    public record ArrangementPeriodResponse(
        DateOnly Start,
        DateOnly End,
        string Label,
        decimal Agreed,
        decimal Paid,
        decimal Inside,
        decimal Outside,
        decimal Left);

    /// <summary>
    /// A standing arrangement with a payee: an agreed amount, how often,
    /// and a short note. ThisPeriod is today's period; the year figures
    /// are the calendar year so far. MissingRates counts payments in
    /// another currency with no rate for their date, left out.
    /// </summary>
    public record ArrangementResponse(
        int CounterpartyId,
        decimal Amount,
        Currency Currency,
        ArrangementFrequency Frequency,
        string? Note,
        string Summary,
        ArrangementPeriodResponse ThisPeriod,
        decimal InsideThisYear,
        decimal OutsideThisYear,
        int MissingRates);

    /// <summary>A new arrangement with a payee, or the new state of theirs.</summary>
    public class ArrangementRequest
    {
        public decimal Amount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        public ArrangementFrequency Frequency { get; set; } = ArrangementFrequency.Monthly;

        public string? Note { get; set; }
    }

    /// <summary>Words and periods for arrangements, the same on the phone and the website.</summary>
    public static class Arrangements
    {
        public const int MaxNote = 200;

        public const string OutsideLabel = "Outside the usual arrangement";

        public static readonly IReadOnlyList<ArrangementFrequency> All = Enum.GetValues<ArrangementFrequency>();

        public static string Text(ArrangementFrequency frequency) => frequency switch
        {
            ArrangementFrequency.PerTerm => "Per term",
            ArrangementFrequency.Yearly => "Yearly",
            ArrangementFrequency.CaseByCase => "Case by case, from the buffer",
            _ => "Monthly"
        };

        /// <summary>"$100.00 a month", "Up to $50.00 a request, case by case".</summary>
        public static string Describe(decimal amount, Currency currency, ArrangementFrequency frequency)
        {
            var m = Money.Format(amount, currency);

            return frequency switch
            {
                ArrangementFrequency.PerTerm => $"{m} a term",
                ArrangementFrequency.Yearly => $"{m} a year",
                ArrangementFrequency.CaseByCase => $"Up to {m} a request, case by case from the buffer",
                _ => $"{m} a month"
            };
        }

        /// <summary>A term is a third of the calendar year: January to April, May to August, September to December.</summary>
        public static (DateOnly Start, DateOnly End) Term(DateOnly date)
        {
            var first = (date.Month - 1) / 4 * 4 + 1;
            var start = new DateOnly(date.Year, first, 1);

            return (start, start.AddMonths(4).AddDays(-1));
        }

        public static string TermLabel(DateOnly start) => start.Month switch
        {
            1 => $"January to April {start.Year}",
            5 => $"May to August {start.Year}",
            _ => $"September to December {start.Year}"
        };
    }
}
