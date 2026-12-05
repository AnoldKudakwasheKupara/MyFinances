namespace MyFinances.Entities
{
    /// <summary>
    /// One line of the ledger. <see cref="Amount"/> is always positive
    /// and in the account's currency; the type says which way it goes.
    ///
    /// A transfer is a single row with a source and a destination, so
    /// it can never be mistaken for income or spending. Between
    /// currencies it keeps both sides: <see cref="Amount"/> left the
    /// source and <see cref="ToAmount"/> arrived.
    ///
    /// The reporting columns are a snapshot of the conversion made when
    /// the row was saved, so old months keep the rate of their day.
    /// They are empty when no rate was available.
    /// </summary>
    public class Transaction : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>
        /// An id the Android app makes when it records this offline, so
        /// a save it repeats after a dropped connection is kept once.
        /// Empty for anything made on the website.
        /// </summary>
        public Guid? ClientId { get; set; }

        public DateOnly Date { get; set; }

        public TransactionType Type { get; set; }

        public string Description { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        public int AccountId { get; set; }

        public Account? Account { get; set; }

        public int? ToAccountId { get; set; }

        public Account? ToAccount { get; set; }

        public decimal? ToAmount { get; set; }

        /// <summary>Units of the destination currency per unit sent.</summary>
        public decimal? TransferRate { get; set; }

        public int? CategoryId { get; set; }

        public Category? Category { get; set; }

        /// <summary>Who paid (income) or was paid (expense). Optional.</summary>
        public int? CounterpartyId { get; set; }

        public Counterparty? Party { get; set; }

        /// <summary>
        /// Who in the household spent it; expenses only. Empty means not
        /// recorded, which is never taken to be anyone in particular.
        /// </summary>
        public int? SpenderId { get; set; }

        public HouseholdMember? Spender { get; set; }

        /// <summary>
        /// The project this belongs to: spending, or a business project's
        /// sales. Never a transfer. Empty: none.
        /// </summary>
        public int? ProjectId { get; set; }

        public Project? Project { get; set; }

        /// <summary>
        /// For an expense to someone with a standing arrangement: true when
        /// the person marked it as a request outside the usual arrangement,
        /// so all of it counts outside. Empty or false: worked out from the
        /// agreed amount.
        /// </summary>
        public bool? OutsideArrangement { get; set; }

        /// <summary>
        /// Planned, unplanned or impulse, as the person chose; expenses
        /// only. Empty: not tagged, which is never taken to be either.
        /// </summary>
        public TransactionIntent? Intent { get; set; }

        public string? Notes { get; set; }

        /// <summary>The stored file's name under the receipts folder.</summary>
        public string? ReceiptPath { get; set; }

        public string? ReceiptFileName { get; set; }

        public string? ReceiptContentType { get; set; }

        public Currency? ReportingCurrency { get; set; }

        public decimal? ReportingRate { get; set; }

        public decimal? ReportingAmount { get; set; }

        public DateOnly? ReportingRateDate { get; set; }

        public int? BillPaymentId { get; set; }

        public BillPayment? BillPayment { get; set; }

        public int? DebtId { get; set; }

        public Debt? Debt { get; set; }

        public int? DebtPaymentId { get; set; }

        public DebtPayment? DebtPayment { get; set; }

        public int? GoalContributionId { get; set; }

        public GoalContribution? GoalContribution { get; set; }

        /// <summary>
        /// The regular entry this confirms, with the occurrence's date:
        /// one ledger row per occurrence at most. Empty for anything else.
        /// </summary>
        public int? RecurringEntryId { get; set; }

        public RecurringEntry? RecurringEntry { get; set; }

        public DateOnly? RecurringDate { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }

        /// <summary>
        /// Rows written by bills, debts or goals are changed from there,
        /// so the two records cannot drift apart.
        /// </summary>
        public bool IsLinked =>
            BillPaymentId != null ||
            DebtId != null ||
            DebtPaymentId != null ||
            GoalContributionId != null;
    }
}
