using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// What keeps the app private on this phone: the app lock and hiding
/// amounts. The password, two-factor sign-in and linked sign-ins are
/// changed on the website.
/// </summary>
public sealed class SecuritySettingsPage : ContentPage
{
	/// <summary>Amounts start hidden each time the app opens.</summary>
	public const string HideAmountsOnOpenKey = "hide_amounts_on_open";

	private readonly Session _session;

	private readonly SwitchRow _lock = new("Lock the app", "Ask for a PIN when MyFinances opens, and after more than a minute away.");
	private readonly SwitchRow _biometrics = new("Use fingerprint or face", "Instead of typing the PIN.");
	private readonly SettingRow _changePin;
	private readonly SwitchRow _hide = new("Hide amounts when the app opens", "Balances start as dots; tap the eye on Home to show them.");

	public SecuritySettingsPage(Session session)
	{
		_session = session;

		Title = "Security";

		_changePin = new SettingRow("Change PIN", ChangePinAsync);

		Kit.AddInfo(this, "The app lock and hidden amounts are set on this phone only. " +
			"Your password, two-factor sign-in and linked Google, GitHub, Facebook or X sign-ins are changed on the website.");

		var website = new SettingRow("Password & two-factor", OpenWebsiteAsync, detail: "And linked sign-ins. Opens the website.");

		Content = SettingsParts.Screen(
			SettingsParts.Group("App lock", _lock, _biometrics, _changePin),
			SettingsParts.Hint("While the lock is on, the recent-apps screen shows MyFinances blank and screenshots are blocked."),
			SettingsParts.Group("Privacy", _hide),
			SettingsParts.Group("Sign-in", website));
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		Show();
	}

	private void Show()
	{
		var on = AppLock.IsOn;

		_lock.Set(on, OnLockToggled);
		_biometrics.Set(AppLock.UseBiometrics, OnBiometricsToggled);
		_biometrics.IsVisible = on && AppLock.CanUseBiometrics;
		_changePin.IsVisible = on;
		_hide.Set(Preferences.Get(HideAmountsOnOpenKey, false), OnHideToggled);
	}

	private async void OnLockToggled(object? sender, ToggledEventArgs e)
	{
		var done = e.Value
			? await AppLock.TurnOnAsync(Navigation)
			: await AppLock.TurnOffAsync(Navigation);

		if (done && e.Value && AppLock.CanUseBiometrics &&
			await DisplayAlertAsync("Use your fingerprint or face?", "Open MyFinances with your fingerprint or face, and keep the PIN for when it doesn't work.", "Use it", "Not now"))
			AppLock.UseBiometrics = true;

		Show();

		if (done)
			Feedback.Done(e.Value ? "App lock on" : "App lock off");
	}

	private async void OnBiometricsToggled(object? sender, ToggledEventArgs e)
	{
		// Turning it on asks for the finger once, so it is known to work.
		if (e.Value && !await AppLock.BiometricAsync("Use your fingerprint or face"))
		{
			Show();
			return;
		}

		AppLock.UseBiometrics = e.Value;
		Show();
		Feedback.Done(e.Value ? "Fingerprint or face on" : "Fingerprint or face off");
	}

	private async Task ChangePinAsync()
	{
		if (await AppLock.ChangePinAsync(Navigation))
			Feedback.Done("PIN changed");
	}

	private void OnHideToggled(object? sender, ToggledEventArgs e)
	{
		Preferences.Set(HideAmountsOnOpenKey, e.Value);
		Feedback.Done(e.Value ? "Amounts will be hidden when the app opens" : "Amounts will show when the app opens");
	}

	private async Task OpenWebsiteAsync() =>
		await Launcher.Default.OpenAsync(new Uri($"{_session.ServerUrl}/Identity/Account/Manage"));
}
