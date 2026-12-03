using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Exchange rates ----------

    /// <summary>1 FromCurrency = Rate ToCurrency from EffectiveDate until the next rate for the pair.</summary>
    public record ExchangeRateResponse(
        int Id,
        Currency FromCurrency,
        Currency ToCurrency,
        decimal Rate,
        decimal Inverse,
        DateOnly EffectiveDate);

    /// <summary>
    /// The rates, newest first, with the website's two warnings: how many
    /// transactions have no rate on their date, and which currencies
    /// money is held in that cannot reach the reporting currency today.
    /// </summary>
    public record ExchangeRatesResponse(
        Currency ReportingCurrency,
        IReadOnlyList<ExchangeRateResponse> Rates,
        int Unconverted,
        IReadOnlyList<Currency> MissingToday);

    /// <summary>
    /// What saving a rate did. Converted is how many transactions that
    /// had no rate are now converted; earlier conversions never change.
    /// </summary>
    public record ExchangeRateSavedResponse(ExchangeRateResponse Rate, int Converted, string Message);

    public class ExchangeRateRequest
    {
        public Currency FromCurrency { get; set; } = Currency.USD;

        public Currency ToCurrency { get; set; } = Currency.ZWG;

        public decimal Rate { get; set; }

        /// <summary>Today when left out.</summary>
        public DateOnly EffectiveDate { get; set; }
    }
}
