using System.ComponentModel.DataAnnotations;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.ViewModels
{
    public class BudgetFormViewModel
    {
        public int? Id { get; set; }

        [StringLength(80)]
        [Display(Name = "Budget name")]
        public string? Name { get; set; }

        [Display(Name = "Category")]
        public int CategoryId { get; set; }

        [Display(Name = "Repeats")]
        public BudgetPeriod Period { get; set; } = BudgetPeriod.Monthly;

        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        [Display(Name = "Starts")]
        public DateOnly StartDate { get; set; } = Periods.MonthStart(UserPreferences.Today);

        [Display(Name = "Ends (optional)")]
        public DateOnly? EndDate { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }

        public List<Category> Categories { get; set; } = new();
    }

    public class BudgetsIndexViewModel
    {
        public DateOnly Month { get; init; }

        public List<BudgetStatus> Budgets { get; init; } = new();

        public UserSettings Settings { get; init; } = new();

        public bool AnyBudgets { get; init; }
    }

    public class BudgetDetailsViewModel
    {
        public Budget Budget { get; init; } = default!;

        public List<BudgetStatus> History { get; init; } = new();

        public UserSettings Settings { get; init; } = new();
    }
}

namespace MyFinances.ViewModels
{
    public class GoalFormViewModel
    {
        public int? Id { get; set; }

        [Required]
        [StringLength(80)]
        [Display(Name = "Goal")]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }

        [Display(Name = "Target amount")]
        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter a target above zero.")]
        public decimal TargetAmount { get; set; }

        public Currency Currency { get; set; }

        [Display(Name = "Target date")]
        public DateOnly? TargetDate { get; set; }

        [Display(Name = "Kept in account")]
        public int? AccountId { get; set; }

        public GoalStatus Status { get; set; } = GoalStatus.Active;

        public string Icon { get; set; } = "piggy-bank";

        [Display(Name = "Kind of goal")]
        public GoalKind? Kind { get; set; }

        /// <summary>A sinking fund's due date.</summary>
        [Display(Name = "Due date")]
        public DateOnly? DueDate { get; set; }

        [Display(Name = "Months of cover")]
        [Range(1, Contracts.Savings.MaxCoverMonths, ErrorMessage = "Pick from 1 to 24 months.")]
        public int? CoverMonths { get; set; }

        public List<Account> Accounts { get; set; } = new();

        /// <summary>For an emergency fund: the plan's monthly essentials, to suggest a target.</summary>
        public decimal Essentials { get; set; }

        public Currency EssentialsCurrency { get; set; }

        public static readonly IReadOnlyList<(string Icon, string Example)> Ideas =
        [
            ("shield-check", "Emergency Fund"),
            ("car-front", "Buying a Car"),
            ("house-heart", "Buying a House"),
            ("shop", "Business Capital"),
            ("mortarboard", "Education"),
            ("airplane", "Holiday"),
            ("bag-heart", "Personal Purchases"),
            ("piggy-bank", "Something else")
        ];

        /// <summary>The icons a goal may use: the ideas' and the sinking fund templates'.</summary>
        public static IEnumerable<string> Icons => Ideas.Select(i => i.Icon).Concat(Contracts.Savings.Templates.Select(t => t.Icon)).Distinct();

        /// <summary>Every icon with a name to pick it by.</summary>
        public static IEnumerable<(string Icon, string Name)> IconChoices =>
            Ideas.Select(i => (i.Icon, i.Example))
                .Concat(Contracts.Savings.Templates.Select(t => (t.Icon, t.Name)))
                .DistinctBy(i => i.Icon);
    }

    public class ContributionFormViewModel
    {
        public DateOnly Date { get; set; } = UserPreferences.Today;

        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal Amount { get; set; }

        /// <summary>Taking money back out of the goal.</summary>
        public bool Withdraw { get; set; }

        /// <summary>
        /// Where the money comes from (or goes back to). When given, a
        /// transfer to or from the goal's own account is recorded.
        /// </summary>
        [Display(Name = "Move money from")]
        public int? OtherAccountId { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }
    }

    public class GoalDetailsViewModel
    {
        public GoalProgress Progress { get; init; } = default!;

        public List<GoalContribution> Contributions { get; init; } = new();

        public ContributionFormViewModel Form { get; init; } = new();

        public List<Account> Accounts { get; init; } = new();

        public Contracts.GoalTimeline? Timeline { get; init; }

        public List<GoalTargetChange> TargetChanges { get; init; } = new();

        /// <summary>The payday saving transfer set up for this goal, if any.</summary>
        public Bill? PaydayBill { get; init; }

        /// <summary>For a sinking fund: the monthly set-aside, and whether it is due a review.</summary>
        public decimal? MonthlySetAside { get; init; }

        public bool NeedsReview { get; init; }

        /// <summary>For the emergency fund: what it holds in months of essentials, an estimate.</summary>
        public decimal? MonthsOfCover { get; init; }

        /// <summary>What has been taken from this goal to cover spending past a plan line.</summary>
        public List<Contracts.DrawdownResponse> Drawdowns { get; init; } = new();

        public PaydayFormViewModel Payday { get; init; } = new();

        /// <summary>Accounts a payday transfer can come from: active, in the goal's currency, not its own.</summary>
        public List<Account> FromAccounts { get; init; } = new();
    }

    /// <summary>The Save view on the website: the summary, and accounts extra income can move from.</summary>
    public class SavingsViewModel
    {
        public Contracts.SavingsResponse Summary { get; init; } = default!;

        public List<Account> Accounts { get; init; } = new();
    }

    /// <summary>Placing extra income on the website.</summary>
    public class AllocationFormViewModel
    {
        /// <summary>A goal, or empty for the buffer.</summary>
        public int? GoalId { get; set; }

        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal Amount { get; set; }

        public int? FromAccountId { get; set; }
    }

    /// <summary>Setting up a payday saving transfer on the website.</summary>
    public class PaydayFormViewModel
    {
        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal Amount { get; set; }

        [Display(Name = "From")]
        public int? FromAccountId { get; set; }

        [Display(Name = "Next payday")]
        public DateOnly NextDueDate { get; set; } = UserPreferences.Today;

        public Frequency Frequency { get; set; } = Frequency.Monthly;
    }
}

namespace MyFinances.ViewModels
{
    public class DebtFormViewModel
    {
        public int? Id { get; set; }

        public DebtDirection Direction { get; set; } = DebtDirection.IOwe;

        [Required]
        [StringLength(200)]
        public string Description { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        [Display(Name = "Lender or borrower")]
        public string Counterparty { get; set; } = string.Empty;

        [Display(Name = "Kind of debt")]
        public DebtType Type { get; set; } = DebtType.PersonalLoan;

        [Display(Name = "Original amount")]
        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal OriginalAmount { get; set; }

        public Currency Currency { get; set; }

        [Display(Name = "Start date")]
        public DateOnly StartDate { get; set; } = UserPreferences.Today;

        [Display(Name = "Due date")]
        public DateOnly? DueDate { get; set; }

        [Display(Name = "Interest rate (% a year)")]
        [Range(0, 1000)]
        public decimal? InterestRate { get; set; }

        [Display(Name = "Repayments")]
        public Frequency? RepaymentFrequency { get; set; }

        [Display(Name = "Repayment amount")]
        [Range(0, 9_999_999_999_999)]
        public decimal? RepaymentAmount { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        public DebtStatus Status { get; set; } = DebtStatus.Active;

        /// <summary>
        /// On a new debt only: the account the borrowed money arrived in,
        /// or the lent money left from. Leave empty if that is already in
        /// the ledger or the debt is older than your records.
        /// </summary>
        [Display(Name = "Money moved through")]
        public int? DisbursementAccountId { get; set; }

        public List<Account> Accounts { get; set; } = new();
    }

    public class DebtPaymentFormViewModel
    {
        public DateOnly Date { get; set; } = UserPreferences.Today;

        [Range(0, 9_999_999_999_999)]
        public decimal Principal { get; set; }

        [Range(0, 9_999_999_999_999)]
        public decimal Interest { get; set; }

        [Display(Name = "Account")]
        public int? AccountId { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }
    }

    public class DebtsIndexViewModel
    {
        public List<DebtStanding> IOwe { get; init; } = new();

        public List<DebtStanding> OwedToMe { get; init; } = new();

        public ConvertedTotal TotalIOwe { get; init; } = new();

        public ConvertedTotal TotalOwedToMe { get; init; } = new();
    }

    public class DebtDetailsViewModel
    {
        public DebtStanding Standing { get; init; } = default!;

        public List<DebtPayment> Payments { get; init; } = new();

        public List<Transaction> Opening { get; init; } = new();

        public DebtPaymentFormViewModel Form { get; init; } = new();

        public List<Account> Accounts { get; init; } = new();
    }
}

namespace MyFinances.ViewModels
{
    public class BillFormViewModel
    {
        public int? Id { get; set; }

        [Required]
        [StringLength(80)]
        [Display(Name = "Bill")]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Kind of bill")]
        public BillType Type { get; set; } = BillType.Utilities;

        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter an amount above zero.")]
        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        [Display(Name = "Category")]
        public int CategoryId { get; set; }

        [Display(Name = "Usually paid from")]
        public int? AccountId { get; set; }

        [Display(Name = "Repeats")]
        public Frequency Frequency { get; set; } = Frequency.Monthly;

        [Display(Name = "Next due")]
        public DateOnly NextDueDate { get; set; } = UserPreferences.Today;

        [Range(0, 60)]
        [Display(Name = "Remind me (days before)")]
        public int ReminderDays { get; set; } = 3;

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;

        [StringLength(500)]
        public string? Notes { get; set; }

        public List<Category> Categories { get; set; } = new();

        public List<Account> Accounts { get; set; } = new();
    }

    public class BillPaymentFormViewModel
    {
        [Display(Name = "Paid on")]
        public DateOnly PaidDate { get; set; } = UserPreferences.Today;

        [Range(0.01, 9_999_999_999_999, ErrorMessage = "Enter the amount paid.")]
        public decimal Amount { get; set; }

        [Display(Name = "Paid from")]
        public int? AccountId { get; set; }

        [Display(Name = "Record the expense in my transactions")]
        public bool RecordExpense { get; set; } = true;

        [StringLength(500)]
        public string? Notes { get; set; }
    }

    public class BillDetailsViewModel
    {
        public BillStatus Status { get; init; } = default!;

        public List<BillPayment> Payments { get; init; } = new();

        public BillPaymentFormViewModel Form { get; init; } = new();

        public List<Account> Accounts { get; init; } = new();
    }
}
