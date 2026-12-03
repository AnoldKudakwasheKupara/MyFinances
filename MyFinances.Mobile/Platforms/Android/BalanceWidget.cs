using System.Globalization;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile;

/// <summary>
/// The home-screen widget: total available, spent this month, when that
/// was, and a gold "+ Add". It shows what <see cref="Widget.Update(string, string)"/>
/// kept in Preferences after the last dashboard load (it fetches nothing
/// itself), as dots while amounts are hidden. Tapping it opens the app;
/// "+ Add" opens it on quick add.
/// </summary>
/// <remarks>
/// The Java name is fixed so widgets already on home screens survive a
/// change of namespace or assembly.
/// </remarks>
[BroadcastReceiver(Name = "com.myfinances.app.BalanceWidget", Label = "@string/widget_label", Exported = true, Enabled = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/balance_widget_info")]
public sealed class BalanceWidget : AppWidgetProvider
{
	/// <summary>The extra MainActivity reads to know where to open.</summary>
	public const string OpenExtra = "open";

	/// <summary><see cref="OpenExtra"/>'s value for quick add.</summary>
	public const string QuickAdd = "quick-add";

	private const string HideAmountsKey = "hide_amounts";

	public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
	{
		if (context == null || manager == null || ids is not { Length: > 0 })
			return;

		manager.UpdateAppWidget(ids, Draw(context));
	}

	/// <summary>Draws every MyFinances widget on the home screen again.</summary>
	public static void RedrawAll()
	{
		var context = Android.App.Application.Context;
		var manager = AppWidgetManager.GetInstance(context);

		if (manager == null)
			return;

		var ids = manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(BalanceWidget))));

		if (ids is { Length: > 0 })
			manager.UpdateAppWidget(ids, Draw(context));
	}

	private static RemoteViews Draw(Context context)
	{
		var views = new RemoteViews(context.PackageName, Resource.Layout.balance_widget);

		var balance = Preferences.Get(Widget.BalanceKey, null as string);
		var spent = Preferences.Get(Widget.SpentKey, null as string);
		var updated = Preferences.Get(Widget.UpdatedKey, 0L);
		var hidden = Preferences.Get(HideAmountsKey, false);

		views.SetTextViewText(Resource.Id.widget_balance, Shown(balance, hidden));
		views.SetTextViewText(Resource.Id.widget_spent, Shown(spent, hidden));
		views.SetTextViewText(Resource.Id.widget_updated, balance == null || updated == 0
			? context.GetString(Resource.String.widget_not_loaded)
			: Updated(context, DateTimeOffset.FromUnixTimeMilliseconds(updated).ToLocalTime()));

		views.SetOnClickPendingIntent(Resource.Id.widget_root, OpenApp(context));
		views.SetOnClickPendingIntent(Resource.Id.widget_add, OpenQuickAdd(context));

		return views;
	}

	private static string Shown(string? amount, bool hidden) =>
		amount == null ? "—" : hidden ? Amounts.Mask : amount;

	/// <summary>"Updated 2 Dec, 14:05" (or 2:05 PM, as the phone tells the time).</summary>
	private static string Updated(Context context, DateTimeOffset when)
	{
		var time = Android.Text.Format.DateFormat.Is24HourFormat(context) ? "HH:mm" : "h:mm tt";
		return $"Updated {when.ToString($"d MMM, {time}", CultureInfo.CurrentCulture)}";
	}

	/// <summary>The app as it was left, as the launcher icon opens it.</summary>
	private static PendingIntent OpenApp(Context context)
	{
		var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!)
			?? new Intent(context, typeof(MainActivity));

		open.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);

		return PendingIntent.GetActivity(context, 1, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
	}

	/// <summary>MainActivity with open=quick-add; it routes to quick add.</summary>
	private static PendingIntent OpenQuickAdd(Context context)
	{
		var open = new Intent(context, typeof(MainActivity));
		open.SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
		open.PutExtra(OpenExtra, QuickAdd);

		return PendingIntent.GetActivity(context, 2, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
	}
}
