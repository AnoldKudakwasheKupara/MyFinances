namespace MyFinances.Entities
{
    /// <summary>
    /// One version of the monthly plan: the income counted on, the
    /// planned lines and, by subtraction, the planned saving. A cycle
    /// uses the latest version whose <see cref="EffectiveFrom"/> is on
    /// or before its start, so a change starts with a cycle and the
    /// cycles before it keep the plan they had.
    /// </summary>
    public class Plan : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = "My plan";

        /// <summary>The first day of the first cycle this version plans.</summary>
        public DateOnly EffectiveFrom { get; set; }

        /// <summary>The day of the month a cycle starts, 1 to 28; it ends the day before the next one.</summary>
        public int PayDay { get; set; } = 1;

        /// <summary>
        /// The last day of this version's first cycle, when the person set it
        /// (a late or early pay day makes one cycle longer or shorter). Empty:
        /// the first cycle ends the day before the next pay day. Cycles after it follow the pay day.
        /// </summary>
        public DateOnly? FirstCycleEnd { get; set; }

        /// <summary>The currency the plan is in; spending in others is converted at each entry's own date.</summary>
        public Currency Currency { get; set; }

        public string? Notes { get; set; }

        public List<PlanIncome> Incomes { get; set; } = new();

        public List<PlanLine> Lines { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// Money the plan expects in: from whom, how much and how often, and
    /// whether it can be counted on. Only income that can be counted on
    /// sets the planned saving; the rest is shown as extra when it comes.
    /// </summary>
    public class PlanIncome : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int PlanId { get; set; }

        public Plan? Plan { get; set; }

        /// <summary>The payer it comes from; income entries from them count as received.</summary>
        public int CounterpartyId { get; set; }

        public Counterparty? Source { get; set; }

        public decimal ExpectedAmount { get; set; }

        public Currency Currency { get; set; }

        /// <summary>How often it comes; the plan counts it as a monthly figure (nothing for money that comes whenever).</summary>
        public IncomeFrequency Frequency { get; set; } = IncomeFrequency.Monthly;

        public bool IsGuaranteed { get; set; } = true;

        /// <summary>Where it comes from: a job, a business, an allowance and so on. Words and defaults only.</summary>
        public IncomeKind Kind { get; set; } = IncomeKind.Other;

        /// <summary>
        /// The lowest usual amount, for money that varies (a business
        /// owner's lean month). When set and the money can be counted on,
        /// the plan counts this rather than <see cref="ExpectedAmount"/>.
        /// </summary>
        public decimal? LowestUsualAmount { get; set; }

        public int SortOrder { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// A planned amount for some of the spending: one category, one
    /// group, or one household member's own spending (a personal
    /// allowance, which can be narrowed to a category or group). Each
    /// expense counts on the most specific line that takes it.
    /// </summary>
    public class PlanLine : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int PlanId { get; set; }

        public Plan? Plan { get; set; }

        /// <summary>A label of its own; empty shows the category, group or member.</summary>
        public string? Name { get; set; }

        public int? CategoryId { get; set; }

        public Category? Category { get; set; }

        /// <summary>A whole group, for the categories in it that no category line takes.</summary>
        public CategoryGroup? Group { get; set; }

        /// <summary>A personal allowance: this household member's spending.</summary>
        public int? MemberId { get; set; }

        public HouseholdMember? Member { get; set; }

        public PlanLineMode Mode { get; set; }

        /// <summary>The amount in the plan currency, or the percent (10 for 10%).</summary>
        public decimal Value { get; set; }

        /// <summary>For a percent line, the income it is a share of; empty means all income counted on.</summary>
        public int? PlanIncomeId { get; set; }

        public PlanIncome? PlanIncome { get; set; }

        public PlanLineBehaviour Behaviour { get; set; } = PlanLineBehaviour.Variable;

        /// <summary>What is left unspent at the end of a cycle is added to the next one.</summary>
        public bool Rollover { get; set; }

        /// <summary>The "may stretch to" limit: above the plan but within this is a stretch, not over.</summary>
        public decimal? Ceiling { get; set; }

        /// <summary>
        /// For a sub-line: the line it sits under (one level only). Its
        /// spending counts on the parent too, and only the parent's amount
        /// counts in the planned saving.
        /// </summary>
        public int? ParentId { get; set; }

        public PlanLine? Parent { get; set; }

        /// <summary>For a sub-line: the payee whose spending it takes, whatever the category.</summary>
        public int? CounterpartyId { get; set; }

        public Counterparty? Counterparty { get; set; }

        public string? Notes { get; set; }

        public int SortOrder { get; set; }

        /// <summary>
        /// Shown in the shared household view, or kept private (the default).
        /// Carried to the same line when the plan is saved again.
        /// </summary>
        public ShareVisibility Visibility { get; set; } = ShareVisibility.Private;

        /// <summary>
        /// A personal allowance the household agreed to keep private: the
        /// shared view shows its total only, never what it went on.
        /// </summary>
        public bool IsPrivateAllowance { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// A move between lines for one cycle only, with the plan itself left
    /// as it was (rebalancing). An empty FromLineId takes the money from
    /// saving; an empty ToLineId puts it back into saving. Saving the plan
    /// again from the same cycle carries the move to the same lines.
    /// </summary>
    public class PlanAdjustment : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int PlanId { get; set; }

        public Plan? Plan { get; set; }

        /// <summary>The first day of the cycle it applies to.</summary>
        public DateOnly CycleStart { get; set; }

        public int? FromLineId { get; set; }

        public int? ToLineId { get; set; }

        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; }
    }
}
