using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Settings ----------

    /// <summary>The website's settings page, as the app shows it.</summary>
    public record SettingsResponse(
        string FullName,
        string Email,
        Currency ReportingCurrency,
        string DateFormat,
        int FinancialYearStartMonth,
        DashboardPeriod DefaultDashboardPeriod,
        int BudgetWarningPercent,
        int BudgetLimitPercent,
        ThemePreference Theme,
        int BillReminderDays,
        bool EmailReminders,
        bool EmailAvailable,
        bool ShowArchivedAccounts,
        int? DefaultAccountId,
        IReadOnlyList<string> DateFormats,
        DateOnly? LedgerStartDate = null,
        bool TipsEnabled = true,
        bool HideAmounts = false);

    public class SettingsRequest
    {
        public string FullName { get; set; } = string.Empty;

        public Currency ReportingCurrency { get; set; } = Currency.USD;

        public string DateFormat { get; set; } = "dd MMM yyyy";

        public int FinancialYearStartMonth { get; set; } = 1;

        public DashboardPeriod DefaultDashboardPeriod { get; set; }

        public int BudgetWarningPercent { get; set; } = 80;

        public int BudgetLimitPercent { get; set; } = 100;

        public ThemePreference Theme { get; set; }

        public int BillReminderDays { get; set; } = 3;

        public bool EmailReminders { get; set; }

        public bool ShowArchivedAccounts { get; set; }

        public int? DefaultAccountId { get; set; }

        /// <summary>Tips on Home; empty leaves it as it was (older apps send none).</summary>
        public bool? TipsEnabled { get; set; }

        /// <summary>Hide amounts on screen; empty leaves it as it was (older apps send none).</summary>
        public bool? HideAmounts { get; set; }
    }

    /// <summary>The hide-amounts switch on its own, for the eye.</summary>
    public class HideAmountsRequest
    {
        public bool Hidden { get; set; }
    }

    /// <summary>What saving said: on a new reporting currency, every amount is converted again.</summary>
    public record SettingsSaved(SettingsResponse Settings, string Message);

    // ---------- Reminders ----------

    /// <summary>
    /// Something that needs the person's attention, worked out fresh
    /// each time: a bill due, a budget over, a debt late. Kind and Id
    /// say which record it is about, so the app can open it.
    /// </summary>
    public record ReminderResponse(
        string Key,
        ReminderLevelCode Level,
        string Title,
        string Detail,
        string? Kind,
        int? Id);

    public enum ReminderLevelCode
    {
        Info,
        Warning,
        Urgent
    }

    // ---------- Closing the account ----------

    public class CloseAccountRequest
    {
        /// <summary>Needed when the account has a password (not one made through Google and the like).</summary>
        public string? Password { get; set; }
    }
}
