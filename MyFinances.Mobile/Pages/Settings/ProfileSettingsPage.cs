using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>The person's name, and the email they sign in with (changed on the website).</summary>
public sealed class ProfileSettingsPage : SettingsFormPage
{
	private readonly SettingRow _name;
	private readonly SettingRow _email = new("Email");

	public ProfileSettingsPage(ApiClient api, DataStore data, Session session, Changes changes, SyncService sync, Cache cache)
		: base(api, data, session, changes, sync, cache, "Profile")
	{
		_name = new SettingRow("Full name", RenameAsync);

		Kit.AddInfo(this, "Your name is how MyFinances greets you, here and on the website. " +
			"Your email is the one you sign in with; it is changed on the website, with your password.");

		Build(
			SettingsParts.Group(null, _name, _email),
			SettingsParts.Hint("Your email is changed on the website, from Security."));
	}

	protected override void Fill(SettingsResponse s)
	{
		_name.Value = s.FullName;
		_email.Value = s.Email;
	}

	private async Task RenameAsync()
	{
		if (Current == null)
			return;

		var name = await DisplayPromptAsync("Full name", null, "Save", "Cancel", "Your name", maxLength: 100,
			keyboard: Keyboard.Create(KeyboardFlags.CapitalizeWord), initialValue: Current.FullName);

		if (name == null)
			return;

		name = name.Trim();

		if (name.Length == 0)
		{
			await RefuseAsync("Enter your name.");
			return;
		}

		if (name != Current.FullName)
			await SaveAsync(r => r.FullName = name);
	}
}
