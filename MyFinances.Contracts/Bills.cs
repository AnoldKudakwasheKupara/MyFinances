using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Contracts
{
    // ---------- Bills & recurring payments ----------

    /// <summary>
    /// A recurring bill waiting on its next due date. State and
    /// DaysUntilDue are worked out on the server for today. With GoalId
    /// it is a payday saving transfer: paying it puts the money towards
    /// that goal instead of recording an expense, and CategoryId is 0.
    /// </summary>
    public record BillResponse(
        int Id,
        string Name,
        BillType Type,
        decimal Amount,
        Currency Currency,
        int CategoryId,
        string? CategoryName,
        string? CategoryIcon,
        int? AccountId,
        string? AccountName,
        Frequency Frequency,
        DateOnly NextDueDate,
        int ReminderDays,
        bool IsActive,
        string? Notes,
        BillState State,
        int DaysUntilDue,
        int? GoalId = null,
        string? GoalName = null);

    /// <summary>
    /// One occurrence paid. TransactionId and AccountName are null when
    /// the expense was not recorded in the ledger.
    /// </summary>
    public record BillPaymentResponse(
        int Id,
        DateOnly DueDate,
        DateOnly PaidDate,
        decimal Amount,
        string? Notes,
        int? TransactionId,
        string? AccountName);

    /// <summary>A bill with its payment history, latest due date first.</summary>
    public record BillDetailsResponse(BillResponse Bill, IReadOnlyList<BillPaymentResponse> Payments);

    /// <summary>A new bill or the new state of one.</summary>
    public class BillRequest
    {
        public string Name { get; set; } = string.Empty;

        public BillType Type { get; set; } = BillType.Utilities;

        public decimal Amount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        /// <summary>An expense category.</summary>
        public int CategoryId { get; set; }

        /// <summary>The account it is usually paid from, in the bill's currency.</summary>
        public int? AccountId { get; set; }

        public Frequency Frequency { get; set; } = Frequency.Monthly;

        public DateOnly NextDueDate { get; set; }

        /// <summary>How many days ahead to remind, 0 to 60; 0 for no reminder.</summary>
        public int ReminderDays { get; set; } = 3;

        /// <summary>On a change only; a new bill is always active.</summary>
        public bool IsActive { get; set; } = true;

        public string? Notes { get; set; }
    }

    /// <summary>
    /// Paying the bill's current occurrence. DueDate, when given, is the
    /// occurrence the person meant: if the bill has moved on since (paid
    /// or skipped elsewhere), the payment is refused rather than landing
    /// on the next one.
    /// </summary>
    public class BillPaymentRequest
    {
        public DateOnly? DueDate { get; set; }

        public DateOnly PaidDate { get; set; }

        public decimal Amount { get; set; }

        /// <summary>Defaults to the account the bill is usually paid from.</summary>
        public int? AccountId { get; set; }

        /// <summary>Write the expense to the ledger too.</summary>
        public bool RecordExpense { get; set; } = true;

        public string? Notes { get; set; }
    }

    /// <summary>Skipping the current occurrence; DueDate as for a payment.</summary>
    public class BillSkipRequest
    {
        public DateOnly? DueDate { get; set; }
    }
}
