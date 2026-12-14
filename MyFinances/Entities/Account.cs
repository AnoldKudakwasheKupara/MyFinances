using MyFinances.Data;

namespace MyFinances.Entities
{
    /// <summary>
    /// Somewhere money is kept. The balance is never stored: it is the
    /// opening balance plus everything in the ledger since, worked out
    /// by <see cref="Services.BalanceService"/>.
    /// </summary>
    public class Account : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        /// <summary>
        /// An id the Android app makes when it records this offline, so
        /// a save it repeats after a dropped connection is kept once.
        /// Empty for anything made on the website.
        /// </summary>
        public Guid? ClientId { get; set; }

        public ApplicationUser? User { get; set; }

        public string Name { get; set; } = string.Empty;

        public AccountType Type { get; set; }

        public Currency Currency { get; set; }

        public decimal OpeningBalance { get; set; }

        public DateOnly OpeningDate { get; set; }

        public string? Description { get; set; }

        public bool IsArchived { get; set; }

        /// <summary>
        /// Made quietly when an entry is saved with no account, so the
        /// ledger always has somewhere to put it. Never shown in the account
        /// lists, net worth or balance report, and never asked for.
        /// </summary>
        public bool IsAutomatic { get; set; }

        /// <summary>
        /// Made for a saving goal the first time money was moved into it
        /// (see GoalService). Its money is set aside, not available, so it
        /// is left out of the Accounts list and its totals and shown on
        /// the goal instead. It still counts in net worth and saving.
        /// </summary>
        public bool IsForGoal { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }

    public class Category : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        public CategoryKind Kind { get; set; }

        /// <summary>
        /// The headline group of an expense category, once the person has
        /// chosen or confirmed it. Empty means it is still guessed from the
        /// name (see CategoryGroups.Of).
        /// </summary>
        public CategoryGroup? Group { get; set; }

        /// <summary>A Bootstrap Icons name, such as "cart".</summary>
        public string Icon { get; set; } = "tag";

        public bool IsActive { get; set; } = true;

        /// <summary>
        /// Spending kept in view on its own (alcohol, betting, takeaways):
        /// a card on the dashboard and its own report. Expense only.
        /// </summary>
        public bool IsHabit { get; set; }

        /// <summary>The habit's monthly limit in the reporting currency; empty for none.</summary>
        public decimal? MonthlyLimit { get; set; }

        /// <summary>When the habit limit was last set or changed, for "set by … on …" in the shared view.</summary>
        public DateTime? LimitSetAt { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// One unit of <see cref="FromCurrency"/> is worth <see cref="Rate"/>
    /// of <see cref="ToCurrency"/> from <see cref="EffectiveDate"/>
    /// until a later rate for the same pair. Always entered by hand;
    /// MyFinances never assumes two currencies are worth the same.
    /// </summary>
    public class ExchangeRate : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public Currency FromCurrency { get; set; }

        public Currency ToCurrency { get; set; }

        public decimal Rate { get; set; }

        public DateOnly EffectiveDate { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    public class UserSettings : IUserOwned
    {
        public int UserId { get; set; }

        public ApplicationUser? User { get; set; }

        public Currency ReportingCurrency { get; set; } = Currency.USD;

        /// <summary>A .NET date pattern, one of <see cref="Services.DateFormats"/>.</summary>
        public string DateFormat { get; set; } = "dd MMM yyyy";

        public int FinancialYearStartMonth { get; set; } = 1;

        public DashboardPeriod DefaultDashboardPeriod { get; set; }

        public int BudgetWarningPercent { get; set; } = 80;

        public int BudgetLimitPercent { get; set; } = 100;

        public ThemePreference Theme { get; set; } = ThemePreference.Light;

        /// <summary>Days ahead a new bill reminds by default.</summary>
        public int BillReminderDays { get; set; } = 3;

        public bool EmailReminders { get; set; }

        /// <summary>The day the last reminder digest went out, so it goes once a day.</summary>
        public DateOnly? LastReminderEmailOn { get; set; }

        public bool ShowArchivedAccounts { get; set; }

        /// <summary>Picked first on a new transaction.</summary>
        public int? DefaultAccountId { get; set; }

        /// <summary>
        /// When the records begin. The saving rate, totals and goal pace
        /// count from here, so months never recorded do not pull them down.
        /// Empty: from the first record.
        /// </summary>
        public DateOnly? LedgerStartDate { get; set; }

        /// <summary>One tip a week on Home and the phone; on unless turned off in Settings.</summary>
        public bool TipsEnabled { get; set; } = true;

        /// <summary>
        /// Hide amounts on the website's screens (the eye in the top line).
        /// Exports and downloads always carry the real figures.
        /// </summary>
        public bool HideAmounts { get; set; }

        /// <summary>Habit limits, and this month's spending against them, show in the shared household view.</summary>
        public bool ShareHabitLimits { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
