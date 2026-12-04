using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Debts & loans ----------

    /// <summary>
    /// A debt as it stands: what was borrowed or lent, what has been
    /// repaid, and what is still outstanding (the original amount less
    /// principal repaid, worked out on the server).
    /// </summary>
    public record DebtResponse(
        int Id,
        DebtDirection Direction,
        string Description,
        string Counterparty,
        DebtType Type,
        decimal OriginalAmount,
        Currency Currency,
        DateOnly StartDate,
        DateOnly? DueDate,
        decimal? InterestRate,
        Frequency? RepaymentFrequency,
        decimal? RepaymentAmount,
        string? Notes,
        DebtStatus Status,
        decimal PrincipalPaid,
        decimal InterestPaid,
        decimal Outstanding,
        decimal Percent,
        bool IsOverdue,
        int? CounterpartyId = null);

    /// <summary>
    /// What is outstanding on active debts in the reporting currency at
    /// today's recorded rates; amounts with no rate are listed apart.
    /// </summary>
    public record DebtTotalResponse(Currency Currency, decimal Amount, IReadOnlyList<MoneyAmount> Unconverted)
    {
        public bool IsComplete => Unconverted.Count == 0;
    }

    /// <summary>The website's Debts &amp; loans page: both directions and their totals.</summary>
    public record DebtsResponse(
        IReadOnlyList<DebtResponse> IOwe,
        IReadOnlyList<DebtResponse> OwedToMe,
        DebtTotalResponse TotalIOwe,
        DebtTotalResponse TotalOwedToMe,
        int Overdue);

    /// <summary>
    /// A repayment made or received. AccountName is null when it was
    /// recorded on the debt only, with no ledger entries.
    /// </summary>
    public record DebtPaymentResponse(
        int Id,
        DateOnly Date,
        decimal Principal,
        decimal Interest,
        decimal Total,
        int? AccountId,
        string? AccountName,
        string? Notes);

    /// <summary>The money that changed hands when the debt began, if it was recorded.</summary>
    public record DebtOpeningResponse(int TransactionId, DateOnly Date, string Description, decimal Amount, Currency Currency, string? AccountName);

    /// <summary>
    /// One debt with its payment history. SuggestedPrincipal is what the
    /// website puts in its payment form: the usual repayment, capped at
    /// what is outstanding.
    /// </summary>
    public record DebtDetailsResponse(
        DebtResponse Debt,
        IReadOnlyList<DebtPaymentResponse> Payments,
        IReadOnlyList<DebtOpeningResponse> Opening,
        decimal SuggestedPrincipal);

    /// <summary>A new debt or the new state of one.</summary>
    public class DebtRequest
    {
        public DebtDirection Direction { get; set; } = DebtDirection.IOwe;

        public string Description { get; set; } = string.Empty;

        public string Counterparty { get; set; } = string.Empty;

        public DebtType Type { get; set; } = DebtType.PersonalLoan;

        public decimal OriginalAmount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        public DateOnly StartDate { get; set; }

        public DateOnly? DueDate { get; set; }

        /// <summary>Yearly interest as a percentage, such as 12.5.</summary>
        public decimal? InterestRate { get; set; }

        public Frequency? RepaymentFrequency { get; set; }

        public decimal? RepaymentAmount { get; set; }

        public string? Notes { get; set; }

        /// <summary>On a change only; a new debt is always active.</summary>
        public DebtStatus Status { get; set; } = DebtStatus.Active;

        /// <summary>
        /// On a new debt only: the account the borrowed money arrived in,
        /// or the lent money left from. Null when that is already in the
        /// ledger or older than the records.
        /// </summary>
        public int? DisbursementAccountId { get; set; }
    }

    /// <summary>
    /// A repayment to record. With an account, the principal is written
    /// to the ledger as a debt movement and the interest as an expense
    /// (or income); without one, only the debt changes.
    /// </summary>
    public class DebtPaymentRequest
    {
        public DateOnly Date { get; set; }

        public decimal Principal { get; set; }

        public decimal Interest { get; set; }

        public int? AccountId { get; set; }

        public string? Notes { get; set; }
    }
}
