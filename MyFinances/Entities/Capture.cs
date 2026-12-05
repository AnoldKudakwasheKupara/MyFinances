namespace MyFinances.Entities
{
    /// <summary>
    /// A regular entry: salary, rent, a subscription, regular support.
    /// It is a template, never posted on its own: when <see cref="NextDate"/>
    /// comes it waits as a pending item until the person confirms it (as
    /// it is or changed), or skips it. Confirming writes one ledger row
    /// that carries <see cref="Transaction.RecurringEntryId"/> and the
    /// occurrence's date, so the same occurrence is never posted twice.
    /// Unlike a bill it can be income, an expense or a transfer.
    /// </summary>
    public class RecurringEntry : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        public TransactionType Type { get; set; }

        /// <summary>In the account's currency.</summary>
        public decimal Amount { get; set; }

        public int AccountId { get; set; }

        public Account? Account { get; set; }

        /// <summary>A transfer's destination.</summary>
        public int? ToAccountId { get; set; }

        public Account? ToAccount { get; set; }

        public int? CategoryId { get; set; }

        public Category? Category { get; set; }

        /// <summary>Who pays (income) or is paid (expense).</summary>
        public int? CounterpartyId { get; set; }

        public Counterparty? Party { get; set; }

        /// <summary>Who in the household spends it; expenses only.</summary>
        public int? SpenderId { get; set; }

        public HouseholdMember? Spender { get; set; }

        public int? ProjectId { get; set; }

        public Project? Project { get; set; }

        public Frequency Frequency { get; set; } = Frequency.Monthly;

        /// <summary>Every how many periods: 2 with weekly is fortnightly.</summary>
        public int Every { get; set; } = 1;

        /// <summary>The earliest occurrence not yet confirmed or skipped.</summary>
        public DateOnly NextDate { get; set; }

        /// <summary>The last date it can fall on; empty for no end.</summary>
        public DateOnly? EndDate { get; set; }

        public bool IsActive { get; set; } = true;

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// One upload or paste of a statement. Its rows wait in review; none
    /// is written to the ledger until the person posts it.
    /// </summary>
    public class ImportBatch : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>The file's name, or "Pasted statement".</summary>
        public string Source { get; set; } = string.Empty;

        public ImportKind Kind { get; set; }

        /// <summary>The account the rows go to unless a row says otherwise.</summary>
        public int? AccountId { get; set; }

        public Account? Account { get; set; }

        /// <summary>The column names read from the file, as JSON; empty for a paste.</summary>
        public string? Headers { get; set; }

        /// <summary>The column mapping used, as JSON, also offered for the next file with the same columns.</summary>
        public string? Mapping { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }

        public List<ImportRow> Rows { get; set; } = new();
    }

    /// <summary>
    /// A row read from a statement, with what the rules and the person
    /// made of it. Posting it writes a ledger row and keeps its id.
    /// </summary>
    public class ImportRow : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int BatchId { get; set; }

        public ImportBatch? Batch { get; set; }

        /// <summary>The row's place in the file, from 1.</summary>
        public int Line { get; set; }

        /// <summary>The text as read, for the person to check against.</summary>
        public string Raw { get; set; } = string.Empty;

        public DateOnly? Date { get; set; }

        public string Description { get; set; } = string.Empty;

        /// <summary>Always positive; <see cref="Type"/> says which way.</summary>
        public decimal? Amount { get; set; }

        public TransactionType Type { get; set; } = TransactionType.Expense;

        public Currency? Currency { get; set; }

        public int? AccountId { get; set; }

        public Account? Account { get; set; }

        public int? CategoryId { get; set; }

        public Category? Category { get; set; }

        public int? CounterpartyId { get; set; }

        public Counterparty? Party { get; set; }

        /// <summary>The payer or payee's name as read, found or added when the row is posted.</summary>
        public string? Payer { get; set; }

        /// <summary>For a balances sheet: the balance the account held.</summary>
        public decimal? Balance { get; set; }

        public ImportRowStatus Status { get; set; } = ImportRowStatus.Waiting;

        /// <summary>Why it cannot be posted yet, or a note from reading it.</summary>
        public string? Problem { get; set; }

        /// <summary>An entry already in the ledger on the same day, for the same amount and account.</summary>
        public int? DuplicateOfId { get; set; }

        /// <summary>The rule that filled the payer and category, if any.</summary>
        public int? RuleId { get; set; }

        /// <summary>The ledger row it became.</summary>
        public int? TransactionId { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// "When the description contains X, set the payer or payee and the
    /// category." Learned when the person corrects an imported row or an
    /// entry, and editable on the rules page.
    /// </summary>
    public class MatchRule : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>Matched without regard to case.</summary>
        public string Contains { get; set; } = string.Empty;

        public int? CounterpartyId { get; set; }

        public Counterparty? Party { get; set; }

        public int? CategoryId { get; set; }

        public Category? Category { get; set; }

        /// <summary>True when the app made it from an edit, false when typed on the rules page.</summary>
        public bool Learned { get; set; }

        /// <summary>How many rows it has filled.</summary>
        public int Used { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// One field of a ledger row changed: who, when, and the value before
    /// and after, as shown and in a form that can be put back. Rows made
    /// by the same save share a <see cref="Batch"/>, which is what Undo
    /// takes back. A "Created" row marks how the entry was made.
    /// </summary>
    public class TransactionChange : IUserOwned
    {
        public long Id { get; set; }

        public int UserId { get; set; }

        public int TransactionId { get; set; }

        public Guid Batch { get; set; }

        public DateTime ChangedAt { get; set; }

        /// <summary>"website", "phone", "import", "undo" or "recurring".</summary>
        public string ChangedBy { get; set; } = string.Empty;

        /// <summary>The field's name, as in <c>TransactionChanges.Fields</c>, or "Created".</summary>
        public string Field { get; set; } = string.Empty;

        public string? OldValue { get; set; }

        public string? NewValue { get; set; }

        /// <summary>The earlier value in invariant form (an id, a date, a number), for Undo.</summary>
        public string? OldRaw { get; set; }
    }
}
