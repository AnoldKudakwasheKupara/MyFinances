using System.ComponentModel.DataAnnotations;

namespace MyFinances.Entities
{
    /// <summary>
    /// The currencies MyFinances keeps accounts in. Stored by code, so
    /// the database reads USD rather than 0.
    /// </summary>
    public enum Currency
    {
        USD,
        ZWG,
        ZAR,
        GBP,
        EUR
    }

    public enum AccountType
    {
        [Display(Name = "Bank account")]
        Bank,

        [Display(Name = "Mobile money")]
        MobileMoney,

        [Display(Name = "Cash wallet")]
        Cash,

        [Display(Name = "Savings account")]
        Savings,

        [Display(Name = "Investment account")]
        Investment,

        [Display(Name = "Other")]
        Other
    }

    public enum CategoryKind
    {
        Income,
        Expense
    }

    public enum TransactionType
    {
        Income,

        Expense,

        Transfer,

        /// <summary>
        /// Principal coming into an account from a debt: money borrowed,
        /// or a repayment from someone who owes you. Written only by the
        /// debt module; it moves the balance but is not income.
        /// </summary>
        [Display(Name = "Debt received")]
        DebtIn,

        /// <summary>
        /// Principal leaving an account for a debt: repaying what you
        /// owe, or lending money out. Not an expense.
        /// </summary>
        [Display(Name = "Debt paid")]
        DebtOut
    }

    public enum BudgetPeriod
    {
        Monthly,
        Quarterly,
        Yearly
    }

    public enum GoalStatus
    {
        Active,
        Achieved,
        Paused,
        Cancelled
    }

    /// <summary>
    /// What a goal is for. An emergency fund sits first by default and
    /// its target follows months of essential spending; a sinking fund
    /// has a due date and a monthly set-aside worked out from it.
    /// </summary>
    public enum GoalKind
    {
        Standard,

        [Display(Name = "Emergency fund")]
        Emergency,

        [Display(Name = "Sinking fund")]
        SinkingFund
    }

    public enum DebtDirection
    {
        [Display(Name = "Money I owe")]
        IOwe,

        [Display(Name = "Money owed to me")]
        OwedToMe
    }

    public enum DebtType
    {
        [Display(Name = "Bank loan")]
        BankLoan,

        [Display(Name = "Personal loan")]
        PersonalLoan,

        Mortgage,

        [Display(Name = "Credit card")]
        CreditCard,

        [Display(Name = "Hire purchase")]
        HirePurchase,

        [Display(Name = "Family or friend")]
        Informal,

        Other
    }

    public enum DebtStatus
    {
        Active,

        Settled,

        [Display(Name = "Written off")]
        WrittenOff
    }

    public enum Frequency
    {
        Weekly,
        Monthly,
        Quarterly,
        Yearly
    }

    public enum BillType
    {
        Rent,

        Utilities,

        Internet,

        Insurance,

        [Display(Name = "Software subscription")]
        Software,

        [Display(Name = "Loan repayment")]
        LoanRepayment,

        Other
    }

    public enum HoldingKind
    {
        Asset,
        Liability
    }

    public enum HoldingCategory
    {
        Property,

        Vehicle,

        Electronics,

        [Display(Name = "Business interest")]
        BusinessInterest,

        Investment,

        [Display(Name = "Other possession")]
        OtherPossession,

        Loan,

        [Display(Name = "Outstanding debt")]
        OutstandingDebt,

        [Display(Name = "Other obligation")]
        OtherObligation
    }

    public enum ThemePreference
    {
        Light,
        Dark,
        System
    }

    public enum DashboardPeriod
    {
        [Display(Name = "This month")]
        ThisMonth,

        [Display(Name = "Last month")]
        LastMonth,

        [Display(Name = "This quarter")]
        ThisQuarter,

        [Display(Name = "This year")]
        ThisYear,

        [Display(Name = "This financial year")]
        FinancialYear
    }

    /// <summary>Who a payer or payee is. Only a label: it changes no figure.</summary>
    public enum CounterpartyKind
    {
        Person,
        Employer,
        Organisation,

        [Display(Name = "Shop or business")]
        Merchant
    }

    /// <summary>
    /// The headline buckets spending falls into. A fixed list, so
    /// reports can always compare like with like; the categories inside
    /// each stay the person's own.
    /// </summary>
    public enum CategoryGroup
    {
        Needs,

        [Display(Name = "Household and children")]
        Household,

        Giving,

        [Display(Name = "Family support")]
        FamilySupport,

        Wants,

        [Display(Name = "Savings and investing")]
        SavingsInvesting,

        [Display(Name = "Debt repayment")]
        DebtRepayment,

        Other
    }

    /// <summary>
    /// Someone in the household whose spending is recorded. Every
    /// person has one account holder, themselves; the rest are only
    /// labels and change no figure.
    /// </summary>
    public enum HouseholdRole
    {
        [Display(Name = "Account holder")]
        AccountHolder,

        Partner,

        Child,

        Other
    }

    /// <summary>How a plan line's amount is set: a fixed amount, or a percent of income.</summary>
    public enum PlanLineMode
    {
        Fixed,

        [Display(Name = "Percent of income")]
        PercentOfIncome
    }

    /// <summary>
    /// How spending on a line usually happens, which decides how it is
    /// projected to the end of the cycle: fixed costs (rent) are the
    /// planned amount, variable ones (groceries) follow the pace so far,
    /// lumpy ones (repairs, gifts) are not projected.
    /// </summary>
    public enum PlanLineBehaviour
    {
        Fixed,
        Variable,
        Lumpy
    }

    /// <summary>A line against its plan: within it, above it but within its ceiling, or above both.</summary>
    public enum PlanLineStatus
    {
        [Display(Name = "On track")]
        OnTrack,

        Stretch,

        Over
    }

    /// <summary>The plain answer to "is my plan ok this cycle?".</summary>
    public enum PlanVerdict
    {
        [Display(Name = "On track")]
        OnTrack,

        [Display(Name = "At risk")]
        AtRisk,

        [Display(Name = "Off plan")]
        OffPlan
    }

    /// <summary>
    /// How often a standing arrangement with someone is paid: each pay
    /// cycle, each school term (a third of the year), each year, or case
    /// by case from the buffer (the amount is the usual most per request).
    /// </summary>
    public enum ArrangementFrequency
    {
        Monthly,

        [Display(Name = "Per term")]
        PerTerm,

        Yearly,

        [Display(Name = "Case by case")]
        CaseByCase
    }

    /// <summary>
    /// Where money coming in comes from. It sets the words the plan uses
    /// and how sure the money is by default; the figures follow "how sure"
    /// and how often, never the kind on its own.
    /// </summary>
    public enum IncomeKind
    {
        Job,

        [Display(Name = "Own business")]
        Business,

        [Display(Name = "Side work or gigs")]
        Casual,

        [Display(Name = "Pocket money or allowance")]
        Allowance,

        [Display(Name = "Help from family or friends")]
        Support,

        [Display(Name = "Grant, bursary, pension or benefit")]
        Benefit,

        [Display(Name = "Rent, interest or investments")]
        Investment,

        Other
    }

    /// <summary>
    /// How often money comes in. The plan is monthly: weekly counts as
    /// 52 ÷ 12 weeks a month and every two weeks as 26 ÷ 12. Money that
    /// comes whenever (Irregular) has no expected amount and is never
    /// counted on; it shows as extra when it arrives.
    /// </summary>
    public enum IncomeFrequency
    {
        Weekly,

        [Display(Name = "Every two weeks")]
        Fortnightly,

        Monthly,

        [Display(Name = "Every three months")]
        Quarterly,

        Yearly,

        [Display(Name = "Whenever it comes")]
        Irregular
    }

    /// <summary>
    /// What covered spending beyond a line's limit: another line with room
    /// (a move), a savings goal such as the emergency fund (a withdrawal
    /// from it), or the next cycle's plan (borrowed from that cycle's line).
    /// </summary>
    public enum DrawdownSource
    {
        [Display(Name = "Another line")]
        Line,

        [Display(Name = "A savings goal")]
        Goal,

        [Display(Name = "Next cycle's plan")]
        NextCycle
    }

    /// <summary>When a change to the plan starts. Cycles already gone never change.</summary>
    public enum PlanStart
    {
        [Display(Name = "From this cycle")]
        ThisCycle,

        [Display(Name = "From the next cycle")]
        NextCycle,

        [Display(Name = "From a date I choose")]
        OnDate
    }

    /// <summary>Where a project stands. Only active ones are offered in quick add.</summary>
    public enum ProjectStatus
    {
        Planning,

        Active,

        Paused,

        Done
    }

    /// <summary>
    /// A personal project only spends. A business project also takes
    /// sales in, so it shows a result; what the owner takes out is a
    /// transfer and counts as neither.
    /// </summary>
    public enum ProjectKind
    {
        Personal,

        Business
    }

    /// <summary>
    /// Whether spending was planned, unplanned or on impulse: an optional
    /// tag the person chooses, used only in reviews and the intent report.
    /// Stored only as chosen; nothing is assumed. In a request, None takes
    /// the tag off and an empty value leaves the entry as it was.
    /// </summary>
    public enum TransactionIntent
    {
        None = 0,

        Planned = 1,

        Unplanned = 2,

        Impulse = 3
    }
    /// <summary>
    /// What an import holds: entries (a statement or a transactions sheet),
    /// or balances (one row per account, offered as the starting position).
    /// </summary>
    public enum ImportKind
    {
        Transactions = 0,

        Balances = 1,

        Pasted = 2
    }

    /// <summary>Where an imported row stands in review. Nothing is posted until the person says so.</summary>
    public enum ImportRowStatus
    {
        Waiting = 0,

        Posted = 1,

        Skipped = 2
    }

    /// <summary>
    /// Whether a plan line or a goal shows in the shared household view.
    /// Private until the owner shares it: nothing is shared by default.
    /// </summary>
    public enum ShareVisibility
    {
        Private = 0,

        Shared = 1
    }

    /// <summary>
    /// Where a household share stands. Invited until the partner accepts
    /// the link; Active while they can see the shared view; Revoked when
    /// the owner stops it; Left when the partner leaves or closes their
    /// account. Only Active gives access.
    /// </summary>
    public enum ShareStatus
    {
        Invited = 0,

        Active = 1,

        Revoked = 2,

        Left = 3
    }
}
