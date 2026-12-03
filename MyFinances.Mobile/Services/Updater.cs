using MyFinances.Mobile.Core;

namespace MyFinances.Mobile.Services;

/// <summary>
/// The app keeps itself up to date, as Fiscal Star does: when it opens
/// (and at most every six hours after) it asks the website for a newer
/// version, downloads it in the background and checks its fingerprint.
/// Android then needs one tap on Install, since only the Play Store may
/// install without asking; the dashboard and Settings show that tap as
/// soon as the download is ready.
/// </summary>
public sealed class Updater(Session session)
{
	private DateTimeOffset _lastCheck = DateTimeOffset.MinValue;
	private Task? _running;

	/// <summary>A downloaded, checked update waiting for the Install tap; null when the app is up to date.</summary>
	public AppUpdate? Ready { get; private set; }

	/// <summary>Raised on the main thread when an update has been downloaded.</summary>
	public event Action? Changed;

	public static string RunningVersion => AppInfo.Current.VersionString;

	public static int RunningCode => int.TryParse(AppInfo.Current.BuildString, out var code) ? code : 0;

	private static string File(AppUpdate update) =>
		Path.Combine(FileSystem.CacheDirectory, "updates", $"MyFinances-{update.VersionCode}.apk");

	/// <summary>Checks now unless checked recently (or <paramref name="force"/>); downloads a newer version in the background.</summary>
	public Task CheckAsync(bool force = false)
	{
		if (_running is { IsCompleted: false })
			return _running;

		if (!force && DateTimeOffset.UtcNow - _lastCheck < AppUpdates.CheckEvery)
			return Task.CompletedTask;

		_running = Task.Run(CheckNowAsync);
		return _running;
	}

	private async Task CheckNowAsync()
	{
		_lastCheck = DateTimeOffset.UtcNow;

		if (!Uri.TryCreate(session.ServerUrl, UriKind.Absolute, out var server))
			return;

		try
		{
			using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
			var update = await AppUpdates.CheckAsync(http, server, RunningCode);

			if (update == null)
				return;

			var file = File(update);

			if (AppUpdates.Matches(file, update.Sha256) || await AppUpdates.DownloadAsync(http, update, file))
			{
				Ready = update;
				MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
			}
		}
		catch (Exception)
		{
			// An update is never worth a crash; the next check tries again.
		}
	}

	/// <summary>Hands the downloaded update to Android's installer, which asks the person to tap Install.</summary>
	public async Task InstallAsync()
	{
		if (Ready is not { } update || !System.IO.File.Exists(File(update)))
			return;

		await Launcher.Default.OpenAsync(new OpenFileRequest("Update MyFinances",
			new ReadOnlyFile(File(update), "application/vnd.android.package-archive")));
	}
}
