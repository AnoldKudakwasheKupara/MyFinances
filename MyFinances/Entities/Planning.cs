namespace MyFinances.Entities
{
    /// <summary>
    /// A limit on one expense category that repeats every period from
    /// <see cref="StartDate"/> until <see cref="EndDate"/>, if any.
    /// </summary>
    public class Budget : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        public int CategoryId { get; set; }

        public Category? Category { get; set; }

        public BudgetPeriod Period { get; set; }

        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        public DateOnly StartDate { get; set; }

        public DateOnly? EndDate { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    public class SavingsGoal : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        public decimal TargetAmount { get; set; }

        public Currency Currency { get; set; }

        public DateOnly? TargetDate { get; set; }

        /// <summary>
        /// Where the money for this goal is kept, if it has its own
        /// account. Contributions from elsewhere become transfers into it.
        /// </summary>
        public int? AccountId { get; set; }

        public Account? Account { get; set; }

        public GoalStatus Status { get; set; }

        public string Icon { get; set; } = "piggy-bank";

        /// <summary>Where the goal stands in the queue: planned saving goes to the first unfunded, unpaused goal, then the next.</summary>
        public int Order { get; set; }

        public GoalKind Kind { get; set; } = GoalKind.Standard;

        /// <summary>For a sinking fund: when the cost falls due.</summary>
        public DateOnly? DueDate { get; set; }

        /// <summary>For an emergency fund: how many months of essential spending it should cover.</summary>
        public int? CoverMonths { get; set; }

        /// <summary>When the person last checked the amount still fits (sinking funds are reviewed yearly).</summary>
        public DateOnly? ReviewedOn { get; set; }

        /// <summary>Shown, with its progress, in the shared household view; private by default.</summary>
        public ShareVisibility Visibility { get; set; } = ShareVisibility.Private;

        public List<GoalContribution> Contributions { get; set; } = new();

        public List<GoalTargetChange> TargetChanges { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// Money put towards a goal, or taken back when negative. It is
    /// never income: either it earmarks money already counted in an
    /// account, or the goal records a transfer between accounts.
    /// </summary>
    public class GoalContribution : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int GoalId { get; set; }

        public SavingsGoal? Goal { get; set; }

        public DateOnly Date { get; set; }

        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public List<Transaction> Transactions { get; set; } = new();

        /// <summary>
        /// Money already set aside before the records began ("already
        /// saved"), given on the starting position. At most one per goal.
        /// </summary>
        public bool IsOpening { get; set; }

        /// <summary>The payday transfer (a bill) this contribution confirmed, if any.</summary>
        public int? BillPaymentId { get; set; }

        public BillPayment? BillPayment { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// A goal's target or date as it was before a change, so
    /// re-targeting keeps the history.
    /// </summary>
    public class GoalTargetChange : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int GoalId { get; set; }

        public SavingsGoal? Goal { get; set; }

        public DateOnly ChangedOn { get; set; }

        public decimal OldTarget { get; set; }

        public decimal NewTarget { get; set; }

        /// <summary>The target date (or a sinking fund's due date) before and after.</summary>
        public DateOnly? OldDate { get; set; }

        public DateOnly? NewDate { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// Extra income of one cycle given a home: put towards a goal (the
    /// contribution it recorded) or left as buffer (no contribution). What
    /// is still to place is the cycle's extra income less these.
    /// </summary>
    public class IncomeAllocation : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>The first day of the pay cycle the extra income came in.</summary>
        public DateOnly CycleStart { get; set; }

        /// <summary>In the plan currency of that cycle.</summary>
        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        /// <summary>The contribution it recorded; empty when it was left as buffer.</summary>
        public int? GoalContributionId { get; set; }

        public GoalContribution? GoalContribution { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// Money borrowed or lent. What is still outstanding is the
    /// original amount less the principal of every payment, worked out
    /// by <see cref="Services.DebtService"/> rather than kept here.
    /// </summary>
    public class Debt : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public DebtDirection Direction { get; set; }

        public string Description { get; set; } = string.Empty;

        public string Counterparty { get; set; } = string.Empty;

        /// <summary>The payer or payee record for <see cref="Counterparty"/>, so debts and entries line up per person.</summary>
        public int? CounterpartyId { get; set; }

        public Counterparty? Party { get; set; }

        public DebtType Type { get; set; }

        public decimal OriginalAmount { get; set; }

        public Currency Currency { get; set; }

        public DateOnly StartDate { get; set; }

        public DateOnly? DueDate { get; set; }

        /// <summary>Yearly interest as a percentage, such as 12.5.</summary>
        public decimal? InterestRate { get; set; }

        public Frequency? RepaymentFrequency { get; set; }

        public decimal? RepaymentAmount { get; set; }

        public string? Notes { get; set; }

        public DebtStatus Status { get; set; }

        /// <summary>
        /// For a loan made from an expense ("Was this a gift or a loan?"):
        /// the expense's category. The expense became this debt's opening
        /// money out; deleting the debt turns it back into that expense
        /// instead of removing money that really left.
        /// </summary>
        public int? FromExpenseCategoryId { get; set; }

        public List<DebtPayment> Payments { get; set; } = new();

        public List<Transaction> Transactions { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// A repayment made or received. Principal reduces the debt;
    /// interest is a cost (or earnings) of its own. When an account is
    /// given, the payment is written to the ledger too; without one it
    /// is recorded here only, for money already in the ledger.
    /// </summary>
    public class DebtPayment : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int DebtId { get; set; }

        public Debt? Debt { get; set; }

        public DateOnly Date { get; set; }

        public decimal Principal { get; set; }

        public decimal Interest { get; set; }

        public int? AccountId { get; set; }

        public Account? Account { get; set; }

        public string? Notes { get; set; }

        public List<Transaction> Transactions { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public decimal Total => Principal + Interest;
    }

    public class Bill : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        public BillType Type { get; set; }

        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        /// <summary>The expense category; empty for a payday saving transfer, which is not an expense.</summary>
        public int? CategoryId { get; set; }

        public Category? Category { get; set; }

        /// <summary>
        /// Set for a payday saving transfer ("pay yourself first"):
        /// confirming it puts the money towards this goal, moving it into
        /// the goal's account when it has one, instead of an expense.
        /// </summary>
        public int? GoalId { get; set; }

        public SavingsGoal? Goal { get; set; }

        /// <summary>The account it is usually paid from.</summary>
        public int? AccountId { get; set; }

        public Account? Account { get; set; }

        public Frequency Frequency { get; set; }

        /// <summary>The earliest occurrence not yet paid.</summary>
        public DateOnly NextDueDate { get; set; }

        /// <summary>How many days ahead to remind; 0 for no reminder.</summary>
        public int ReminderDays { get; set; } = 3;

        public bool IsActive { get; set; } = true;

        public string? Notes { get; set; }

        public List<BillPayment> Payments { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// One occurrence of a bill, paid. The due date it settles is
    /// unique per bill, so the same occurrence cannot be paid twice.
    /// </summary>
    public class BillPayment : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int BillId { get; set; }

        public Bill? Bill { get; set; }

        public DateOnly DueDate { get; set; }

        public DateOnly PaidDate { get; set; }

        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public List<Transaction> Transactions { get; set; } = new();

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// Something owned or owed that is not already an account or a
    /// tracked debt: a house, a car, a store account. Its value is the
    /// latest of its valuations.
    /// </summary>
    public class Holding : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public HoldingKind Kind { get; set; }

        public string Name { get; set; } = string.Empty;

        public HoldingCategory Category { get; set; }

        public Currency Currency { get; set; }

        public DateOnly? AcquiredOn { get; set; }

        public string? Notes { get; set; }

        /// <summary>For an investment: the amount put in, if known (a simple cost basis).</summary>
        public decimal? AmountPutIn { get; set; }

        /// <summary>Sold or settled: kept for history, left out of net worth.</summary>
        public bool IsClosed { get; set; }

        public List<HoldingValuation> Valuations { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    public class HoldingValuation : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int HoldingId { get; set; }

        public Holding? Holding { get; set; }

        public DateOnly Date { get; set; }

        public decimal Value { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; }
    }
}

namespace MyFinances.Entities
{
    /// <summary>
    /// What covered an entry that took a line past its ceiling (or past
    /// its plan, with no ceiling): another line (the move it made), a
    /// savings goal (the withdrawal it recorded, so the goal's balance stays
    /// true) or the next cycle's plan (borrowed from that cycle's same
    /// line). Lines are named by their key, so the link holds when the plan
    /// is saved again. A drawdown never blocks an entry; it only makes the
    /// cover visible.
    /// </summary>
    public class Drawdown : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>The entry that went past the line's limit.</summary>
        public int TransactionId { get; set; }

        public Transaction? Transaction { get; set; }

        public DrawdownSource Source { get; set; }

        /// <summary>The first day of the entry's cycle.</summary>
        public DateOnly CycleStart { get; set; }

        /// <summary>The line it covers, by <see cref="Services.PlanMath.Key"/>, and its name then.</summary>
        public string LineKey { get; set; } = string.Empty;

        public string LineName { get; set; } = string.Empty;

        /// <summary>In the plan currency of the entry's cycle.</summary>
        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        /// <summary>For a goal: the goal and the withdrawal from it.</summary>
        public int? GoalId { get; set; }

        public SavingsGoal? Goal { get; set; }

        public int? GoalContributionId { get; set; }

        public GoalContribution? GoalContribution { get; set; }

        /// <summary>For another line: the move it made, and that line's name.</summary>
        public int? AdjustmentId { get; set; }

        public PlanAdjustment? Adjustment { get; set; }

        public string? FromLine { get; set; }

        /// <summary>For the next cycle's plan: the first day of the cycle it is borrowed from.</summary>
        public DateOnly? NextCycleStart { get; set; }

        public string? Reason { get; set; }

        /// <summary>Put back into the goal ("Put 50 back"): when, and the contribution that did it.</summary>
        public DateOnly? RepaidOn { get; set; }

        public int? RepaidContributionId { get; set; }

        public GoalContribution? RepaidContribution { get; set; }

        public DateTime CreatedAt { get; set; }
    }
}
