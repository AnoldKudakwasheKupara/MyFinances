using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Mobile.Pages;

namespace MyFinances.Mobile.Services;

/// <summary>Shows a reminder on the phone, outside the app.</summary>
public interface INotifier
{
	/// <summary>Asks for permission to show notifications, where the phone needs asking.</summary>
	Task<bool> AllowAsync();

	/// <summary>
	/// Shows one reminder. A bill's comes with Mark paid (when
	/// <paramref name="canMarkPaid"/>: it has an account to pay from)
	/// and Snooze; the others open the app when tapped.
	/// </summary>
	void Show(ReminderResponse reminder, bool canMarkPaid);

	/// <summary>Checks again every few hours, even with the app closed.</summary>
	void Schedule(bool on);
}

/// <summary>
/// The website's reminders (bills due, budgets over, debts late) as
/// phone notifications. Each one is shown once: the keys shown are kept,
/// and a key that drops off the list (the bill was paid) is forgotten,
/// so it can come back next month. A snoozed one stays quiet until the
/// next morning, then shows again.
/// </summary>
public sealed class Reminders(ApiClient api, Session session, DataStore data, INotifier notifier)
{
	private const string OnKey = "notifications_on";
	private const string ShownKey = "notifications_shown";
	private const string SnoozedKey = "notifications_snoozed";

	/// <summary>When a snoozed reminder comes back: the next morning, at the first check after this hour.</summary>
	private const int MorningHour = 8;

	private static readonly SemaphoreSlim Checking = new(1, 1);
	private static readonly Lock Keeping = new();

	/// <summary>Where a reminder about a record opens in the app.</summary>
	public static string? RouteFor(string? kind, int? id) => (kind, id) switch
	{
		("bills", { } n) => $"{AppShell.Routes.Bill}?id={n}",
		("budgets", { } n) => $"{AppShell.Routes.Budget}?id={n}",
		("debts", { } n) => $"{AppShell.Routes.Debt}?id={n}",
		("goals", { } n) => $"{AppShell.Routes.Goal}?id={n}",
		("people", { } n) => $"{PeopleRoutes.Person}?id={n}",
		("exchangerates", _) => AppShell.Routes.ExchangeRates,
		("reviews", _) => ReviewRoutes.Month,
		("recurring", _) => RecurringRoutes.List,
		_ => AppShell.Routes.Reminders
	};

	/// <summary>
	/// The notification's number for a reminder key, the same every time
	/// (string.GetHashCode changes with each start of the app), so a
	/// reminder shown again replaces itself.
	/// </summary>
	public static int NumberOf(string key)
	{
		var hash = 2166136261u;

		foreach (var c in key)
			hash = (hash ^ c) * 16777619u;

		// 0 to 2 are the widget's and the alarm's request codes.
		return (int)(hash & 0x7FFFFFFF) | 0x100;
	}

	public bool On
	{
		get => Preferences.Get(OnKey, true);
		set
		{
			Preferences.Set(OnKey, value);
			notifier.Schedule(value && session.IsSignedIn);
		}
	}

	/// <summary>The list, for the reminders screen; the last copy when offline.</summary>
	public Task<Loaded<List<ReminderResponse>>> LoadAsync() =>
		data.LoadAsync("reminders", () => api.GetAsync<List<ReminderResponse>>("reminders"));

	/// <summary>After signing in and when the app starts: ask once, then keep checking.</summary>
	public async Task StartAsync()
	{
		if (!session.IsSignedIn || !On)
			return;

		if (await notifier.AllowAsync())
			notifier.Schedule(true);
	}

	/// <summary>Signing out: no more checks, and nothing of this person on the home screen.</summary>
	public void Stop()
	{
		notifier.Schedule(false);
		Preferences.Remove(ShownKey);
		Preferences.Remove(SnoozedKey);
		Widget.Clear();
	}

	/// <summary>
	/// Snooze on a notification: quiet until tomorrow morning, then shown
	/// again by the first check after that.
	/// </summary>
	public static void Snooze(string key)
	{
		var until = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(MorningHour));

		lock (Keeping)
		{
			var snoozed = ReadSnoozed();
			snoozed[key] = until;
			WriteSnoozed(snoozed);

			// Not shown any more, so it is shown again once the snooze is over.
			var shown = ReadShown();
			if (shown.Remove(key))
				Preferences.Set(ShownKey, string.Join('\n', shown));
		}
	}

	/// <summary>Fetches the reminders and shows the new ones. Quietly does nothing offline.</summary>
	public async Task CheckAsync()
	{
		if (!session.IsSignedIn || !On || !await Checking.WaitAsync(0))
			return;

		try
		{
			var list = await api.GetAsync<List<ReminderResponse>>("reminders");
			var now = DateTimeOffset.Now;

			HashSet<string> shown;
			Dictionary<string, DateTimeOffset> snoozed;

			lock (Keeping)
			{
				shown = ReadShown();
				snoozed = ReadSnoozed();
			}

			bool Sleeping(string key) => snoozed.TryGetValue(key, out var until) && until > now;

			var due = list.Where(r => r.Level != ReminderLevelCode.Info && !shown.Contains(r.Key) && !Sleeping(r.Key)).ToList();
			var payable = due.Any(IsBill) ? await PayableBillsAsync() : null;

			foreach (var r in due)
				notifier.Show(r, IsBill(r) && (payable == null || payable.Contains(r.Id!.Value)));

			lock (Keeping)
			{
				// Read again: a Snooze tapped while this check ran counts too.
				var latest = ReadSnoozed();
				bool Asleep(string key) => latest.TryGetValue(key, out var until) && until > now;

				// Only what is still on the list is remembered; a snoozed one
				// is remembered as snoozed (until it wakes), not as shown.
				Preferences.Set(ShownKey, string.Join('\n', list.Select(r => r.Key).Where(k => !Asleep(k))));
				WriteSnoozed(latest.Where(s => s.Value > now).ToDictionary());
			}
		}
		catch (Exception ex) when (ex is OfflineException or ApiException)
		{
			// Next time.
		}
		finally
		{
			Checking.Release();
		}
	}

	private static bool IsBill(ReminderResponse r) => r.Kind == "bills" && r.Id != null;

	/// <summary>
	/// The bills Mark paid works for: active, with an account to pay
	/// from. Null when not known (no connection and no copy): the button
	/// is offered, and says so if it cannot pay.
	/// </summary>
	private async Task<HashSet<int>?> PayableBillsAsync()
	{
		var bills = (await data.LoadAsync(BillRoutes.CacheKey, () => api.GetAsync<List<BillResponse>>("bills"))).Value;
		return bills?.Where(b => b.IsActive && b.AccountId != null).Select(b => b.Id).ToHashSet();
	}

	private static HashSet<string> ReadShown() =>
		Preferences.Get(ShownKey, string.Empty)
			.Split('\n', StringSplitOptions.RemoveEmptyEntries)
			.ToHashSet();

	/// <summary>Kept as lines of "key, tab, unix milliseconds".</summary>
	private static Dictionary<string, DateTimeOffset> ReadSnoozed()
	{
		var snoozed = new Dictionary<string, DateTimeOffset>();

		foreach (var line in Preferences.Get(SnoozedKey, string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
		{
			var tab = line.LastIndexOf('\t');

			if (tab > 0 && long.TryParse(line[(tab + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms))
				snoozed[line[..tab]] = DateTimeOffset.FromUnixTimeMilliseconds(ms);
		}

		return snoozed;
	}

	private static void WriteSnoozed(Dictionary<string, DateTimeOffset> snoozed)
	{
		if (snoozed.Count == 0)
			Preferences.Remove(SnoozedKey);
		else
			Preferences.Set(SnoozedKey, string.Join('\n',
				snoozed.Select(s => $"{s.Key}\t{s.Value.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}")));
	}
}
