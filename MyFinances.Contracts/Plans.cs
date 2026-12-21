using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- The monthly plan ----------

    /// <summary>
    /// Money a plan expects in. Monthly is the amount the plan works with
    /// as a monthly figure in its own currency (weekly counts 52 ÷ 12
    /// weeks, every two weeks 26 ÷ 12, whenever nothing): the lowest usual
    /// amount when one is set and the money can be counted on, else the
    /// expected amount. Key names it for the percent lines that are a
    /// share of it. Frequency is the nearest one older apps know; HowOften
    /// is the real one. Counted is true when it sets the plan (can be
    /// counted on), false when it shows as extra.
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
        decimal Monthly,
        IncomeKind Kind = IncomeKind.Other,
        IncomeFrequency HowOften = IncomeFrequency.Monthly,
        decimal? LowestUsualAmount = null,
        bool Counted = false);

    /// <summary>
    /// A planned line. Amount is what the line plans for one cycle, in
    /// the plan currency: the value itself, or the percent worked out.
    /// SourceKey is the income a percent line is a share of; empty is all
    /// income counted on. Name is what to show; Label the line's own name,
    /// if it was given one. Key names the line in a request; a sub-line's
    /// ParentKey is its parent's Key. A sub-line takes spending by its
    /// category or by its payee (CounterpartyId), and its Amount is a
    /// share of its parent's, never added to the plan a second time.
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
        string? Label = null,
        string? Key = null,
        string? ParentKey = null,
        int? CounterpartyId = null,
        string? Counterparty = null);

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
        IReadOnlyList<string> MissingRates,
        DateOnly? FirstCycleEnd = null);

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

        /// <summary>For older apps: used when HowOften is empty.</summary>
        public Frequency Frequency { get; set; } = Frequency.Monthly;

        public bool IsGuaranteed { get; set; } = true;

        /// <summary>
        /// Where it comes from. Empty (an older app) keeps what the plan
        /// had for this payer, along with its lowest usual amount.
        /// </summary>
        public IncomeKind? Kind { get; set; }

        /// <summary>How often it comes; empty keeps the plan's own when Frequency still matches it.</summary>
        public IncomeFrequency? HowOften { get; set; }

        /// <summary>
        /// The lowest usual amount (a business owner's lean month). When
        /// set and the money can be counted on, the plan counts this, not
        /// the expected amount. Empty or 0 for none.
        /// </summary>
        public decimal? LowestUsualAmount { get; set; }
    }

    /// <summary>
    /// A planned line: one category, or one group, or one household
    /// member (a personal allowance, optionally narrowed to a category or
    /// a group). Value is an amount in the plan currency, or a percent.
    /// A sub-line (ParentKey set) sits under one line, one level deep, and
    /// takes spending by a category or a payee; its Value is its share of
    /// the parent (0 for none of its own), and only the parent counts in
    /// the planned saving. A line with sub-lines may have only a name.
    /// </summary>
    public class PlanLineRequest
    {
        /// <summary>Any short text that sub-lines use to point at this line in the same request.</summary>
        public string? Key { get; set; }

        /// <summary>For a sub-line: the Key of the line it sits under.</summary>
        public string? ParentKey { get; set; }

        /// <summary>For a sub-line: the payee whose spending it takes, by id.</summary>
        public int? CounterpartyId { get; set; }

        /// <summary>Or by name: found, or added like on an entry.</summary>
        public string? Counterparty { get; set; }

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

        /// <summary>The day the plan starts, when From is OnDate.</summary>
        public DateOnly? StartDate { get; set; }

        /// <summary>The last day of the first cycle, to make it longer or shorter than the pay day gives. Empty: the usual end.</summary>
        public DateOnly? FirstCycleEnd { get; set; }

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
    /// <remarks>
    /// Moved is what moves between lines took from saving (below zero) or
    /// gave to it (above zero) this cycle only; the plan's own Planned
    /// stays as it is, so this cycle plans Planned + Moved.
    /// </remarks>
    public record PlanMonthSaving(decimal? Planned, decimal? Projected, decimal SoFar, decimal Moved = 0);

    /// <summary>
    /// What a line beyond its plan costs: the amount by which it lowers
    /// this cycle's projected saving. IsEstimate when it comes from the
    /// pace so far rather than from what was spent. Days is the same
    /// amount in days of planned saving (amount ÷ monthly planned saving
    /// × 30.4, at least 1), which is how much later the first goal (Goal)
    /// is reached; null when there is no planned saving to measure by.
    /// </summary>
    public record PlanSavingCost(decimal Amount, bool IsEstimate, string Text, int? Days = null, string? Goal = null);

    /// <summary>
    /// A sinking fund's share of this cycle's planned saving: what to set
    /// aside so it is ready by its due date. PastDue when the date has
    /// gone with money still to find: the whole remainder is asked for.
    /// </summary>
    public record PlanSetAsideItem(int GoalId, string Name, string Icon, decimal Amount, DateOnly? DueDate, bool PastDue, Currency Currency);

    /// <summary>
    /// "Set aside this cycle": the sinking funds against the planned
    /// saving. They are saving, not spending, so they are not plan lines;
    /// LeftForGoals is the planned saving after them, which goes to the
    /// goals in order (FirstGoal first). Amounts are in the plan currency;
    /// a fund with no rate to it is named in MissingRates and left out.
    /// </summary>
    public record PlanMonthSetAside(
        IReadOnlyList<PlanSetAsideItem> Items,
        decimal Total,
        decimal? PlannedSaving,
        decimal? LeftForGoals,
        string? FirstGoal,
        string Text,
        IReadOnlyList<string> MissingRates);

    /// <summary>
    /// What a new expense did to the plan, for the note after saving: the
    /// line it counts on, that line's status, how far above plan it now
    /// is, and that in days of planned saving (how much later the first
    /// goal comes). Text is null when there is nothing to say.
    /// </summary>
    public record PlanEntryEffect(
        int TransactionId,
        int? LineId,
        string? Line,
        PlanLineStatus? Status,
        decimal Over,
        int? Days,
        string? Goal,
        string? Text,
        CoverOffer? Cover = null);

    /// <summary>
    /// A sub-line this cycle: its share of the parent (0 when it has none
    /// of its own) and what was spent on its category or payee.
    /// </summary>
    public record PlanMonthSubLine(
        int LineId,
        string Name,
        string Icon,
        int? CategoryId,
        int? CounterpartyId,
        decimal Planned,
        decimal Spent,
        decimal Over);

    /// <summary>
    /// A move between lines for one cycle, kept apart from the plan. An
    /// empty From is from saving; an empty To is to saving. CanUndo while
    /// the cycle is running.
    /// </summary>
    public record PlanMonthMove(
        int Id,
        int? FromLineId,
        string From,
        int? ToLineId,
        string To,
        decimal Amount,
        string? Notes,
        DateTime CreatedAt,
        bool CanUndo);

    /// <summary>
    /// An offer to move money: from a line heading under its plan (or from
    /// saving, when no line has room) to one heading over. LowersSaving
    /// moves need the person to confirm, seeing SavingAfter.
    /// </summary>
    public record PlanMoveSuggestion(
        int? FromLineId,
        string From,
        int ToLineId,
        string To,
        decimal Amount,
        bool LowersSaving,
        decimal? SavingAfter,
        string Text);

    /// <summary>
    /// A standing arrangement on the month view, under the line its
    /// payments count on (LineId; empty when no line takes them). Amounts
    /// are in the arrangement's currency, for its period around this cycle.
    /// </summary>
    public record PlanMonthArrangement(
        int CounterpartyId,
        string Name,
        int? LineId,
        ArrangementFrequency Frequency,
        Currency Currency,
        string Period,
        decimal Agreed,
        decimal Paid,
        decimal Inside,
        decimal Outside,
        string Text);

    /// <summary>
    /// Move money between two lines of one cycle's plan. Leave FromLineId
    /// empty to take it from saving (or extra income), which lowers this
    /// cycle's planned saving and so needs ConfirmLowerSaving; leave
    /// ToLineId empty to put it back into saving. Date is any day of the
    /// cycle (today when left out); only the running cycle can change.
    /// </summary>
    public class PlanMoveRequest
    {
        public DateOnly? Date { get; set; }

        public int? FromLineId { get; set; }

        public int? ToLineId { get; set; }

        public decimal Amount { get; set; }

        public bool ConfirmLowerSaving { get; set; }

        public string? Notes { get; set; }
    }

    /// <summary>
    /// A line this cycle. Planned is the plan's amount, Carried what the
    /// last cycle left (rollover), Amount the two together. Left never
    /// goes below zero; Over is how far spending went above Amount.
    /// Projected is an estimate, null for lumpy lines. Status is from
    /// spending so far; ProjectedStatus from the projection. Percent is
    /// spending against Amount, for the bar; CeilingPercent marks the
    /// ceiling on the same bar. Moved is what moves this cycle added
    /// (or took away), already in Amount; MovedNote says from where. Cost
    /// is what the line beyond its plan does to this cycle's saving.
    /// SubLines are the lines under it, already counted in its figures.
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
        string Hint,
        decimal Moved = 0,
        string? MovedNote = null,
        PlanSavingCost? Cost = null,
        IReadOnlyList<PlanMonthSubLine>? SubLines = null,
        decimal Borrowed = 0,
        decimal Covered = 0,
        string? CoverNote = null);

    /// <summary>An entry left out because it has no rate to the plan currency for its date. Listed, never guessed.</summary>
    public record PlanMissingRate(int TransactionId, DateOnly Date, TransactionType Type, string Description, decimal Amount, Currency Currency);

    /// <summary>
    /// The plan's month view for one cycle: the verdict with its reasons,
    /// what is left to spend, income, saving and every line, with the
    /// spending no line takes as "Not in the plan". HasPlan is false for
    /// a cycle before the first plan; AnyPlan false when there is none.
    /// Every amount is in the plan currency, but arrangements, which are
    /// in their own. Moves are this cycle's moves between lines;
    /// Suggestions offer more while the cycle runs.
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
        IReadOnlyList<PlanMissingRate> MissingRates,
        IReadOnlyList<PlanMonthMove>? Moves = null,
        IReadOnlyList<PlanMoveSuggestion>? Suggestions = null,
        IReadOnlyList<PlanMonthArrangement>? Arrangements = null,
        PlanMonthSetAside? SetAside = null,
        decimal Drawn = 0,
        string? VerdictText = null,
        IReadOnlyList<DrawdownResponse>? Covers = null,
        UnrecordedDays? Unrecorded = null,
        IReadOnlyList<PlanLineSuggestion>? LineSuggestions = null);

    /// <summary>
    /// A line the plan could add for spending no line takes: a category, how
    /// many entries and how much so far, and the amount to plan (rounded up).
    /// </summary>
    public record PlanLineSuggestion(int CategoryId, string Name, int Count, decimal Spent, decimal Suggested);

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

        public const int MaxSubLines = 12;

        public const string Saving = "Saving";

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

        /// <summary>An amount expected each month, from money that comes this often; nothing for money that comes whenever.</summary>
        public static decimal Monthly(decimal amount, IncomeFrequency frequency) => Services.Money.Round(frequency switch
        {
            IncomeFrequency.Weekly => amount * 52 / 12,
            IncomeFrequency.Fortnightly => amount * 26 / 12,
            IncomeFrequency.Quarterly => amount / 3,
            IncomeFrequency.Yearly => amount / 12,
            IncomeFrequency.Irregular => 0,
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
