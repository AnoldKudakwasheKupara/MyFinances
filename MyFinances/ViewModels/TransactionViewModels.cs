using System.ComponentModel.DataAnnotations;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.ViewModels
{
    public class TransactionFormViewModel
    {
        public int? Id { get; set; }

        public TransactionType Type { get; set; } = TransactionType.Expense;

        public DateOnly Date { get; set; } = UserPreferences.Today;

        [Required]
        [StringLength(200)]
        public string Description { get; set; } = string.Empty;

        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal Amount { get; set; }

        [Display(Name = "Account")]
        public int AccountId { get; set; }

        [Display(Name = "To account")]
        public int? ToAccountId { get; set; }

        /// <summary>Shown beside the amount while no account is chosen (accounts are optional).</summary>
        public Currency ReportingCurrency { get; set; }

        /// <summary>Entries per category over the last 90 days, so the most used categories become the first tiles.</summary>
        public Dictionary<int, int> CategoryUse { get; set; } = new();

        [Display(Name = "Amount received")]
        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter the amount that arrived.")]
        public decimal? ToAmount { get; set; }

        [Display(Name = "Category")]
        public int? IncomeCategoryId { get; set; }

        [Display(Name = "Category")]
        public int? ExpenseCategoryId { get; set; }

        /// <summary>Who paid or was paid, by name: an existing one, or a new one added on save.</summary>
        [Display(Name = "Paid to or received from")]
        [StringLength(100)]
        public string? Counterparty { get; set; }

        /// <summary>Who in the household spent it; expenses only. Empty: not recorded.</summary>
        [Display(Name = "Spent by")]
        public int? SpenderId { get; set; }

        /// <summary>Someone not on the list yet, by name: added to the household on save. Wins over SpenderId.</summary>
        [Display(Name = "Name of the person who spent it")]
        [StringLength(100)]
        public string? SpenderName { get; set; }

        /// <summary>The project it belongs to: spending, or a business project's sales. Empty: none.</summary>
        [Display(Name = "Project")]
        public int? ProjectId { get; set; }

        /// <summary>Planned, unplanned or impulse; expenses only, optional. Empty: not tagged.</summary>
        [Display(Name = "Was it planned?")]
        public TransactionIntent? Intent { get; set; }

        /// <summary>For an expense to someone with a standing arrangement: a request outside it.</summary>
        [Display(Name = "Outside the usual arrangement")]
        public bool OutsideArrangement { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        [Display(Name = "Receipt")]
        public IFormFile? Receipt { get; set; }

        /// <summary>Lend or Borrow (type DebtOut or DebtIn): when it should be paid back. Optional.</summary>
        [Display(Name = "Due date")]
        public DateOnly? DueDate { get; set; }

        /// <summary>Lend or Borrow: the account the money moved through; empty when the ledger already has it.</summary>
        [Display(Name = "Account")]
        public int? LendAccountId { get; set; }

        /// <summary>Lend or Borrow without an account: the currency.</summary>
        [Display(Name = "Currency")]
        public Currency? LendCurrency { get; set; }

        /// <summary>People who still owe you, by name in capitals, for the gentle note before lending again.</summary>
        public Dictionary<string, List<string>> StillOwes { get; set; } = new();

        /// <summary>Lend (DebtOut) or Borrow (DebtIn): these become a debt, not a ledger entry of their own.</summary>
        public bool IsLendOrBorrow => Type is TransactionType.DebtOut or TransactionType.DebtIn;

        public MyFinances.Contracts.LendRequest ToLendRequest() => new()
        {
            Direction = Type == TransactionType.DebtOut ? DebtDirection.OwedToMe : DebtDirection.IOwe,
            Name = Counterparty,
            Amount = Amount,
            AccountId = LendAccountId,
            Currency = LendCurrency,
            Date = Date,
            DueDate = DueDate,
            Notes = Notes
        };

        public bool RemoveReceipt { get; set; }

        public string? ExistingReceiptName { get; set; }

        public List<Account> Accounts { get; set; } = new();

        public List<Category> IncomeCategories { get; set; } = new();

        public List<Category> ExpenseCategories { get; set; } = new();

        /// <summary>Names offered as the person types, most used first.</summary>
        public List<string> CounterpartyNames { get; set; } = new();

        /// <summary>The household, account holder first, for "Spent by".</summary>
        public List<MyFinances.Contracts.MemberResponse> Members { get; set; } = new();

        /// <summary>Projects not done yet, and the entry's own, for the project picker.</summary>
        public List<Project> Projects { get; set; } = new();

        /// <summary>
        /// The intent last chosen for each expense category, so a new entry
        /// suggests it; a category never tagged has none.
        /// </summary>
        public Dictionary<int, TransactionIntent> IntentByCategory { get; set; } = new();

        /// <summary>Payees with a standing arrangement, by name in capitals: what is left inside it this period, for the "outside" tap.</summary>
        public Dictionary<string, ArrangementHint> Arrangements { get; set; } = new();

        public TransactionInput ToInput() => new()
        {
            Type = Type,
            Date = Date,
            Description = Description,
            Amount = Amount,
            AccountId = AccountId,
            ToAccountId = Type == TransactionType.Transfer ? ToAccountId : null,
            ToAmount = Type == TransactionType.Transfer ? ToAmount : null,
            CategoryId = Type switch
            {
                TransactionType.Income => IncomeCategoryId,
                TransactionType.Expense => ExpenseCategoryId,
                _ => null
            },
            Counterparty = Type is TransactionType.Income or TransactionType.Expense ? Counterparty : null,
            // A typed name is found or added by the household service; it takes the place of the picked person.
            SpenderId = Type == TransactionType.Expense && string.IsNullOrWhiteSpace(SpenderName) ? SpenderId : null,
            Spender = Type == TransactionType.Expense ? SpenderName : null,
            OutsideArrangement = Type == TransactionType.Expense ? OutsideArrangement : null,
            // The form always says: none picked takes it off its project.
            ProjectId = Type is TransactionType.Income or TransactionType.Expense ? ProjectId ?? 0 : null,
            // The form always shows the tag, so none picked takes it off.
            Intent = Type == TransactionType.Expense ? Intent ?? TransactionIntent.None : null,
            Notes = Notes
        };
    }

    /// <summary>What the transaction form needs to offer the "outside the usual arrangement" tap.</summary>
    public record ArrangementHint(string Name, string Currency, decimal Left, string Summary, string Period);

    public class TransactionsIndexViewModel
    {
        public TransactionFilter Filter { get; init; } = new();

        public PagedResult<Transaction> Results { get; init; } = new();

        public List<Account> Accounts { get; init; } = new();

        /// <summary>Entries still on the old hidden "No account", waiting to be moved to a real one.</summary>
        public int UnassignedCount { get; init; }

        public List<Category> Categories { get; init; } = new();

        public Currency ReportingCurrency { get; init; }

        public decimal TotalIn { get; init; }

        public decimal TotalOut { get; init; }

        public int Unconverted { get; init; }

        public bool HasAccounts { get; init; }

        /// <summary>For the project filter.</summary>
        public List<Project> Projects { get; init; } = new();

        /// <summary>Set when the list shows one payer or payee's entries only.</summary>
        public string? CounterpartyName { get; init; }

        /// <summary>The household, for the "Spent by" filter.</summary>
        public List<MyFinances.Contracts.MemberResponse> Members { get; init; } = new();
    }
}
