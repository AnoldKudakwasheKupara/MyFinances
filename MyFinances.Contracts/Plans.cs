using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- The monthly plan ----------

    /// <summary>
    /// Money a plan expects in. Monthly is the expected amount as a
    /// monthly figure in its own currency (weekly counts 52 ÷ 12 weeks).
    /// Key names it for the percent lines that are a share of it.
    /// </summary>
    public record PlanIncomeResponse(
        int Id,
        string Key,
        int CounterpartyId,
        string Source,
        decimal ExpectedAmount,
        Currency Currency,
        Frequency Frequency,
        bool IsGuaranteed,
        decimal Monthly);

    /// <summary>
    /// A planned line. Amount is what the line plans for one cycle, in
    /// the plan currency: the value itself, or the percent worked out.
    /// SourceKey is the income a percent line is a share of; empty is all
    /// income counted on. Name is what to show; Label the line's own name,
    /// if it was given one.
    /// </summary>
    public record PlanLineResponse(
        int Id,
        string Name,
        string Icon,
        int? CategoryId,
        CategoryGroup? Group,
        int? MemberId,
        PlanLineMode Mode,
        decimal Value,
        string? SourceKey,
        PlanLineBehaviour Behaviour,
        bool Rollover,
        decimal? Ceiling,
        string? Notes,
        int SortOrder,
        decimal Amount,
        string? Label = null);

    /// <summary>
    /// One version of the plan. GuaranteedIncome is the monthly income
    /// counted on, in the plan currency; PlannedSaving is that less the
    /// lines, worked out and never typed. It is null while no income is
    /// counted on: saving cannot be known yet. MissingRates names income
    /// in another currency with no rate, left out of the figures.
    /// </summary>
    public record PlanResponse(
        int Id,
        string Name,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo,
        int PayDay,
        Currency Currency,
        string? Notes,
        IReadOnlyList<PlanIncomeResponse> Incomes,
        IReadOnlyList<PlanLineResponse> Lines,
        decimal GuaranteedIncome,
        decimal PlannedLines,
        decimal? PlannedSaving,
        IReadOnlyList<string> MissingRates);

    /// <summary>A version of the plan in the list: when it starts, and when it stops (the next one's start, less a day).</summary>
    public record PlanVersionResponse(int Id, string Name, DateOnly EffectiveFrom, DateOnly? EffectiveTo, bool IsCurrent, bool CanChange);

    /// <summary>
    /// The plan as it stands: the version running this cycle (or the
    /// next one, when only a future one exists), every version, the
    /// cycle running now and the next, and whether budgets can start a
    /// first plan.
    /// </summary>
    public record PlansResponse(
        PlanResponse? Current,
        IReadOnlyList<PlanVersionResponse> Versions,
        DateOnly CycleStart,
        DateOnly CycleEnd,
        DateOnly NextCycleStart,
        bool HasBudgets);

    /// <summary>Money a plan expects in. Name the payer by id, or by name (found, or added like on an entry).</summary>
    public class PlanIncomeRequest
    {
        /// <summary>Any short text that percent lines use to point at this income in the same request.</summary>
        public string? Key { get; set; }

        public int? CounterpartyId { get; set; }

        public string? Source { get; set; }

        public decimal ExpectedAmount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        public Frequency Frequency { get; set; } = Frequency.Monthly;

        public bool IsGuaranteed { get; set; } = true;
    }

    /// <summary>
    /// A planned line: one category, or one group, or one household
    /// member (a personal allowance, optionally narrowed to a category or
    /// a group). Value is an amount in the plan currency, or a percent.
    /// </summary>
    public class PlanLineRequest
    {
        public string? Name { get; set; }

        public int? CategoryId { get; set; }

        public CategoryGroup? Group { get; set; }

        public int? MemberId { get; set; }

        public PlanLineMode Mode { get; set; } = PlanLineMode.Fixed;

        public decimal Value { get; set; }

        /// <summary>For a percent line: the Key of one of the request's incomes; empty is all income counted on.</summary>
        public string? SourceKey { get; set; }

        public PlanLineBehaviour Behaviour { get; set; } = PlanLineBehaviour.Variable;

        public bool Rollover { get; set; }

        /// <summary>The most it may stretch to; empty for no stretch.</summary>
        public decimal? Ceiling { get; set; }

        public string? Notes { get; set; }
    }

    /// <summary>
    /// The plan as it should be from this cycle or the next. Saved from a
    /// cycle that already has its own version, that version changes;
    /// otherwise a new version starts there. Earlier cycles never change.
    /// </summary>
    public class PlanRequest
    {
        public string? Name { get; set; }

        /// <summary>1 to 28.</summary>
        public int PayDay { get; set; } = 1;

        /// <summary>Empty: the reporting currency.</summary>
        public Currency? Currency { get; set; }

        public PlanStart From { get; set; } = PlanStart.ThisCycle;

        public string? Notes { get; set; }

        public List<PlanIncomeRequest> Incomes { get; set; } = new();

        public List<PlanLineRequest> Lines { get; set; } = new();
    }

    // ---------- The month view ----------

    /// <summary>
    /// One income source this cycle: expected (as a monthly figure, in
    /// the plan currency), received from that payer, and what is still
    /// expected (never below zero).
    /// </summary>
    public record PlanMonthIncome(int PlanIncomeId, int CounterpartyId, string Source, bool IsGuaranteed, decimal Expected, decimal Received, decimal StillExpected);

    /// <summary>
    /// Income this cycle. Expected and StillExpected count income that
    /// can be counted on. Received is every income entry. NoSource is
    /// income from no payer in the plan; Extra is what came beyond the
    /// expected (other sources, no source, more than expected), shown
    /// as "Extra income received" and never in the planned saving.
    /// </summary>
    public record PlanMonthIncomeBlock(
        decimal Expected,
        decimal Received,
        decimal StillExpected,
        decimal NoSource,
        decimal Extra,
        IReadOnlyList<PlanMonthIncome> Sources);

    /// <summary>
    /// Saving this cycle. Planned is income counted on less the lines
    /// (null with no income counted on). Projected is where the cycle is
    /// heading at this pace, an estimate. SoFar is income received less
    /// spending so far, straight from the ledger.
    /// </summary>
    public record PlanMonthSaving(decimal? Planned, decimal? Projected, decimal SoFar);

    /// <summary>
    /// A line this cycle. Planned is the plan's amount, Carried what the
    /// last cycle left (rollover), Amount the two together. Left never
    /// goes below zero; Over is how far spending went above Amount.
    /// Projected is an estimate, null for lumpy lines. Status is from
    /// spending so far; ProjectedStatus from the projection. Percent is
    /// spending against Amount, for the bar; CeilingPercent marks the
    /// ceiling on the same bar.
    /// </summary>
    public record PlanMonthLine(
        int? LineId,
        string Name,
        string Icon,
        int? CategoryId,
        CategoryGroup? Group,
        int? MemberId,
        PlanLineBehaviour Behaviour,
        decimal Planned,
        decimal Carried,
        decimal Amount,
        decimal? Ceiling,
        decimal Spent,
        decimal Left,
        decimal Over,
        decimal? Projected,
        PlanLineStatus Status,
        PlanLineStatus? ProjectedStatus,
        decimal Percent,
        string Hint);

    /// <summary>An entry left out because it has no rate to the plan currency for its date. Listed, never guessed.</summary>
    public record PlanMissingRate(int TransactionId, DateOnly Date, TransactionType Type, string Description, decimal Amount, Currency Currency);

    /// <summary>
    /// The plan's month view for one cycle: the verdict with its reasons,
    /// what is left to spend, income, saving and every line, with the
    /// spending no line takes as "Not in the plan". HasPlan is false for
    /// a cycle before the first plan; AnyPlan false when there is none.
    /// Every amount is in the plan currency.
    /// </summary>
    public record PlanMonthResponse(
        bool AnyPlan,
        bool HasPlan,
        int? PlanId,
        string? PlanName,
        Currency Currency,
        DateOnly CycleStart,
        DateOnly CycleEnd,
        bool IsCurrent,
        int DaysInCycle,
        int DaysLeft,
        DateOnly Previous,
        DateOnly? Next,
        PlanVerdict Verdict,
        IReadOnlyList<string> Reasons,
        decimal LeftToSpend,
        decimal? PerDay,
        PlanMonthIncomeBlock Income,
        PlanMonthSaving Saving,
        IReadOnlyList<PlanMonthLine> Lines,
        PlanMonthLine? NotInPlan,
        decimal Spent,
        IReadOnlyList<PlanMissingRate> MissingRates);

    /// <summary>The cycle in short, for the dashboard: left to spend and the verdict, with its first reason.</summary>
    public record PlanCycleSummary(
        DateOnly CycleStart,
        DateOnly CycleEnd,
        int DaysLeft,
        Currency Currency,
        decimal LeftToSpend,
        PlanVerdict Verdict,
        string? Reason);

    /// <summary>Words and limits for the plan, the same on the phone and the website.</summary>
    public static class Plans
    {
        public const int MaxName = 80;

        public const int MaxLines = 60;

        public const int MaxIncomes = 12;

        public const string NotInPlan = "Not in the plan";

        public static string Text(PlanVerdict verdict) => verdict switch
        {
            PlanVerdict.OnTrack => "On track",
            PlanVerdict.AtRisk => "At risk",
            _ => "Off plan"
        };

        public static string Text(PlanLineStatus status) => status switch
        {
            PlanLineStatus.OnTrack => "On track",
            PlanLineStatus.Stretch => "Stretch",
            _ => "Over"
        };

        public static string Text(PlanLineBehaviour behaviour) => behaviour switch
        {
            PlanLineBehaviour.Fixed => "Fixed cost",
            PlanLineBehaviour.Variable => "Varies",
            _ => "Now and then"
        };

        public static string Text(Frequency frequency) => frequency switch
        {
            Frequency.Weekly => "Weekly",
            Frequency.Quarterly => "Quarterly",
            Frequency.Yearly => "Yearly",
            _ => "Monthly"
        };

        /// <summary>
        /// What one line says on its status badge: the status from
        /// spending so far, or a warning from the projection when spending
        /// is still within the plan.
        /// </summary>
        public static string Badge(PlanLineStatus status, PlanLineStatus? projected) =>
            status != PlanLineStatus.OnTrack
                ? Text(status)
                : projected is PlanLineStatus.Over or PlanLineStatus.Stretch
                    ? "Heading over"
                    : "On track";

        /// <summary>An amount expected each month, from one that comes this often.</summary>
        public static decimal Monthly(decimal amount, Frequency frequency) => Services.Money.Round(frequency switch
        {
            Frequency.Weekly => amount * 52 / 12,
            Frequency.Quarterly => amount / 3,
            Frequency.Yearly => amount / 12,
            _ => amount
        });

        /// <summary>The cycle holding a date, for a payday: from that day of the month to the day before the next.</summary>
        public static (DateOnly Start, DateOnly End) Cycle(DateOnly date, int payDay)
        {
            payDay = Math.Clamp(payDay, 1, 28);

            var start = date.Day >= payDay
                ? new DateOnly(date.Year, date.Month, payDay)
                : new DateOnly(date.Year, date.Month, payDay).AddMonths(-1);

            return (start, start.AddMonths(1).AddDays(-1));
        }
    }
}
