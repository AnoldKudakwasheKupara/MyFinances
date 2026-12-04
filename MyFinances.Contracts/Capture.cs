using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Regular entries ----------

    /// <summary>
    /// A regular entry (salary, rent, a subscription, regular support).
    /// It is never posted on its own: from NextDate it is pending until
    /// confirmed or skipped. IsDue is true from that day; DueCount says
    /// how many occurrences are waiting, up to today. Schedule is the
    /// frequency in words ("Every 2 weeks").
    /// </summary>
    public record RecurringEntryResponse(
        int Id,
        string Name,
        TransactionType Type,
        decimal Amount,
        Currency Currency,
        int AccountId,
        string? AccountName,
        int? ToAccountId,
        string? ToAccountName,
        int? CategoryId,
        string? CategoryName,
        string? CategoryIcon,
        int? CounterpartyId,
        string? CounterpartyName,
        int? SpenderId,
        string? SpenderName,
        int? ProjectId,
        string? ProjectName,
        Frequency Frequency,
        int Every,
        string Schedule,
        DateOnly NextDate,
        DateOnly? EndDate,
        bool IsActive,
        string? Notes,
        bool IsDue,
        int DaysUntil,
        int DueCount);

    /// <summary>
    /// What is waiting: Due (from their date, oldest first) and ComingUp
    /// (the next seven days). Count is the number due, for the badge.
    /// </summary>
    public record RecurringPendingResponse(
        IReadOnlyList<RecurringEntryResponse> Due,
        IReadOnlyList<RecurringEntryResponse> ComingUp,
        int Count);

    /// <summary>A new regular entry or the new state of one.</summary>
    public class RecurringEntryRequest
    {
        public string Name { get; set; } = string.Empty;

        public TransactionType Type { get; set; } = TransactionType.Expense;

        /// <summary>In the account's currency.</summary>
        public decimal Amount { get; set; }

        public int AccountId { get; set; }

        /// <summary>A transfer's destination.</summary>
        public int? ToAccountId { get; set; }

        public int? CategoryId { get; set; }

        public int? CounterpartyId { get; set; }

        /// <summary>Or by name: an existing payer or payee, else a new one.</summary>
        public string? Counterparty { get; set; }

        /// <summary>Who in the household spends it; expenses only.</summary>
        public int? SpenderId { get; set; }

        public int? ProjectId { get; set; }

        public Frequency Frequency { get; set; } = Frequency.Monthly;

        /// <summary>Every how many periods, 1 to 12: 2 with Weekly is fortnightly.</summary>
        public int Every { get; set; } = 1;

        public DateOnly NextDate { get; set; }

        public DateOnly? EndDate { get; set; }

        /// <summary>On a change only; a new entry is always active.</summary>
        public bool IsActive { get; set; } = true;

        public string? Notes { get; set; }
    }

    /// <summary>
    /// Confirming one occurrence, as it is or changed. Date is the
    /// occurrence the person meant: if the entry has moved on since
    /// (confirmed or skipped elsewhere), it is refused rather than landing
    /// on the next one. Empty fields keep the template's values. A repeat
    /// with the same ClientId is answered with the first entry.
    /// </summary>
    public class RecurringConfirmRequest
    {
        public DateOnly Date { get; set; }

        /// <summary>The ledger date; the occurrence's date when empty.</summary>
        public DateOnly? PostedOn { get; set; }

        public decimal? Amount { get; set; }

        public int? AccountId { get; set; }

        public int? CategoryId { get; set; }

        public int? CounterpartyId { get; set; }

        public string? Notes { get; set; }

        public Guid? ClientId { get; set; }
    }

    /// <summary>Skipping one occurrence; Date guards it as for confirming.</summary>
    public class RecurringSkipRequest
    {
        public DateOnly Date { get; set; }
    }

    /// <summary>What confirming or skipping did, and the entry as it now stands.</summary>
    public record RecurringDone(string Message, int? TransactionId, RecurringEntryResponse Entry);

    // ---------- Import ----------

    /// <summary>
    /// Which column (from 0) holds each field. Amount, or Debit (money
    /// out) and Credit (money in). PositiveIsIncome says which way a
    /// lone amount column goes: true for a bank statement where money out
    /// is negative, false for a list of spending in positive figures.
    /// DayFirst reads 03/04/2026 as 3 April.
    /// </summary>
    public class ImportMapping
    {
        public int? Date { get; set; }

        public int? Description { get; set; }

        public int? Amount { get; set; }

        public int? Debit { get; set; }

        public int? Credit { get; set; }

        public int? Currency { get; set; }

        public int? Account { get; set; }

        public int? Category { get; set; }

        public int? Payer { get; set; }

        /// <summary>A balances sheet's balance column.</summary>
        public int? Balance { get; set; }

        public bool PositiveIsIncome { get; set; } = true;

        public bool DayFirst { get; set; } = true;
    }

    /// <summary>
    /// One upload or paste, with its counts: Waiting (not posted yet),
    /// Posted, Skipped, Duplicates (waiting rows that look like an entry
    /// already in the ledger) and Problems (waiting rows that cannot be
    /// posted as they are). Headers and Mapping are for a file.
    /// </summary>
    public record ImportBatchResponse(
        int Id,
        string Source,
        ImportKind Kind,
        int? AccountId,
        string? AccountName,
        DateTime CreatedAt,
        int Waiting,
        int Posted,
        int Skipped,
        int Duplicates,
        int Problems,
        IReadOnlyList<string> Headers,
        ImportMapping? Mapping);

    /// <summary>
    /// A row in review. Amount is positive and Type says which way.
    /// DuplicateOfId points to an entry already in the ledger on the same
    /// day, for the same amount and account: it is flagged, never
    /// blocked. Problem says why it cannot be posted yet. RuleId is the
    /// rule that filled the payer and category.
    /// </summary>
    public record ImportRowResponse(
        int Id,
        int Line,
        string Raw,
        DateOnly? Date,
        string Description,
        decimal? Amount,
        TransactionType Type,
        Currency? Currency,
        int? AccountId,
        string? AccountName,
        int? CategoryId,
        string? CategoryName,
        int? CounterpartyId,
        string? CounterpartyName,
        decimal? Balance,
        ImportRowStatus Status,
        string? Problem,
        int? DuplicateOfId,
        string? DuplicateText,
        int? RuleId,
        int? TransactionId);

    public record ImportDetailsResponse(ImportBatchResponse Batch, IReadOnlyList<ImportRowResponse> Rows);

    /// <summary>A pasted statement: text from a bank or mobile-money message, one entry a line.</summary>
    public class ImportPasteRequest
    {
        public string Text { get; set; } = string.Empty;

        /// <summary>The account the entries belong to.</summary>
        public int? AccountId { get; set; }
    }

    /// <summary>
    /// A correction made in review. Empty fields leave the row as it is;
    /// Counterparty by name finds or adds one. Learn (on by default)
    /// remembers the payer and category for descriptions like this one.
    /// </summary>
    public class ImportRowRequest
    {
        public DateOnly? Date { get; set; }

        public string? Description { get; set; }

        public decimal? Amount { get; set; }

        public TransactionType? Type { get; set; }

        public int? AccountId { get; set; }

        /// <summary>0 takes the category off.</summary>
        public int? CategoryId { get; set; }

        /// <summary>0 takes the payer or payee off.</summary>
        public int? CounterpartyId { get; set; }

        public string? Counterparty { get; set; }

        /// <summary>True skips the row, false brings a skipped row back.</summary>
        public bool? Skip { get; set; }

        public bool Learn { get; set; } = true;
    }

    /// <summary>Posting rows: the ones given, or every waiting row with nothing to fix when empty.</summary>
    public class ImportPostRequest
    {
        public List<int> RowIds { get; set; } = new();

        /// <summary>Post rows flagged as possible duplicates too.</summary>
        public bool IncludeDuplicates { get; set; }
    }

    /// <summary>What posting did: how many went to the ledger and how many still wait.</summary>
    public record ImportPosted(string Message, int Posted, int Waiting);

    /// <summary>A balances sheet used as the starting position, on a date (today when empty).</summary>
    public class ImportBalancesRequest
    {
        public DateOnly? AsOf { get; set; }
    }

    // ---------- Match rules ----------

    /// <summary>"When the description contains X, set the payer or payee and the category."</summary>
    public record MatchRuleResponse(
        int Id,
        string Contains,
        int? CounterpartyId,
        string? CounterpartyName,
        int? CategoryId,
        string? CategoryName,
        bool Learned,
        int Used);

    public class MatchRuleRequest
    {
        public string Contains { get; set; } = string.Empty;

        public int? CounterpartyId { get; set; }

        /// <summary>Or by name: an existing payer or payee, else a new one.</summary>
        public string? Counterparty { get; set; }

        public int? CategoryId { get; set; }
    }

    // ---------- Edit history and undo ----------

    /// <summary>One field changed: by whom ("website", "phone", "import", "undo", "recurring"), when, and before and after.</summary>
    public record TransactionChangeResponse(
        DateTime ChangedAt,
        string ChangedBy,
        string Field,
        string Label,
        string? OldValue,
        string? NewValue);

    /// <summary>
    /// A ledger row's history, newest first. CanUndo is true while the
    /// last save can still be taken back; UndoText says what Undo does.
    /// </summary>
    public record TransactionHistoryResponse(
        int TransactionId,
        DateTime CreatedAt,
        string CreatedBy,
        IReadOnlyList<TransactionChangeResponse> Changes,
        bool CanUndo,
        string? UndoText);

    /// <summary>What Undo did: Deleted when it took back a new entry, otherwise the entry as it now stands.</summary>
    public record UndoResponse(string Message, bool Deleted, int TransactionId);

    // ---------- Unrecorded days ----------

    /// <summary>
    /// Days this cycle with no entries, counted from the cycle start (or
    /// the ledger start date, if later) to today. Dates lists them; Text
    /// says it in words, or is empty when every day has an entry.
    /// </summary>
    public record UnrecordedDays(int Count, int Days, DateOnly From, DateOnly To, IReadOnlyList<DateOnly> Dates, string? Text);

    public static class Capture
    {
        /// <summary>How long after a save Undo is offered, on the server's clock.</summary>
        public const int UndoMinutes = 10;

        /// <summary>How long the web notice and the phone toast show Undo.</summary>
        public const int UndoSeconds = 8;

        /// <summary>Pending regular entries look this many days ahead for "Coming up".</summary>
        public const int ComingUpDays = 7;

        /// <summary>The most rows one import reads.</summary>
        public const int MaxRows = 2000;

        public const string PendingHelp =
            "Regular entries wait here on their date. Nothing is recorded until you confirm it.";

        public const string ImportHelp =
            "Rows wait for your review. Nothing is added to your records until you post them.";

        public const string PasteHelp =
            "Paste the text of bank or mobile-money messages, one entry a line. The app never reads your messages itself.";

        public const string DuplicateText = "Looks like an entry you already have";

        public const string Masked = "••••";

        public static string Schedule(Frequency frequency, int every)
        {
            every = Math.Max(1, every);

            var unit = frequency switch
            {
                Frequency.Weekly => "week",
                Frequency.Quarterly => "quarter",
                Frequency.Yearly => "year",
                _ => "month"
            };

            if (every == 1)
                return frequency switch
                {
                    Frequency.Weekly => "Every week",
                    Frequency.Quarterly => "Every quarter",
                    Frequency.Yearly => "Every year",
                    _ => "Every month"
                };

            return frequency == Frequency.Weekly && every == 2 ? "Every 2 weeks (fortnightly)" : $"Every {every} {unit}s";
        }

        /// <summary>The words for a field in the edit history.</summary>
        public static string FieldLabel(string field) => field switch
        {
            "Created" => "Recorded",
            "Date" => "Date",
            "Type" => "Type",
            "Description" => "Description",
            "Amount" => "Amount",
            "AccountId" => "Account",
            "ToAccountId" => "To account",
            "ToAmount" => "Amount received",
            "CategoryId" => "Category",
            "CounterpartyId" => "Paid to or received from",
            "SpenderId" => "Spent by",
            "ProjectId" => "Project",
            "OutsideArrangement" => "Outside the usual arrangement",
            "Intent" => "Was it planned?",
            "Notes" => "Notes",
            _ => field
        };

        /// <summary>Who made a change, in words.</summary>
        public static string ByText(string changedBy) => changedBy switch
        {
            "website" => "on the website",
            "phone" => "on the phone",
            "import" => "from an import",
            "undo" => "by Undo",
            "recurring" => "from a regular entry",
            _ => changedBy
        };
    }
}
