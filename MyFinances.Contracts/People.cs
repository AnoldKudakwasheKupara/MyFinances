using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- People: who owes whom ----------

    /// <summary>Where someone stands with you, over all their currencies.</summary>
    public enum PersonStanding
    {
        /// <summary>They owe you, in every currency where anything is open.</summary>
        OwesYou,

        /// <summary>You owe them.</summary>
        YouOwe,

        /// <summary>They owe you in one currency and you owe them in another.</summary>
        BothWays,

        /// <summary>Nothing open either way.</summary>
        Settled
    }

    /// <summary>
    /// What is open with someone in one currency: owed to you, what you
    /// owe, and the net (owed to you less what you owe). Currencies are
    /// never added together.
    /// </summary>
    public record PersonMoney(Currency Currency, decimal OwedToMe, decimal IOwe)
    {
        public decimal Net => OwedToMe - IOwe;
    }

    /// <summary>
    /// One row of the People list: one person, their net in each
    /// currency, the earliest due date of what is open and whether any
    /// of it is overdue. Worked out from their debts on the server.
    /// </summary>
    public record PersonSummaryResponse(
        int CounterpartyId,
        string Name,
        PersonStanding Standing,
        IReadOnlyList<PersonMoney> Amounts,
        DateOnly? NextDue,
        bool IsOverdue,
        int OpenDebts,
        int AllDebts,
        DateOnly? LastActivity,
        DateOnly? RemindOn,
        bool ReminderDue);

    /// <summary>
    /// The People list with its totals per currency: owed to you, you
    /// owe and the net, each in its own currency.
    /// </summary>
    public record PeopleResponse(
        IReadOnlyList<PersonMoney> Totals,
        IReadOnlyList<PersonSummaryResponse> People,
        int Overdue);

    public enum PersonEventKind
    {
        /// <summary>You lent them money (a debt owed to you began).</summary>
        Lent,

        /// <summary>You borrowed from them.</summary>
        Borrowed,

        /// <summary>They paid you back.</summary>
        RepaidToYou,

        /// <summary>You paid them back.</summary>
        YouRepaid,

        /// <summary>Money you paid them that is not a loan: a gift, support, a payment.</summary>
        Gave,

        /// <summary>Money they paid you that is not a loan.</summary>
        Received
    }

    /// <summary>
    /// One line of a person's history. A loan carries its debt; a
    /// repayment its debt and payment; money given or received its
    /// entry (which can be turned into a loan). StillOwedBefore is set on
    /// a loan made while they still owed you from before.
    /// </summary>
    public record PersonEventResponse(
        DateOnly Date,
        PersonEventKind Kind,
        decimal Amount,
        Currency Currency,
        string Title,
        string? Detail,
        int? DebtId,
        int? PaymentId,
        int? TransactionId,
        bool StillOwedBefore,
        string? Notes);

    /// <summary>
    /// A person's page: where they stand, their loans (each with its
    /// terms) and their history, newest first.
    /// </summary>
    public record PersonLedgerResponse(
        PersonSummaryResponse Person,
        IReadOnlyList<DebtResponse> Debts,
        IReadOnlyList<PersonEventResponse> Timeline);

    /// <summary>
    /// Lend or Borrow from quick add: a person (by id, or by name, found
    /// or added, so the phone can name someone new offline), the amount,
    /// the account it moved through (none when the ledger already has
    /// it) and an optional due date. It becomes an informal debt.
    /// </summary>
    public class LendRequest
    {
        /// <summary>IOwe is borrowing; OwedToMe is lending.</summary>
        public DebtDirection Direction { get; set; } = DebtDirection.OwedToMe;

        public int? CounterpartyId { get; set; }

        public string? Name { get; set; }

        public decimal Amount { get; set; }

        /// <summary>The account the money left (lending) or arrived in (borrowing); null when the ledger already has it.</summary>
        public int? AccountId { get; set; }

        /// <summary>Used only when there is no account; otherwise the account's currency.</summary>
        public Currency? Currency { get; set; }

        public DateOnly Date { get; set; }

        public DateOnly? DueDate { get; set; }

        public string? Notes { get; set; }
    }

    /// <summary>
    /// "Record repayment" on a person: what came back (or went back) in
    /// one currency, spread over their open debts that way, oldest first.
    /// </summary>
    public class PersonRepayRequest
    {
        /// <summary>OwedToMe: they paid you. IOwe: you paid them.</summary>
        public DebtDirection Direction { get; set; } = DebtDirection.OwedToMe;

        public Currency Currency { get; set; }

        public decimal Amount { get; set; }

        public int? AccountId { get; set; }

        public DateOnly Date { get; set; }

        public string? Notes { get; set; }
    }

    /// <summary>A reminder to ask for repayment on a day; null clears it.</summary>
    public class PersonReminderRequest
    {
        public DateOnly? On { get; set; }
    }

    /// <summary>
    /// The answer to a lend, borrow, repayment or reminder: what was
    /// done, a gentle note when there is one (lending again to someone
    /// who still owes you), and the person as they now stand.
    /// </summary>
    public record PeopleChangeResponse(string Message, string? Note, PersonLedgerResponse Person);

    public enum GiftOrLoanAnswer
    {
        Gift,
        Loan
    }

    /// <summary>
    /// "Was this a gift or a loan?", asked after an expense when the same
    /// person has been paid several times lately and has no loan open.
    /// </summary>
    public record GiftOrLoanAsk(
        int TransactionId,
        int CounterpartyId,
        string Name,
        int Count,
        int Days,
        decimal Amount,
        Currency Currency,
        string Text);

    public class GiftOrLoanRequest
    {
        public int TransactionId { get; set; }

        public GiftOrLoanAnswer Answer { get; set; }

        /// <summary>For a loan: when it should be paid back. Optional.</summary>
        public DateOnly? DueDate { get; set; }
    }

    /// <summary>The words People uses on the website and the phone alike.</summary>
    public static class People
    {
        /// <summary>The payment that makes the question come up: the third in sixty days.</summary>
        public const int AskAfterPayments = 3;

        public const int AskWindowDays = 60;

        /// <summary>After "Gift", the question waits this long for that person.</summary>
        public const int QuietDaysAfterGift = 90;

        public static string Standing(PersonStanding s) => s switch
        {
            PersonStanding.OwesYou => "owes you",
            PersonStanding.YouOwe => "you owe",
            PersonStanding.BothWays => "both ways",
            _ => "settled"
        };

        /// <summary>
        /// Lending again to someone who still owes you, in Appendix A's
        /// tone: the number, what it comes to, no judgement.
        /// </summary>
        public static string LendAgain(string name, string stillOwed, string wouldOwe) =>
            $"{name} still owes you {stillOwed} from before. With this, they would owe you {wouldOwe}.";

        /// <summary>The short form, shown before saving.</summary>
        public static string StillOwes(string name, string stillOwed) =>
            $"{name} still owes you {stillOwed} from before. This adds to it.";

        public static string Ordinal(int n) => n switch
        {
            1 => "first",
            2 => "second",
            3 => "third",
            4 => "fourth",
            5 => "fifth",
            6 => "sixth",
            7 => "seventh",
            8 => "eighth",
            9 => "ninth",
            10 => "tenth",
            _ => $"{n}th"
        };

        public static string Ask(string name, int count, int days) =>
            $"This is the {Ordinal(count)} payment to {name} in {days} days. Was this a gift or a loan?";
    }
}
