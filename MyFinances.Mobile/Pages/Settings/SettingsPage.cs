using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Settings, as a phone shows them: a short menu, each row saying what
/// it is set to now, each opening a short page. The website's settings
/// plus what only the phone has (notifications, the app lock). Password,
/// two-factor and linked sign-ins stay on the website.
/// </summary>
public sealed class SettingsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly Changes _changes;
	private readonly Reminders _reminders;
	private readonly SyncService _sync;
	private readonly Updater _updater;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _waiting = new() { Spacing = 8, IsVisible = false };

	private readonly SettingRow _profile;
	private readonly SettingRow _money;
	private readonly SettingRow _budgets;
	private readonly SettingRow _notifications;
	private readonly SettingRow _security;
	private readonly SettingRow _appearance;
	private readonly SettingRow _version;

	private SettingsResponse? _settings;
	private bool _checking;

	public SettingsPage(ApiClient api, DataStore data, Session session, Changes changes, Reminders reminders, SyncService sync, Updater updater)
	{
		_api = api;
		_data = data;
		_session = session;
		_changes = changes;
		_reminders = reminders;
		_sync = sync;
		_updater = updater;

		Title = "Settings";

		_profile = Menu(Icons.User, "Profile", SettingsRoutes.Profile);
		_money = Menu(Icons.Cash, "Money & dates", SettingsRoutes.Money);
		_budgets = Menu(Icons.Budgets, "Budgets & bills", SettingsRoutes.Budgets);
		_notifications = Menu(Icons.Bell, "Notifications & tips", SettingsRoutes.Notifications);
		_security = Menu(Icons.Lock, "Security", SettingsRoutes.Security);
		_appearance = Menu("", "Appearance", SettingsRoutes.Appearance);
		_version = new SettingRow("App version", UpdateAsync, Icons.Phone, oneLine: true);

		Kit.AddInfo(this, "Your settings are the website's: what you change here changes there too. " +
			"Notifications and the app lock are this phone's own. Your password, two-factor sign-in and linked sign-ins are changed on the website.");

		Content = SettingsParts.Screen(
			_notice,
			_waiting,
			SettingsParts.Group("You", _profile, _security),
			SettingsParts.Group("Preferences", _money, _budgets, _notifications, _appearance),
			SettingsParts.Group("Organise",
				Menu(Icons.Tags, "Categories", AppShell.Routes.Categories, "Income and expense categories"),
				Menu(Icons.Exchange, "Exchange rates", AppShell.Routes.ExchangeRates, "Rates between your currencies"),
				Menu(Icons.Bell, "Reminders", AppShell.Routes.Reminders, "Bills due, budgets over, debts late"),
				Menu(Icons.HouseUser, "Sharing", SharingRoutes.Sharing, "Let a partner see the plan lines you choose")),
			SettingsParts.Group("Your data",
				Menu(Icons.Download, "Your data", SettingsRoutes.Data, "Download a copy, or close your account")),
			SettingsParts.Group("About", _version));

		ShowSummaries();
		ShowVersion();
	}

	private static SettingRow Menu(string icon, string title, string route, string? summary = null) =>
		new(title, () => Shell.Current.GoToAsync(route), icon, summary, oneLine: true);

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_updater.Changed += OnUpdaterChanged;
		_sync.Changed += OnSyncChanged;

		ShowVersion();

		// What the settings pages saved is in the copy on the phone: show it at once.
		_settings = await _data.CachedAsync<SettingsResponse>(SettingsFormPage.CacheKey) ?? _settings;
		ShowSummaries();

		await _changes.ShowWaitingAsync(_waiting, "settings");

		var fresh = await _data.LoadAsync(SettingsFormPage.CacheKey, () => _api.GetAsync<SettingsResponse>("settings"));

		// Offline with a copy is normal here; only say so when there is nothing to show.
		_notice.Show(fresh.Value == null ? fresh.Problem : null);

		if (fresh.Value != null && !fresh.FromCache)
		{
			_settings = fresh.Value;
			ShowSummaries();
		}
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_updater.Changed -= OnUpdaterChanged;
		_sync.Changed -= OnSyncChanged;
	}

	private void OnUpdaterChanged() => MainThread.BeginInvokeOnMainThread(ShowVersion);

	private void OnSyncChanged() => MainThread.BeginInvokeOnMainThread(() => _ = _changes.ShowWaitingAsync(_waiting, "settings"));

	/// <summary>The line under each row: what it is set to now.</summary>
	private void ShowSummaries()
	{
		var s = _settings;

		_profile.Detail = s?.FullName ?? _session.Me?.FullName ?? "Your name";
		_security.Detail = (AppLock.IsOn ? "App lock on" : "App lock off") +
			(Preferences.Get(SecuritySettingsPage.HideAmountsOnOpenKey, false) ? " · amounts hidden on open" : string.Empty);
		_notifications.Detail = $"Phone {OnOff(_reminders.On)}" + (s == null ? string.Empty : $" · email digest {OnOff(s.EmailReminders && s.EmailAvailable)} · tips {OnOff(s.TipsEnabled)}");

		if (s == null)
		{
			_money.Detail = "Currency, dates, the usual account";
			_budgets.Detail = "Warnings, limits, bill reminders";
			_appearance.Detail = AppearanceSettingsPage.Name(Enum.TryParse<MyFinances.Entities.ThemePreference>(Preferences.Get("theme", "Light"), out var t) ? t : default);
			return;
		}

		var month = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(Math.Clamp(s.FinancialYearStartMonth, 1, 12));

		_money.Detail = $"{s.ReportingCurrency} · {MoneySettingsPage.Sample(s.DateFormat)} · year from {month}";
		_budgets.Detail = $"Warn at {s.BudgetWarningPercent}%, over at {s.BudgetLimitPercent}% · bills {s.BillReminderDays} days ahead";
		_appearance.Detail = AppearanceSettingsPage.Name(s.Theme);
	}

	private static string OnOff(bool on) => on ? "on" : "off";

	/// <summary>The version on this phone, and the newer one when it has been downloaded.</summary>
	private void ShowVersion()
	{
		if (_checking)
			return;

		_version.Detail = _updater.Ready is { } update
			? $"Version {update.Version} is ready. Tap to install"
			: $"Version {Updater.RunningVersion} · tap to check for updates";
	}

	private async Task UpdateAsync()
	{
		if (_updater.Ready != null)
		{
			await _updater.InstallAsync();
			return;
		}

		_checking = true;
		_version.Detail = "Checking…";

		try
		{
			await _updater.CheckAsync(force: true);
		}
		finally
		{
			_checking = false;
		}

		ShowVersion();

		if (_updater.Ready == null)
			_version.Detail = $"Version {Updater.RunningVersion}, the latest there is";
	}
}
