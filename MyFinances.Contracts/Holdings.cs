using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Assets & liabilities ----------

    /// <summary>
    /// One line of the net worth statement. Source and SourceId say
    /// where it is tracked ("account", "debt" or "holding") so the app
    /// can open it. Converted is null when there is no rate to the
    /// reporting currency: such a line is listed but left out of totals.
    /// </summary>
    public record NetWorthLineResponse(
        string Group,
        string Name,
        Currency Currency,
        decimal Original,
        decimal? Converted,
        bool IsLiability,
        string? Source,
        int? SourceId);

    public record NetWorthGroupResponse(
        string Name,
        bool IsLiability,
        decimal Total,
        IReadOnlyList<NetWorthLineResponse> Lines);

    /// <summary>
    /// What you have less what you owe on a day, in the reporting
    /// currency, grouped as on the website's Assets &amp; liabilities page.
    /// Empty groups are left out.
    /// </summary>
    public record NetWorthResponse(
        DateOnly AsOf,
        Currency Currency,
        decimal Assets,
        decimal Liabilities,
        decimal NetWorth,
        IReadOnlyList<NetWorthGroupResponse> Groups,
        IReadOnlyList<NetWorthLineResponse> Unconverted);

    /// <summary>A house, a car, a store account: anything not tracked as an account or a debt.</summary>
    public record HoldingResponse(
        int Id,
        HoldingKind Kind,
        string Name,
        HoldingCategory Category,
        Currency Currency,
        DateOnly? AcquiredOn,
        string? Notes,
        bool IsClosed,
        decimal? LatestValue,
        DateOnly? ValuedOn,
        decimal? AmountPutIn = null);

    public record ValuationResponse(int Id, DateOnly Date, decimal Value, string? Notes);

    /// <summary>
    /// A holding with its valuation history, newest first, and how much
    /// it has moved since the first valuation (null with only one).
    /// </summary>
    public record HoldingDetailResponse(
        HoldingResponse Holding,
        IReadOnlyList<ValuationResponse> Valuations,
        DateOnly? FirstValuedOn,
        decimal? ChangeSinceFirst,
        decimal? ChangePercent);

    /// <summary>
    /// A new holding or a change to one. Value and ValuedOn are its
    /// first valuation and are read only when it is created; later
    /// values are added as valuations.
    /// </summary>
    public class HoldingRequest
    {
        public HoldingKind Kind { get; set; } = HoldingKind.Asset;

        public string Name { get; set; } = string.Empty;

        public HoldingCategory Category { get; set; } = HoldingCategory.Property;

        public Currency Currency { get; set; } = Currency.USD;

        public DateOnly? AcquiredOn { get; set; }

        public decimal? Value { get; set; }

        public DateOnly? ValuedOn { get; set; }

        /// <summary>Sold or settled: kept for history, left out of net worth.</summary>
        public bool IsClosed { get; set; }

        public string? Notes { get; set; }

        /// <summary>For an investment, the amount put in, if known. Empty keeps what it has (older apps send none); 0 takes it away.</summary>
        public decimal? AmountPutIn { get; set; }
    }

    public class ValuationRequest
    {
        public DateOnly Date { get; set; }

        public decimal Value { get; set; }

        public string? Notes { get; set; }
    }
}
