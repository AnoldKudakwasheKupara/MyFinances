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
        decimal? AmountPutIn = null,
        HoldingCostResponse? Cost = null);

    /// <summary>
    /// What an asset cost against what it is worth, in its own currency.
    /// Cost is the amount put in plus the spending of the projects that
    /// build it; null when neither is recorded, and then there is no gain
    /// or loss to show. GainPercent is the gain over the cost. Unconverted
    /// counts project entries with no rate to the asset's currency, left
    /// out of the cost.
    /// </summary>
    public record HoldingCostResponse(
        decimal? AmountPutIn,
        decimal FromProjects,
        decimal? Cost,
        decimal? Value,
        decimal? Gain,
        decimal? GainPercent,
        int Unconverted);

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
        decimal? ChangePercent,
        IReadOnlyList<ProjectResponse>? Projects = null);

    /// <summary>Net worth at one month end (today for the running month), with what had no rate.</summary>
    public record NetWorthMonthResponse(
        DateOnly Month,
        DateOnly AsOf,
        decimal Assets,
        decimal Liabilities,
        decimal NetWorth,
        IReadOnlyList<NetWorthLineResponse> Unconverted);

    /// <summary>Net worth at the end of each month, oldest first, in the reporting currency.</summary>
    public record NetWorthTrendResponse(Currency Currency, IReadOnlyList<NetWorthMonthResponse> Months);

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

        /// <summary>For an asset, the amount put in, if known. Empty keeps what it has (older apps send none); 0 takes it away.</summary>
        public decimal? AmountPutIn { get; set; }
    }

    public class ValuationRequest
    {
        public DateOnly Date { get; set; }

        public decimal Value { get; set; }

        public string? Notes { get; set; }
    }
}
