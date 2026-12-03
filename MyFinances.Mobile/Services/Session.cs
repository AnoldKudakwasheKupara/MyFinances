using System.Text.Json;
using MyFinances.Contracts;
using MyFinances.Mobile.Core;

namespace MyFinances.Mobile.Services;

/// <summary>
/// Who is signed in and to which server. The tokens live in Android's
/// encrypted storage; only the server address and a "signed in" flag,
/// neither of them secret, are kept as plain preferences so the app
/// knows at start which page to open.
/// </summary>
public sealed class Session : ISession
{
	private const string ServerKey = "server";
	private const string SignedInKey = "signed_in";
	private const string TokensKey = "tokens";
	private const string MeKey = "me";

	private StoredTokens? _tokens;
	private MeResponse? _me;

	/// <summary>Raised when the server no longer accepts the tokens, or on sign-out.</summary>
	public event Action? SignedOut;

	/// <summary>Raised when the person's details arrive or are cleared.</summary>
	public event Action? MeChanged;

	/// <summary>
	/// The website this app was built for. A development build talks to
	/// the website on this computer, as the emulator sees it; a release
	/// build has the live address built in (MyFinancesServer in the
	/// project file), so the APK works as soon as it is installed.
	/// </summary>
	public static string DefaultServer =>
#if DEBUG
		"http://10.0.2.2:5180";
#else
		BuiltInServer;
#endif

	/// <summary>The address given at build time with -p:MyFinancesServer=https://….</summary>
	public static string BuiltInServer =>
		typeof(Session).Assembly
			.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
			.OfType<System.Reflection.AssemblyMetadataAttribute>()
			.FirstOrDefault(a => a.Key == "MyFinancesServer")?.Value ?? string.Empty;

	/// <summary>
	/// The first APK was built for an address where MyFinances never
	/// ran; a phone that saved it is moved to the built-in one.
	/// </summary>
	private const string WrongFirstAddress = "https://myfinances.onrender.com";

	public string ServerUrl
	{
		get
		{
#if !DEBUG
			// A release build always talks to the website it was built for.
			if (!string.IsNullOrEmpty(BuiltInServer))
				return BuiltInServer;
#endif
			var saved = Preferences.Get(ServerKey, null);

			if (string.Equals(saved, WrongFirstAddress, StringComparison.OrdinalIgnoreCase))
			{
				Preferences.Remove(ServerKey);
				saved = null;
			}

			return saved ?? DefaultServer;
		}
		set
		{
			var url = value.Trim().TrimEnd('/');

			// The built-in address is not saved, so a later version's address takes over.
			if (url == DefaultServer)
				Preferences.Remove(ServerKey);
			else
				Preferences.Set(ServerKey, url);
		}
	}

	public bool IsSignedIn => Preferences.Get(SignedInKey, false);

	/// <summary>The signed-in person, once the app has asked the server.</summary>
	public MeResponse? Me
	{
		get => _me ??= Remembered();
		set
		{
			_me = value;

			if (value == null)
				Preferences.Remove(MeKey);
			else
				Preferences.Set(MeKey, JsonSerializer.Serialize(value, ApiClient.Json));

			MeChanged?.Invoke();
		}
	}

	/// <summary>The details last fetched, for opening without a connection.</summary>
	private static MeResponse? Remembered()
	{
		var json = Preferences.Get(MeKey, null);

		try
		{
			return json == null ? null : JsonSerializer.Deserialize<MeResponse>(json, ApiClient.Json);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>
	/// Why an address cannot be used, or null when it can. Passwords
	/// and tokens only ever travel over https; plain http is allowed
	/// in development builds, for the website on this computer.
	/// </summary>
	public static string? CheckServer(string url)
	{
		if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
			return "Enter the website's address, such as https://myfinances.example.com.";

		if (uri.Scheme == Uri.UriSchemeHttps)
			return null;

#if DEBUG
		if (uri.Scheme == Uri.UriSchemeHttp)
			return null;
#endif

		return "The address must start with https://, so your password travels encrypted.";
	}

	public async Task StoreAsync(TokenResponse tokens)
	{
		_tokens = StoredTokens.From(tokens);

		await SecureStorage.Default.SetAsync(TokensKey, JsonSerializer.Serialize(_tokens));
		Preferences.Set(SignedInKey, true);
	}

	public async Task<StoredTokens?> TokensAsync()
	{
		if (_tokens != null)
			return _tokens;

		try
		{
			var json = await SecureStorage.Default.GetAsync(TokensKey);
			_tokens = json == null ? null : JsonSerializer.Deserialize<StoredTokens>(json);
		}
		catch (Exception)
		{
			// Encrypted storage can be lost when the phone's keys change
			// (a restore to a new phone, say). Signing in again fixes it.
			_tokens = null;
		}

		return _tokens;
	}

	public void SignOut()
	{
		_tokens = null;
		Me = null;
		SecureStorage.Default.Remove(TokensKey);
		Preferences.Set(SignedInKey, false);

		SignedOut?.Invoke();
	}
}
