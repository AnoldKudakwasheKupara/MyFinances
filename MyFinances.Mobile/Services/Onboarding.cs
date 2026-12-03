using MyFinances.Contracts;

namespace MyFinances.Mobile.Services;

/// <summary>
/// Whether to show the first-run guide: only to someone with no
/// accounts yet, and only until they finish or skip it on this phone.
/// The answer is remembered per person, so a second person signing in
/// on the same phone still gets their own welcome.
/// </summary>
public sealed class Onboarding(ApiClient api, Session session)
{
	private const string KeyPrefix = "onboarding_done_";

	private int? _personId;

	/// <summary>The guide was finished or skipped; the dashboard may want to load again.</summary>
	public event Action? Finished;

	/// <summary>
	/// True when the signed-in person has no accounts and hasn't finished
	/// or skipped the guide on this phone. Without a connection, or if
	/// anything goes wrong asking, false: the guide never stands in the way.
	/// </summary>
	public async Task<bool> ShouldShowAsync()
	{
		try
		{
			var me = session.Me ?? await api.MeAsync();
			_personId = me.Id;

			if (Preferences.Get(Key(me.Id), false))
				return false;

			var accounts = await api.AccountsAsync();
			return accounts.Count == 0;
		}
		catch (Exception ex) when (ex is OfflineException or ApiException)
		{
			return false;
		}
	}

	/// <summary>Remembers that this person is done with the guide, finished or skipped.</summary>
	public void MarkDone()
	{
		if ((session.Me?.Id ?? _personId) is { } id)
			Preferences.Set(Key(id), true);

		Finished?.Invoke();
	}

	private static string Key(int personId) => KeyPrefix + personId;
}
