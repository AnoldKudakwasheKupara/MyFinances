using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A settings screen that shows part of the website's settings and
/// changes it. Each change is saved as soon as it is made, the whole
/// <see cref="SettingsRequest"/> at once (PUT settings), sent now or
/// queued without a connection, as Settings always has. The copy kept
/// on the phone is updated too, so the other settings screens (and the
/// menu's summaries) show the change at once, even offline.
/// </summary>
public abstract class SettingsFormPage : ContentPage
{
	public const string CacheKey = "settings";

	protected readonly ApiClient Api;
	protected readonly DataStore Data;
	protected readonly Session Session;
	protected readonly Changes Changes;
	protected readonly SyncService Sync;
	protected readonly Cache Cache;

	protected readonly Notice Notice = new();
	private readonly VerticalStackLayout _waiting = new() { Spacing = 8, IsVisible = false };
	private readonly VerticalStackLayout _skeleton = Kit.Skeleton(3, 56);
	private readonly VerticalStackLayout _body = new() { Spacing = 18, IsVisible = false };

	private bool _loaded;
	private bool _saving;

	/// <summary>The settings as last loaded or saved; null until they arrive.</summary>
	protected SettingsResponse? Current { get; private set; }

	/// <summary>Accounts that aren't archived, for screens that pick one (see <see cref="NeedsAccounts"/>).</summary>
	protected List<AccountResponse> Accounts { get; private set; } = [];

	protected virtual bool NeedsAccounts => false;

	protected SettingsFormPage(ApiClient api, DataStore data, Session session, Changes changes, SyncService sync, Cache cache, string title)
	{
		Api = api;
		Data = data;
		Session = session;
		Changes = changes;
		Sync = sync;
		Cache = cache;

		Title = title;

		Content = SettingsParts.Screen(Notice, _waiting, _skeleton, _body);
	}

	/// <summary>The screen's groups of rows, shown once the settings are there.</summary>
	protected void Build(params View[] groups)
	{
		foreach (var group in groups)
			_body.Children.Add(group);
	}

	/// <summary>Puts the settings' values into the rows.</summary>
	protected abstract void Fill(SettingsResponse s);

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		Sync.Changed += OnSyncChanged;
		Sync.Sent += OnSyncSent;

		await Changes.ShowWaitingAsync(_waiting, "settings");

		if (!_loaded)
			await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		Sync.Changed -= OnSyncChanged;
		Sync.Sent -= OnSyncSent;
	}

	private void OnSyncChanged() => MainThread.BeginInvokeOnMainThread(() => _ = Changes.ShowWaitingAsync(_waiting, "settings"));

	private void OnSyncSent() => MainThread.BeginInvokeOnMainThread(() => _ = LoadAsync());

	private async Task LoadAsync()
	{
		// The copy on the phone first, so the screen fills at once.
		if (Current == null && await Data.CachedAsync<SettingsResponse>(CacheKey) is { } cached)
		{
			if (NeedsAccounts)
				Accounts = Usable(await Data.CachedAsync<List<AccountResponse>>("accounts"));

			Show(cached);
		}

		var settings = await Data.LoadAsync(CacheKey, () => Api.GetAsync<SettingsResponse>("settings"));

		if (NeedsAccounts)
		{
			var accounts = await Data.LoadAsync("accounts", Api.AccountsAsync);

			if (accounts.Value != null)
				Accounts = Usable(accounts.Value);
		}

		Notice.Show(settings.Problem);
		_skeleton.IsVisible = false;

		if (settings.Value == null)
			return;

		Show(settings.Value);
		_loaded = true;
	}

	private static List<AccountResponse> Usable(List<AccountResponse>? accounts) =>
		(accounts ?? []).Where(a => !a.IsArchived).OrderBy(a => a.Name).ToList();

	private void Show(SettingsResponse s)
	{
		Current = s;
		_skeleton.IsVisible = false;
		_body.IsVisible = true;
		Fill(s);
	}

	/// <summary>
	/// Saves the settings with one change made. Returns false when it
	/// didn't go (the rows are put back as they were, and the reason is
	/// shown at the top).
	/// </summary>
	protected async Task<bool> SaveAsync(Action<SettingsRequest> change)
	{
		if (Current is not { } before)
			return false;

		if (_saving)
		{
			// One save at a time; a switch flipped meanwhile goes back.
			Fill(before);
			return false;
		}

		var request = ToRequest(before);
		change(request);

		_saving = true;
		Notice.Hide();

		try
		{
			var result = await Changes.SendAsync<SettingsSaved>(HttpMethod.Put, "settings", request, "Changes to your settings", "settings");

			if (result.Queued)
			{
				Show(Merge(before, request));
				await Cache.SaveAsync(CacheKey, Current);
				Feedback.Done("Saved on your phone — it goes when you're back online");
			}
			else
			{
				Show(result.Value!.Settings);
				await Cache.SaveAsync(CacheKey, Current);

				// A new main currency converts every amount again; the server says so.
				if (request.ReportingCurrency != before.ReportingCurrency)
					Notice.Show(result.Value.Message, Icons.ListCheck);

				Feedback.Done("Settings saved");

				try
				{
					Session.Me = await Api.MeAsync();
				}
				catch (Exception ex) when (ex is OfflineException or ApiException)
				{
					// The More screen catches up next time.
				}
			}

			return true;
		}
		catch (ApiException ex)
		{
			Notice.Show(ex.Message, Icons.Warning);
			Fill(before);
			return false;
		}
		finally
		{
			_saving = false;
			await Changes.ShowWaitingAsync(_waiting, "settings");
		}
	}

	/// <summary>Tells the person why a value can't be used, leaving the setting as it was.</summary>
	protected Task RefuseAsync(string why) => DisplayAlertAsync(Title, why, "OK");

	/// <summary>Asks for a whole number, with the number keyboard. Null when they backed out.</summary>
	protected async Task<int?> AskNumberAsync(string title, string message, int current, int maxLength = 3)
	{
		var text = await DisplayPromptAsync(title, message, "Save", "Cancel", maxLength: maxLength, keyboard: Keyboard.Numeric,
			initialValue: current.ToString(System.Globalization.CultureInfo.InvariantCulture));

		if (text == null)
			return null;

		if (int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value))
			return value;

		await RefuseAsync("Enter a whole number.");
		return null;
	}

	public static SettingsRequest ToRequest(SettingsResponse s) => new()
	{
		FullName = s.FullName,
		ReportingCurrency = s.ReportingCurrency,
		DateFormat = s.DateFormat,
		FinancialYearStartMonth = s.FinancialYearStartMonth,
		DefaultDashboardPeriod = s.DefaultDashboardPeriod,
		Theme = s.Theme,
		BudgetWarningPercent = s.BudgetWarningPercent,
		BudgetLimitPercent = s.BudgetLimitPercent,
		BillReminderDays = s.BillReminderDays,
		EmailReminders = s.EmailReminders,
		ShowArchivedAccounts = s.ShowArchivedAccounts,
		DefaultAccountId = s.DefaultAccountId,
		TipsEnabled = s.TipsEnabled
	};

	/// <summary>The settings as they will be once a queued change reaches the website.</summary>
	private static SettingsResponse Merge(SettingsResponse s, SettingsRequest r) => s with
	{
		FullName = r.FullName,
		ReportingCurrency = r.ReportingCurrency,
		DateFormat = r.DateFormat,
		FinancialYearStartMonth = r.FinancialYearStartMonth,
		DefaultDashboardPeriod = r.DefaultDashboardPeriod,
		Theme = r.Theme,
		BudgetWarningPercent = r.BudgetWarningPercent,
		BudgetLimitPercent = r.BudgetLimitPercent,
		BillReminderDays = r.BillReminderDays,
		EmailReminders = r.EmailReminders,
		ShowArchivedAccounts = r.ShowArchivedAccounts,
		DefaultAccountId = r.DefaultAccountId,
		TipsEnabled = r.TipsEnabled ?? s.TipsEnabled
	};
}
