using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace MyFinances.Mobile;

/// <summary>
/// Installs a downloaded update through Android's package installer,
/// with the app itself as the installer. Once the app has installed a
/// version of itself this way, Android 12 and later let it install the
/// next ones without asking; until then (and on older Android) Android
/// shows its usual Update screen once.
/// </summary>
public static class SelfInstaller
{
	private static Context Context => Android.App.Application.Context;

	/// <summary>Set when the package installer turned an update down; the app then uses Android's plain Install screen.</summary>
	public const string FailedKey = "self_install_failed";

	public static bool HasFailed => Preferences.Get(FailedKey, false);

	/// <summary>
	/// True when Android should install an update without asking:
	/// Android 12 or later, and the person has let MyFinances install
	/// apps (asked once, the first time an update goes in). Should
	/// Android want a tap after all, the Install button stays.
	/// </summary>
	public static bool CanUpdateQuietly
	{
		get
		{
			if (Build.VERSION.SdkInt < BuildVersionCodes.S)
				return false;

			try
			{
				return Context.PackageManager!.CanRequestPackageInstalls();
			}
			catch (Exception)
			{
				return false;
			}
		}
	}

	/// <summary>Hands the APK to the package installer. Android closes and restarts the app when it is done.</summary>
	public static void Install(string apk)
	{
		var installer = Context.PackageManager!.PackageInstaller;
		var settings = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
		settings.SetAppPackageName(Context.PackageName);

		if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
			settings.SetRequireUserAction((int)PackageInstallUserAction.NotRequired);

		var id = installer.CreateSession(settings);

		using var session = installer.OpenSession(id);

		using (var input = File.OpenRead(apk))
		using (var output = session.OpenWrite("MyFinances.apk", 0, input.Length))
		{
			input.CopyTo(output);
			session.Fsync(output);
		}

		// The installer writes the outcome into this intent, so it must be mutable.
		var flags = PendingIntentFlags.UpdateCurrent |
			(Build.VERSION.SdkInt >= BuildVersionCodes.S ? PendingIntentFlags.Mutable : 0);

		var done = PendingIntent.GetBroadcast(Context, id, new Intent(Context, typeof(InstallResultReceiver)), flags)!;

		session.Commit(done.IntentSender);
	}
}

/// <summary>
/// The installer's answer. When Android wants the person to confirm
/// (the first self-installed update), its Update screen is opened.
/// </summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class InstallResultReceiver : BroadcastReceiver
{
	public override void OnReceive(Context? context, Intent? intent)
	{
		if (context == null || intent == null)
			return;

		var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);

		if (status is PackageInstallStatus.Success)
		{
			Preferences.Remove(SelfInstaller.FailedKey);
			return;
		}

		if (status != PackageInstallStatus.PendingUserAction)
		{
			// Not cancelled by the person: something in the way. Fall back next time.
			if (status != PackageInstallStatus.FailureAborted)
				Preferences.Set(SelfInstaller.FailedKey, true);

			return;
		}

		var confirm = Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
			? intent.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent
#pragma warning disable CA1422
			: intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;
#pragma warning restore CA1422

		if (confirm == null)
			return;

		confirm.AddFlags(ActivityFlags.NewTask);

		try
		{
			context.StartActivity(confirm);
		}
		catch (Exception)
		{
			// Not allowed from the background; the app's Install button stays.
		}
	}
}
