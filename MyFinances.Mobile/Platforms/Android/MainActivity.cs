using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using AndroidX.Core.View;

namespace MyFinances.Mobile;

// Home-screen shortcuts (long-press the icon) arrive as this intent.
[IntentFilter([Microsoft.Maui.ApplicationModel.Platform.Intent.ActionAppAction], Categories = [Android.Content.Intent.CategoryDefault])]
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);

		// With the app lock on, no screenshot of money in the recent-apps list.
		Services.AppLock.ProtectWindow(this);

		StatusBarFollowsTheme();

		if (Microsoft.Maui.Controls.Application.Current is { } app)
			app.RequestedThemeChanged += (_, _) => StatusBarFollowsTheme();

		OpenReminder(Intent);
		OpenRequested(Intent);
	}

	/// <summary>A reminder, shortcut or widget tapped while the app was already open.</summary>
	protected override void OnNewIntent(Android.Content.Intent? intent)
	{
		base.OnNewIntent(intent);
		Microsoft.Maui.ApplicationModel.Platform.OnNewIntent(intent);
		OpenReminder(intent);
		OpenRequested(intent);
	}

	protected override void OnResume()
	{
		base.OnResume();
		Microsoft.Maui.ApplicationModel.Platform.OnResume(this);
	}

	/// <summary>The extra a widget button sets to open a screen, such as "quick-add".</summary>
	public const string OpenExtra = "open";

	private static void OpenRequested(Android.Content.Intent? intent)
	{
		var route = intent?.GetStringExtra(OpenExtra);

		if (string.IsNullOrEmpty(route))
			return;

		intent!.RemoveExtra(OpenExtra);

		// Only the screens a widget may open.
		if (route == AppShell.Routes.QuickAdd || route == Pages.MonthPlanRoutes.Month)
			App.OpenWhenReady(route);
	}

	private static void OpenReminder(Android.Content.Intent? intent)
	{
		var kind = intent?.GetStringExtra(AndroidNotifier.KindExtra);

		if (string.IsNullOrEmpty(kind))
			return;

		var id = intent!.GetIntExtra(AndroidNotifier.IdExtra, 0);
		intent.RemoveExtra(AndroidNotifier.KindExtra);

		// The window may still be opening; the shell takes the route once it is there.
		MainThread.BeginInvokeOnMainThread(async () =>
		{
			for (var i = 0; i < 20 && Shell.Current == null; i++)
				await Task.Delay(250);

			if (Shell.Current != null && Services.Reminders.RouteFor(kind, id == 0 ? null : id) is { } route)
				await Shell.Current.GoToAsync(route);
		});
	}

	public override void OnConfigurationChanged(Configuration newConfig)
	{
		base.OnConfigurationChanged(newConfig);
		StatusBarFollowsTheme();
	}

	/// <summary>
	/// The status bar is always on green (the app's frame, or the
	/// sign-in page's band), so its clock and icons are always light.
	/// The bar at the bottom sits on the page, light or dark with the
	/// theme, so its handle takes the opposite shade.
	/// </summary>
	private void StatusBarFollowsTheme()
	{
		if (Window == null)
			return;

		var dark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == Microsoft.Maui.ApplicationModel.AppTheme.Dark;
		if (WindowCompat.GetInsetsController(Window, Window.DecorView) is not { } bars)
			return;

		bars.AppearanceLightStatusBars = false;
		bars.AppearanceLightNavigationBars = !dark;
	}
}
