using System.Text.Json;

namespace MyFinances.Mobile.Services;

/// <summary>
/// The last copy of each screen's data, kept on the phone so the app
/// opens without signal and says how old what it shows is. Cleared on
/// sign-out, so the next person to sign in sees nothing of it.
/// </summary>
public sealed class Cache
{
	private readonly string _folder = Path.Combine(FileSystem.AppDataDirectory, "cache");

	/// <summary>
	/// Keeps a copy. Written to a file of its own first and then moved
	/// into place, so a copy is never half-written. A copy that cannot
	/// be kept (a full phone, say) is skipped: it is only a convenience.
	/// </summary>
	public async Task SaveAsync<T>(string key, T value)
	{
		var temp = Path.Combine(_folder, $"{key}.{Guid.NewGuid():N}.tmp");

		try
		{
			Directory.CreateDirectory(_folder);

			var entry = new Entry<T>(DateTimeOffset.UtcNow, value);

			await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(entry, ApiClient.Json));
			File.Move(temp, PathOf(key), overwrite: true);
		}
		catch (IOException)
		{
			File.Delete(temp);
		}
		catch (UnauthorizedAccessException)
		{
			File.Delete(temp);
		}
	}

	public async Task<(T? Value, DateTimeOffset? SavedAt)> LoadAsync<T>(string key)
	{
		var path = PathOf(key);

		if (!File.Exists(path))
			return (default, null);

		try
		{
			var entry = JsonSerializer.Deserialize<Entry<T>>(await File.ReadAllTextAsync(path), ApiClient.Json);
			return entry == null ? (default, null) : (entry.Value, entry.SavedAt);
		}
		catch (JsonException)
		{
			// Written by an older version of the app; it will be replaced.
			return (default, null);
		}
	}

	public void Clear()
	{
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, recursive: true);
	}

	private string PathOf(string key) => Path.Combine(_folder, key + ".json");

	private sealed record Entry<T>(DateTimeOffset SavedAt, T Value);
}
