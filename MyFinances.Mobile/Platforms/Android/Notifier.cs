using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
using MyFinances.Contracts;
using MyFinances.Mobile.Pages;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile;

/// <summary>
/// Reminders as Android notifications, checked every few hours by an
/// alarm (set again after the phone restarts). Tapping one opens the
/// app on the bill, budget or debt it is about. A bill's also has Mark
/// paid (pays it from its usual account, or queues that offline) and
/// Snooze (back tomorrow morning).
/// </summary>
public sealed class AndroidNotifier : INotifier
{
	public const string Channel = "reminders";
	public const string KindExtra = "reminder_kind";
	public const string IdExtra = "reminder_id";

	internal const string NumberExtra = "reminder_number";
	internal const string KeyExtra = "reminder_key";

	private const long Every = 3 * 60 * 60 * 1000L;
	private const int Green = unchecked((int)0xFF0C4A40);

	private static Context Context => Android.App.Application.Context;

	public async Task<bool> AllowAsync()
	{
		if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu)
			return true;

		var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();

		if (status != PermissionStatus.Granted)
			status = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<Permissions.PostNotifications>);

		return status == PermissionStatus.Granted;
	}

	public void Show(ReminderResponse reminder, bool canMarkPaid)
	{
		EnsureChannel();

		var number = Reminders.NumberOf(reminder.Key);
		var open = OpenIntent(number, reminder.Kind, reminder.Id);

		var builder = new NotificationCompat.Builder(Context, Channel)
			.SetSmallIcon(Resource.Drawable.notification_icon)
			.SetContentTitle(reminder.Title)
			.SetContentText(reminder.Detail)
			.SetStyle(new NotificationCompat.BigTextStyle().BigText(reminder.Detail))
			.SetColor(Green)
			.SetContentIntent(open)
			.SetAutoCancel(true);

		if (reminder is { Kind: "bills", Id: { } id })
		{
			// Without an account to pay from, paying needs the app (a
			// receiver may not open it), so the button goes straight there.
			builder.AddAction(Resource.Drawable.notification_icon, canMarkPaid ? "Mark paid" : "Pay in app",
				canMarkPaid ? ActionIntent<MarkPaidReceiver>(number, reminder.Key, id) : open);

			builder.AddAction(Resource.Drawable.notification_icon, "Snooze", ActionIntent<SnoozeReceiver>(number, reminder.Key, id));
		}

		NotificationManagerCompat.From(Context).Notify(number, builder.Build());
	}

	public void Schedule(bool on)
	{
		var alarms = (AlarmManager)Context.GetSystemService(Context.AlarmService)!;
		var check = CheckIntent();

		alarms.Cancel(check);

		if (on)
			alarms.SetInexactRepeating(AlarmType.ElapsedRealtime, SystemClock.ElapsedRealtime() + 60_000, Every, check);
	}

	internal static PendingIntent CheckIntent() =>
		PendingIntent.GetBroadcast(Context, 0, new Intent(Context, typeof(ReminderAlarm)),
			PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

	/// <summary>Opens the app on the record (MainActivity reads the kind and id).</summary>
	internal static PendingIntent OpenIntent(int number, string? kind, int? id)
	{
		var open = new Intent(Context, typeof(MainActivity));
		open.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
		open.PutExtra(KindExtra, kind ?? string.Empty);
		open.PutExtra(IdExtra, id ?? 0);

		return PendingIntent.GetActivity(Context, number, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
	}

	/// <summary>A button's broadcast; one per notification and receiver.</summary>
	private static PendingIntent ActionIntent<T>(int number, string key, int id) where T : BroadcastReceiver
	{
		var intent = new Intent(Context, typeof(T));
		intent.PutExtra(NumberExtra, number);
		intent.PutExtra(KeyExtra, key);
		intent.PutExtra(IdExtra, id);

		return PendingIntent.GetBroadcast(Context, number, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
	}

	/// <summary>
	/// Replaces a reminder with a short word on what became of it. With
	/// <paramref name="goneAfter"/> it disappears by itself and makes no
	/// sound; tapping it opens the bill.
	/// </summary>
	internal static void Say(int number, string title, string? detail, int? billId, TimeSpan? goneAfter = null, bool working = false)
	{
		EnsureChannel();

		var builder = new NotificationCompat.Builder(Context, Channel)
			.SetSmallIcon(Resource.Drawable.notification_icon)
			.SetContentTitle(title)
			.SetColor(Green)
			.SetContentIntent(OpenIntent(number, billId == null ? null : "bills", billId))
			.SetAutoCancel(true)
			.SetOnlyAlertOnce(true)
			.SetSilent(true);

		if (detail != null)
			builder.SetContentText(detail).SetStyle(new NotificationCompat.BigTextStyle().BigText(detail));

		if (working)
			builder.SetProgress(0, 0, true);

		if (goneAfter is { } after)
			builder.SetTimeoutAfter((long)after.TotalMilliseconds);

		NotificationManagerCompat.From(Context).Notify(number, builder.Build());
	}

	private static void EnsureChannel()
	{
		if (Build.VERSION.SdkInt < BuildVersionCodes.O)
			return;

		var manager = (NotificationManager)Context.GetSystemService(Context.NotificationService)!;

		if (manager.GetNotificationChannel(Channel) != null)
			return;

		manager.CreateNotificationChannel(new NotificationChannel(Channel, "Reminders", NotificationImportance.Default)
		{
			Description = "Bills due, budgets over, debts late."
		});
	}
}

/// <summary>The alarm going off: fetch the reminders and show the new ones.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class ReminderAlarm : BroadcastReceiver
{
	public override void OnReceive(Context? context, Intent? intent)
	{
		var pending = GoAsync();

		Task.Run(async () =>
		{
			try
			{
				if (IPlatformApplication.Current?.Services.GetService<Reminders>() is { } reminders)
					await reminders.CheckAsync();
			}
			finally
			{
				pending?.Finish();
			}
		});
	}
}

/// <summary>
/// Mark paid on a bill reminder: pays the occurrence that is due with
/// the bill's own amount and account, today, writing the expense, the
/// way the app's pay screen does by default. Offline it waits in the
/// outbox like any other change.
/// </summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class MarkPaidReceiver : BroadcastReceiver
{
	private static readonly TimeSpan Briefly = TimeSpan.FromSeconds(5);

	public override void OnReceive(Context? context, Intent? intent)
	{
		var number = intent?.GetIntExtra(AndroidNotifier.NumberExtra, 0) ?? 0;
		var id = intent?.GetIntExtra(AndroidNotifier.IdExtra, 0) ?? 0;

		if (number == 0 || id == 0)
			return;

		var pending = GoAsync();

		Task.Run(async () =>
		{
			try
			{
				await PayAsync(number, id);
			}
			catch (Exception)
			{
				AndroidNotifier.Say(number, "Not marked paid", "Something went wrong. Tap to open the bill and pay it there.", id);
			}
			finally
			{
				pending?.Finish();
			}
		});
	}

	private static async Task PayAsync(int number, int id)
	{
		if (IPlatformApplication.Current?.Services is not { } services)
		{
			AndroidNotifier.Say(number, "Not marked paid", "Tap to open the bill and pay it there.", id);
			return;
		}

		var api = services.GetRequiredService<ApiClient>();
		var data = services.GetRequiredService<DataStore>();
		var changes = services.GetRequiredService<Changes>();
		var session = services.GetRequiredService<Session>();

		AndroidNotifier.Say(number, "Marking it paid…", null, id, goneAfter: TimeSpan.FromMinutes(1), working: true);

		BillResponse? bill;

		try
		{
			var details = await api.GetAsync<BillDetailsResponse>($"bills/{id}");
			await data.LoadAsync(BillRoutes.CacheKeyOf(id), () => Task.FromResult(details));
			bill = details.Bill;
		}
		catch (OfflineException)
		{
			// The last copy; if the bill has moved on since, the server
			// turns the payment down when it goes (DueDate says which one).
			bill = (await data.CachedAsync<BillDetailsResponse>(BillRoutes.CacheKeyOf(id)))?.Bill
				?? (await data.CachedAsync<List<BillResponse>>(BillRoutes.CacheKey))?.FirstOrDefault(b => b.Id == id);
		}
		catch (ApiException ex)
		{
			AndroidNotifier.Say(number, "Not marked paid", ex.Message, id);
			return;
		}

		if (bill == null)
		{
			AndroidNotifier.Say(number, "Not marked paid", "No connection. Tap to open the bill and pay it once you're back online.", id);
			return;
		}

		if (!bill.IsActive)
		{
			AndroidNotifier.Say(number, $"{bill.Name} is paused", "Tap to open it; turn it back on to record payments.", id);
			return;
		}

		if (bill.AccountId is not { } accountId)
		{
			AndroidNotifier.Say(number, $"Pay {bill.Name} in the app", "It has no account to pay from. Tap to choose one.", id);
			return;
		}

		var request = new BillPaymentRequest
		{
			DueDate = bill.NextDueDate,
			PaidDate = DateOnly.FromDateTime(DateTime.Today),
			Amount = bill.Amount,
			AccountId = accountId,
			RecordExpense = true
		};

		try
		{
			var result = await changes.SendAsync<BillDetailsResponse>(HttpMethod.Post, $"bills/{bill.Id}/pay", request,
				$"{bill.Name} due {Display.Date(bill.NextDueDate, session.Me?.DateFormat)}: {Amounts.Format(bill.Amount, bill.Currency)} paid",
				BillRoutes.GroupOf(bill.Id));

			if (result.Value != null)
				await data.LoadAsync(BillRoutes.CacheKeyOf(bill.Id), () => Task.FromResult(result.Value));

			AndroidNotifier.Say(number, $"{bill.Name} marked paid",
				result.Queued ? "Saved on your phone — it goes when you're back online." : null,
				bill.Id, goneAfter: Briefly);
		}
		catch (ApiException ex)
		{
			AndroidNotifier.Say(number, $"{bill.Name} not marked paid", ex.Message, bill.Id);
		}
	}
}

/// <summary>Snooze on a bill reminder: gone now, back tomorrow morning.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class SnoozeReceiver : BroadcastReceiver
{
	public override void OnReceive(Context? context, Intent? intent)
	{
		var number = intent?.GetIntExtra(AndroidNotifier.NumberExtra, 0) ?? 0;
		var key = intent?.GetStringExtra(AndroidNotifier.KeyExtra);

		if (number != 0)
			NotificationManagerCompat.From(Android.App.Application.Context).Cancel(number);

		if (!string.IsNullOrEmpty(key))
			Reminders.Snooze(key);
	}
}

/// <summary>Alarms do not survive a restart; this sets the check again.</summary>
[BroadcastReceiver(Enabled = true, Exported = true)]
[IntentFilter([Intent.ActionBootCompleted])]
public sealed class RestartReceiver : BroadcastReceiver
{
	public override void OnReceive(Context? context, Intent? intent)
	{
		if (intent?.Action != Intent.ActionBootCompleted)
			return;

		if (IPlatformApplication.Current?.Services.GetService<Reminders>() is { On: true } reminders &&
			Preferences.Get("signed_in", false))
		{
			new AndroidNotifier().Schedule(true);
		}
	}
}
