using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Reminders on this phone (the phone's own setting, not the website's)
/// and the website's emailed digest.
/// </summary>
public sealed class NotificationsSettingsPage : SettingsFormPage
{
	private readonly Reminders _reminders;

	private readonly SwitchRow _phone = new("Notify me on this phone",
		"The app checks every few hours, even when it's closed, and tells you once about each bill due, budget over or debt late.");
	private readonly SwitchRow _email = new("Email me a reminder digest");

	public NotificationsSettingsPage(ApiClient api, DataStore data, Session session, Changes changes, SyncService sync, Cache cache, Reminders reminders)
		: base(api, data, session, changes, sync, cache, "Notifications")
	{
		_reminders = reminders;

		Kit.AddInfo(this, "Phone notifications are set on this phone only. The email digest is the website's, " +
			"so it is the same wherever you change it.");

		Build(
			SettingsParts.Group("This phone", _phone),
			SettingsParts.Group("Email", _email));

		_phone.Set(_reminders.On, OnPhoneToggled);
	}

	protected override void OnAppearing()
	{
		// Android's own settings may have changed it meanwhile.
		_phone.Set(_reminders.On, OnPhoneToggled);
		base.OnAppearing();
	}

	protected override void Fill(SettingsResponse s)
	{
		_email.Set(s.EmailReminders, OnEmailToggled);
		_email.Switch.IsEnabled = s.EmailAvailable;
		_email.Detail = s.EmailAvailable
			? "A short email when bills are due or budgets run over."
			: "Email isn't set up on the website, so reminders can't be emailed yet.";
	}

	private async void OnPhoneToggled(object? sender, ToggledEventArgs e)
	{
		_reminders.On = e.Value;

		if (e.Value)
			await _reminders.StartAsync();

		Feedback.Done(e.Value ? "Notifications on" : "Notifications off");
	}

	private async void OnEmailToggled(object? sender, ToggledEventArgs e) =>
		await SaveAsync(r => r.EmailReminders = e.Value);
}
