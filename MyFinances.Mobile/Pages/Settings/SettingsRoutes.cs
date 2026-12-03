namespace MyFinances.Mobile.Pages;

/// <summary>The pages Settings opens, registered by AppShell.</summary>
public static class SettingsRoutes
{
	public const string Profile = "settings-profile";
	public const string Money = "settings-money";
	public const string Budgets = "settings-budgets";
	public const string Notifications = "settings-notifications";
	public const string Security = "settings-security";
	public const string Appearance = "settings-appearance";
	public const string Data = "settings-data";

	public static readonly IReadOnlyList<(string Route, Type Page)> All =
	[
		(Profile, typeof(ProfileSettingsPage)),
		(Money, typeof(MoneySettingsPage)),
		(Budgets, typeof(BudgetsSettingsPage)),
		(Notifications, typeof(NotificationsSettingsPage)),
		(Security, typeof(SecuritySettingsPage)),
		(Appearance, typeof(AppearanceSettingsPage)),
		(Data, typeof(DataSettingsPage))
	];
}
