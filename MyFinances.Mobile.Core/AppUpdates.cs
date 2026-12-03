using System.Security.Cryptography;
using System.Text.Json;

namespace MyFinances.Mobile.Core;

/// <summary>A newer Android app on the server: its version, where it is, and its SHA-256.</summary>
public sealed record AppUpdate(int VersionCode, string Version, Uri Download, string Sha256);

/// <summary>
/// Keeps the Android app up to date from the website it was built for, as
/// Fiscal Star does. scripts/release-apk.ps1 builds and signs the app,
/// puts it in the website's wwwroot/app folder and lists it in
/// {server}/app/latest.json ("android": path, sha256, versionCode,
/// version). The app checks that file, downloads a newer version by
/// itself and checks its SHA-256; Android then asks the person to tap
/// Install (only the Play Store may install without asking).
/// </summary>
public static class AppUpdates
{
	public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

	/// <summary>The folder on the website where latest.json and the app are.</summary>
	public static Uri Folder(Uri server)
	{
		ArgumentNullException.ThrowIfNull(server);
		return new Uri(server.AbsoluteUri.TrimEnd('/') + "/app/");
	}

	/// <summary>The newer version listed in latest.json; null when there is none.</summary>
	public static AppUpdate? Newer(string latestJson, Uri server, int runningVersionCode)
	{
		try
		{
			using var doc = JsonDocument.Parse(latestJson);

			if (!doc.RootElement.TryGetProperty("android", out var android) || android.ValueKind != JsonValueKind.Object)
				return null;

			var code = android.TryGetProperty("versionCode", out var c) && c.TryGetInt32(out var n) ? n : 0;
			var path = android.TryGetProperty("path", out var p) ? p.GetString() : null;
			var sha = android.TryGetProperty("sha256", out var s) ? s.GetString() : null;
			var version = android.TryGetProperty("version", out var v) ? v.GetString() : null;

			if (code <= runningVersionCode || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(sha))
				return null;

			var download = new Uri(Folder(server), path);

			// Only from the website itself, never somewhere latest.json points elsewhere.
			if (!string.Equals(download.Host, server.Host, StringComparison.OrdinalIgnoreCase))
				return null;

			return new AppUpdate(code, version ?? code.ToString(System.Globalization.CultureInfo.InvariantCulture), download, sha.ToLowerInvariant());
		}
		catch (Exception ex) when (ex is JsonException or UriFormatException or InvalidOperationException)
		{
			return null;
		}
	}

	/// <summary>Asks the website; null when there is nothing newer or it cannot be reached (it tries again later).</summary>
	public static async Task<AppUpdate?> CheckAsync(HttpClient http, Uri server, int runningVersionCode, CancellationToken ct = default)
	{
		ArgumentNullException.ThrowIfNull(http);

		try
		{
			var json = await http.GetStringAsync(new Uri(Folder(server), "latest.json"), ct).ConfigureAwait(false);
			return Newer(json, server, runningVersionCode);
		}
		catch (Exception ex) when (ApiClient.IsNoConnection(ex) && !ct.IsCancellationRequested)
		{
			return null;
		}
	}

	/// <summary>
	/// Downloads the update to <paramref name="file"/> and checks its
	/// SHA-256; false (and nothing left behind) when the download fails or
	/// does not match, so a damaged or altered file is never offered for
	/// installing.
	/// </summary>
	public static async Task<bool> DownloadAsync(HttpClient http, AppUpdate update, string file, CancellationToken ct = default)
	{
		ArgumentNullException.ThrowIfNull(http);
		ArgumentNullException.ThrowIfNull(update);

		var partial = file + ".part";

		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);

			await using (var source = await http.GetStreamAsync(update.Download, ct).ConfigureAwait(false))
			await using (var target = File.Create(partial))
			{
				await source.CopyToAsync(target, ct).ConfigureAwait(false);
			}

			if (!Matches(partial, update.Sha256))
			{
				File.Delete(partial);
				return false;
			}

			File.Move(partial, file, overwrite: true);
			return true;
		}
		catch (Exception ex) when (ApiClient.IsNoConnection(ex) && !ct.IsCancellationRequested)
		{
			if (File.Exists(partial))
				File.Delete(partial);

			return false;
		}
	}

	/// <summary>Whether a file already downloaded is this update, so it is not downloaded twice.</summary>
	public static bool Matches(string file, string sha256)
	{
		if (!File.Exists(file))
			return false;

		using var stream = File.OpenRead(file);
		return string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)), sha256, StringComparison.OrdinalIgnoreCase);
	}
}
