using MyFinances.Entities;
using MyFinances.Mobile.Pages;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile;

/// <summary>
/// Opens on the dashboard for someone already signed in, otherwise on
/// the sign-in page, and goes back to it whenever the server stops
/// accepting the person's tokens.
/// </summary>
public partial class App : Application
{
	private const string OutboxOwnerKey = "outbox_owner";

	private readonly IServiceProvider _services;
	private readonly Session _session;
	private readonly Cache _cache;
	private readonly SyncService _sync;

	public App(IServiceProvider services, Session session, Cache cache, SyncService sync)
	{
		InitializeComponent();

		_services = services;
		_session = session;
		_cache = cache;
		_sync = sync;

		_session.SignedOut += () => MainThread.BeginInvokeOnMainThread(ShowSignIn);

		ApplyTheme(Preferences.Get("theme", nameof(ThemePreference.Light)));
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// Signed in or not: a phone that was just given the APK updates itself too.
		_ = _services.GetRequiredService<Updater>().CheckAsync();

		if (!_session.IsSignedIn)
			return new Window(_services.GetRequiredService<SignInPage>());

		_sync.Kick();
		StartReminders();

		// Hidden amounts from the start, if chosen in Security.
		if (Preferences.Get(SecuritySettingsPage.HideAmountsOnOpenKey, false) && !Amounts.Hidden)
			Amounts.Toggle();

		var window = new Window(_services.GetRequiredService<AppShell>());

		if (AppLock.ShouldLock)
			_ = AppLock.ShowAsync();

		return window;
	}

	protected override void OnSleep()
	{
		base.OnSleep();
		AppLock.WentToBackground();

		// Away from the app is the moment to update it, quietly where Android allows.
		_ = _services.GetRequiredService<Updater>().InstallQuietlyAsync();
	}

	protected override void OnResume()
	{
		base.OnResume();

		_ = _services.GetRequiredService<Updater>().CheckAsync();

		if (_session.IsSignedIn)
		{
			if (AppLock.ShouldLock)
				_ = AppLock.ShowAsync();

			_sync.Kick();
			_ = _services.GetRequiredService<Reminders>().CheckAsync();
		}
	}

	/// <summary>
	/// After signing in. Changes still queued from before are sent if
	/// they are this person's; anyone else's are let go, so they can
	/// never land in the wrong account.
	/// </summary>
	public async Task SignedInAsync(int personId)
	{
		var owner = Preferences.Get(OutboxOwnerKey, 0);

		if (owner != 0 && owner != personId)
			await _sync.Outbox.ClearAsync();

		Preferences.Set(OutboxOwnerKey, personId);

		Windows[0].Page = _services.GetRequiredService<AppShell>();
		_sync.Kick();
		StartReminders();
		_ = _services.GetRequiredService<Updater>().CheckAsync();
		await ShowOnboardingAsync();
	}

	/// <summary>Someone with no accounts yet gets the three-step guide, once per phone.</summary>
	private async Task ShowOnboardingAsync()
	{
		try
		{
			if (!await _services.GetRequiredService<Onboarding>().ShouldShowAsync())
				return;

			for (var i = 0; i < 20 && Shell.Current == null; i++)
				await Task.Delay(250);

			if (Shell.Current != null)
				await Shell.Current.Navigation.PushModalAsync(_services.GetRequiredService<OnboardingPage>());
		}
		catch (Exception)
		{
			// The guide is a help, never a reason not to open the app.
		}
	}

	/// <summary>The home-screen shortcut for quick add.</summary>
	public const string QuickAddAction = "quick-add";

	/// <summary>A home-screen shortcut was tapped: open where it points, once the app is ready.</summary>
	public static void OnAppAction(AppAction action)
	{
		if (action.Id == QuickAddAction)
			OpenWhenReady(AppShell.Routes.QuickAdd);
	}

	/// <summary>Opens a screen as soon as the signed-in app is showing (not over the sign-in page).</summary>
	public static void OpenWhenReady(string route) =>
		MainThread.BeginInvokeOnMainThread(async () =>
		{
			for (var i = 0; i < 40 && Shell.Current == null; i++)
				await Task.Delay(250);

			if (Shell.Current != null)
				await Shell.Current.GoToAsync(route);
		});

	/// <summary>Asks once to show notifications, then keeps checking for reminders.</summary>
	private void StartReminders() =>
		MainThread.BeginInvokeOnMainThread(async () =>
		{
			// Let the window open before Android's permission question.
			await Task.Delay(1500);

			var reminders = _services.GetRequiredService<Reminders>();
			await reminders.StartAsync();
			await reminders.CheckAsync();
		});

	public void ShowSignIn()
	{
		_cache.Clear();
		Widget.Clear();
		Windows[0].Page = _services.GetRequiredService<SignInPage>();
	}

	/// <summary>Signing out on purpose: nothing of this person stays on the phone.</summary>
	public async Task SignOutAsync()
	{
		await _sync.Outbox.ClearAsync();
		Preferences.Remove(OutboxOwnerKey);
		_services.GetRequiredService<Reminders>().Stop();
		QuickAddMemory.Forget();
		AppLock.Reset();
		_session.SignOut();
	}

	/// <summary>Light, dark or the phone's own setting, as chosen on the website.</summary>
	public void ApplyTheme(ThemePreference theme)
	{
		Preferences.Set("theme", theme.ToString());
		ApplyTheme(theme.ToString());
	}

	private void ApplyTheme(string theme) =>
		UserAppTheme = theme switch
		{
			nameof(ThemePreference.Dark) => AppTheme.Dark,
			nameof(ThemePreference.System) => AppTheme.Unspecified,
			_ => AppTheme.Light
		};
}
