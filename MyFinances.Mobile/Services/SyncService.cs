using MyFinances.Mobile.Core;

namespace MyFinances.Mobile.Services;

/// <summary>
/// Sends the queued changes whenever there is a chance: straight after
/// a change is made, when the phone gets a connection back, and when
/// the app comes back to the front. Screens listen to
/// <see cref="Changed"/> to show what is waiting and to reload once it
/// has gone.
/// </summary>
public sealed class SyncService
{
	private readonly SyncEngine _engine;

	public SyncService(ApiClient api)
	{
		Outbox = new Outbox(FileSystem.AppDataDirectory);
		_engine = new SyncEngine(api, Outbox);

		Outbox.Changed += () => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
		Connectivity.Current.ConnectivityChanged += (_, e) =>
		{
			if (e.NetworkAccess == NetworkAccess.Internet)
				Kick();
		};
	}

	public Outbox Outbox { get; }

	/// <summary>The queue changed, or a send finished.</summary>
	public event Action? Changed;

	/// <summary>Everything waiting was sent: screens reload what the server now holds.</summary>
	public event Action? Sent;

	public SyncOutcome? LastOutcome { get; private set; }

	/// <summary>Starts a send and carries on; the outcome arrives through the events.</summary>
	public void Kick() => _ = SendAsync();

	public async Task<SyncOutcome> SendAsync()
	{
		var hadWork = await Outbox.CountAsync() > 0;
		var outcome = await _engine.RunAsync();

		if (outcome != SyncOutcome.Busy)
		{
			LastOutcome = outcome;

			MainThread.BeginInvokeOnMainThread(() =>
			{
				Changed?.Invoke();

				if (outcome == SyncOutcome.Done && hadWork)
					Sent?.Invoke();
			});
		}

		return outcome;
	}
}

/// <summary>What a screen loaded, and from where.</summary>
public sealed record Loaded<T>(T? Value, DateTimeOffset? SavedAt, string? Problem)
{
	public bool FromCache => SavedAt != null;
}

/// <summary>
/// Loads a screen's data from the server and keeps a copy; without a
/// connection, hands back the copy and says how old it is.
/// </summary>
public sealed class DataStore(Cache cache)
{
	public async Task<Loaded<T>> LoadAsync<T>(string key, Func<Task<T>> fetch)
	{
		try
		{
			var fresh = await fetch();
			await cache.SaveAsync(key, fresh);
			return new Loaded<T>(fresh, null, null);
		}
		catch (OfflineException ex)
		{
			var (cached, savedAt) = await cache.LoadAsync<T>(key);

			return cached == null
				? new Loaded<T>(default, null, ex.Message)
				: new Loaded<T>(cached, savedAt, $"You're offline. Showing what was here {Ago(savedAt)}.");
		}
		catch (ApiException ex)
		{
			return new Loaded<T>(default, null, ex.Message);
		}
	}

	/// <summary>The copy only, for screens that open while a load is on its way.</summary>
	public async Task<T?> CachedAsync<T>(string key) => (await cache.LoadAsync<T>(key)).Value;

	public static string Ago(DateTimeOffset? when)
	{
		if (when == null)
			return "earlier";

		var span = DateTimeOffset.UtcNow - when.Value;

		return span.TotalMinutes < 1 ? "just now"
			: span.TotalMinutes < 60 ? $"{(int)span.TotalMinutes} min ago"
			: span.TotalHours < 24 ? $"{(int)span.TotalHours} h ago"
			: $"on {when.Value.LocalDateTime:d MMM 'at' HH:mm}";
	}
}
