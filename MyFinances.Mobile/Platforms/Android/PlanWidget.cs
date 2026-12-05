using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Views;
using Android.Widget;
using MyFinances.Entities;
using MyFinances.Mobile.Pages;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile;

/// <summary>
/// The plan widget: left to spend this cycle, the verdict and the days
/// left. It shows what <see cref="Widget.UpdatePlan"/> kept in Preferences
/// after the app last loaded the running cycle (it fetches nothing
/// itself), and "Hidden" while amounts are hidden. The days left are
/// counted from the cycle's last day each time it is drawn, so Android's
/// half-hourly wake-up keeps them right with the app closed. Tapping it
/// opens the app on the Plan page.
/// </summary>
/// <remarks>
/// The Java name is fixed so widgets already on home screens survive a
/// change of namespace or assembly.
/// </remarks>
[BroadcastReceiver(Name = "com.myfinances.app.PlanWidget", Label = "@string/plan_widget_label", Exported = true, Enabled = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/plan_widget_info")]
public sealed class PlanWidget : AppWidgetProvider
{
	private const string HideAmountsKey = "hide_amounts";

	public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
	{
		if (context == null || manager == null || ids is not { Length: > 0 })
			return;

		manager.UpdateAppWidget(ids, Draw(context));
	}

	/// <summary>Draws every plan widget on the home screen again.</summary>
	public static void RedrawAll()
	{
		var context = Android.App.Application.Context;
		var manager = AppWidgetManager.GetInstance(context);

		if (manager == null)
			return;

		var ids = manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(PlanWidget))));

		if (ids is { Length: > 0 })
			manager.UpdateAppWidget(ids, Draw(context));
	}

	private static RemoteViews Draw(Context context)
	{
		var views = new RemoteViews(context.PackageName, Resource.Layout.plan_widget);

		var state = Preferences.Get(Widget.PlanStateKey, null as string);
		var left = Preferences.Get(Widget.PlanLeftKey, null as string);
		var verdict = Preferences.Get(Widget.PlanVerdictKey, null as string);
		var end = Preferences.Get(Widget.PlanEndKey, null as string);
		var hidden = Preferences.Get(HideAmountsKey, false);
		var today = DateOnly.FromDateTime(DateTime.Today);

		if (state == null)
		{
			// Nothing loaded yet.
			views.SetTextViewText(Resource.Id.plan_widget_amount, context.GetString(Resource.String.widget_empty_amount));
			views.SetViewVisibility(Resource.Id.plan_widget_verdict, ViewStates.Gone);
			views.SetTextViewText(Resource.Id.plan_widget_days, context.GetString(Resource.String.widget_not_loaded));
		}
		else if (state == Widget.NoPlan)
		{
			views.SetTextViewText(Resource.Id.plan_widget_amount, "No plan yet");
			views.SetViewVisibility(Resource.Id.plan_widget_verdict, ViewStates.Gone);
			views.SetTextViewText(Resource.Id.plan_widget_days, "Tap to make your monthly plan");
		}
		else
		{
			var last = DateOnly.TryParse(end, System.Globalization.CultureInfo.InvariantCulture, out var e) ? e : today;
			var days = last.DayNumber - today.DayNumber + 1;

			views.SetTextViewText(Resource.Id.plan_widget_amount, hidden ? "Hidden" : left ?? context.GetString(Resource.String.widget_empty_amount));

			if (days < 1)
			{
				// The cycle ended since the app last loaded it.
				views.SetViewVisibility(Resource.Id.plan_widget_verdict, ViewStates.Gone);
				views.SetTextViewText(Resource.Id.plan_widget_days, "This cycle has ended. Open to see the new one");
			}
			else
			{
				var v = Enum.TryParse<PlanVerdict>(verdict, out var parsed) ? parsed : PlanVerdict.OnTrack;
				var (pill, ink) = v switch
				{
					PlanVerdict.OnTrack => (Resource.Drawable.plan_widget_pill_on_track, Resource.Color.plan_widget_in),
					PlanVerdict.AtRisk => (Resource.Drawable.plan_widget_pill_at_risk, Resource.Color.plan_widget_amber),
					_ => (Resource.Drawable.plan_widget_pill_off_plan, Resource.Color.plan_widget_over)
				};

				views.SetViewVisibility(Resource.Id.plan_widget_verdict, ViewStates.Visible);
				views.SetTextViewText(Resource.Id.plan_widget_verdict, Contracts.Plans.Text(v));
				views.SetInt(Resource.Id.plan_widget_verdict, "setBackgroundResource", pill);
				views.SetTextColor(Resource.Id.plan_widget_verdict, new Android.Graphics.Color(context.GetColor(ink)));
				views.SetTextViewText(Resource.Id.plan_widget_days, days == 1 ? "Last day of the cycle" : $"{days} days left");
			}
		}

		views.SetOnClickPendingIntent(Resource.Id.plan_widget_root, OpenPlan(context));

		return views;
	}

	/// <summary>MainActivity with open=plan-month; it routes to the Plan page.</summary>
	private static PendingIntent OpenPlan(Context context)
	{
		var open = new Intent(context, typeof(MainActivity));
		open.SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
		open.PutExtra(MainActivity.OpenExtra, MonthPlanRoutes.Month);

		return PendingIntent.GetActivity(context, 3, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
	}
}
