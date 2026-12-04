using System.Security.Cryptography;
using System.Text;
using MyFinances.Contracts;
using MyFinances.Mobile.Core;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

public partial class SignInPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly Session _session;
	private readonly Updater _updater;

	/// <summary>A sign-in through Google and the like that still needs the authenticator code.</summary>
	private ExternalTokenRequest? _waitingForCode;

	public SignInPage(ApiClient api, Session session, Updater updater)
	{
		InitializeComponent();

		_api = api;
		_session = session;
		_updater = updater;

		ShowServer();

#if !DEBUG
		// The app is built for one website; there is nothing to change.
		ServerRow.IsVisible = false;
#endif

		_updater.Changed += ShowUpdate;
		ShowUpdate();
	}

	private void ShowUpdate()
	{
		UpdateButton.IsVisible = _updater.Ready != null;

		if (_updater.Ready is { } update)
			UpdateButton.Text = $"Install MyFinances {update.Version}";
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await ShowProvidersAsync();
	}

	private const string ProvidersKey = "sign_in_providers";

	/// <summary>
	/// The website's other ways in, as buttons. The last list the
	/// website gave shows at once (Google, before the first answer, in
	/// a release build); the website is then asked again, patiently,
	/// since a free Render site takes about a minute to wake.
	/// </summary>
	private async Task ShowProvidersAsync()
	{
		ShowProviders(RememberedProviders());

		if (Session.CheckServer(_session.ServerUrl) != null)
			return;

		for (var attempt = 0; attempt < 4; attempt++)
		{
			try
			{
				var providers = await _api.ProvidersAsync(_session.ServerUrl);
				Preferences.Set(ProvidersKey, System.Text.Json.JsonSerializer.Serialize(providers, ApiClient.Json));
				ShowProviders(providers);
				return;
			}
			catch (Exception)
			{
				await Task.Delay(TimeSpan.FromSeconds(5));
			}
		}
	}

	private static List<ExternalProviderResponse> RememberedProviders()
	{
		try
		{
			if (Preferences.Get(ProvidersKey, null) is { } json &&
				System.Text.Json.JsonSerializer.Deserialize<List<ExternalProviderResponse>>(json, ApiClient.Json) is { } saved)
			{
				return saved;
			}
		}
		catch (Exception)
		{
			// Not readable: fall back to the default below.
		}

#if DEBUG
		return [];
#else
		return [new ExternalProviderResponse("Google", "Google")];
#endif
	}

	private void ShowProviders(List<ExternalProviderResponse> providers)
	{
		ProviderButtons.Children.Clear();

		foreach (var provider in providers)
		{
			var button = new Button { Text = $"Continue with {provider.Name}", Style = (Style)Application.Current!.Resources["LightButton"] };
			button.Clicked += async (_, _) => await SignInWithAsync(provider);
			ProviderButtons.Children.Add(button);
		}

		ProvidersSection.IsVisible = providers.Count > 0;
	}

	/// <summary>
	/// Off to the website in a browser tab, which signs in with the
	/// provider and comes back to the app with a code. The secret made
	/// here never leaves the phone until it goes with that code.
	/// </summary>
	private async Task SignInWithAsync(ExternalProviderResponse provider)
	{
		var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
		var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

		WebAuthenticatorResult result;

		try
		{
			ErrorBox.IsVisible = false;

			result = await WebAuthenticator.Default.AuthenticateAsync(
				ApiClient.ExternalSignInUrl(_session.ServerUrl, provider.Scheme, challenge),
				new Uri(AppSignIn.Callback));
		}
		catch (TaskCanceledException)
		{
			return;
		}
		catch (Exception)
		{
			ShowError($"The browser couldn't open to sign in with {provider.Name}.");
			return;
		}

		if (result.Properties.TryGetValue("error", out var error) && !string.IsNullOrEmpty(error))
		{
			ShowError(error);
			return;
		}

		if (!result.Properties.TryGetValue("code", out var code) || string.IsNullOrEmpty(code))
		{
			ShowError($"Signing in with {provider.Name} didn't finish. Try again.");
			return;
		}

		await FinishAsync(new ExternalTokenRequest(code, verifier));
	}

	private Task FinishAsync(ExternalTokenRequest request)
	{
		_waitingForCode = request;

		return SignInAsync(() => _api.ExternalSignInAsync(_session.ServerUrl, request with
		{
			TwoFactorCode = CodeSection.IsVisible ? Code.Text?.Trim() : null
		}));
	}

	private static string Base64Url(byte[] bytes) =>
		Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	private async void OnInstallUpdate(object? sender, EventArgs e) => await _updater.InstallAsync();

	private async void OnSignIn(object? sender, EventArgs e)
	{
		// Back from Google and the like, with the authenticator code typed.
		if (_waitingForCode is { } waiting && CodeSection.IsVisible && string.IsNullOrEmpty(Password.Text))
		{
			await FinishAsync(waiting);
			return;
		}

		_waitingForCode = null;

		var email = Email.Text?.Trim() ?? string.Empty;
		var password = Password.Text ?? string.Empty;

		if (email.Length == 0 || password.Length == 0)
		{
			ShowError("Enter your email and password.");
			return;
		}

		if (Session.CheckServer(_session.ServerUrl) is { } badServer)
		{
			ShowError(badServer);
			return;
		}

		var code = CodeSection.IsVisible ? Code.Text?.Trim() : null;

		await SignInAsync(() => _api.SignInAsync(_session.ServerUrl, new SignInRequest(email, password, code)));
	}

	private async Task SignInAsync(Func<Task<TokenResponse>> signIn)
	{
		SetBusy(true);

		try
		{
			var tokens = await signIn();
			_waitingForCode = null;

			await _session.StoreAsync(tokens);

			var me = await _api.MeAsync();
			_session.Me = me;

			var app = (App)Application.Current!;
			app.ApplyTheme(me.Theme);

			Password.Text = Code.Text = string.Empty;
			await app.SignedInAsync(me.Id);
		}
		catch (ApiException ex) when (ex.Code == ApiErrorCodes.TwoFactorRequired)
		{
			CodeSection.IsVisible = true;
			ShowError(ex.Message);
			Code.Focus();
		}
		catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound)
		{
			// Nothing answers sign-ins there: the wrong address, or a website without the app's API yet.
			ShowError($"MyFinances wasn't found at {_session.ServerUrl}. The website may be updating; try again in a few minutes.");
		}
		catch (ApiException ex)
		{
			ShowError(ex.Message);
		}
		catch (OfflineException ex)
		{
			ShowError($"{ex.Message} ({_session.ServerUrl})");
		}
		finally
		{
			SetBusy(false);
		}
	}

	private void OnReveal(object? sender, EventArgs e)
	{
		Password.IsPassword = !Password.IsPassword;
		Reveal.Text = Password.IsPassword ? Icons.EyeSlash : Icons.Eye;
		SemanticProperties.SetDescription(Reveal, Password.IsPassword ? "Show password" : "Hide password");
	}

	private async void OnChangeServer(object? sender, EventArgs e)
	{
		var url = await DisplayPromptAsync(
			"Server",
			"The address of your MyFinances website.",
			"Save",
			"Cancel",
			"https://",
			initialValue: _session.ServerUrl,
			keyboard: Keyboard.Url);

		if (url == null)
			return;

		if (Session.CheckServer(url) is { } problem)
		{
			ShowError(problem);
			return;
		}

		_session.ServerUrl = url;
		ErrorBox.IsVisible = false;
		ShowServer();
		await ShowProvidersAsync();
	}

	private async void OnForgotPassword(object? sender, EventArgs e) => await OpenWebsiteAsync("/Identity/Account/ForgotPassword");

	private async void OnRegister(object? sender, TappedEventArgs e) => await OpenWebsiteAsync("/Identity/Account/Register");

	private async Task OpenWebsiteAsync(string path)
	{
		if (Session.CheckServer(_session.ServerUrl) == null)
			await Browser.Default.OpenAsync(new Uri(_session.ServerUrl + path), BrowserLaunchMode.External);
		else
			ShowError("Set the server address first.");
	}

	private void ShowServer() =>
		ServerText.Text = string.IsNullOrEmpty(_session.ServerUrl) ? "No server set" : _session.ServerUrl;

	private void ShowError(string message)
	{
		ErrorText.Text = message;
		ErrorBox.IsVisible = true;
	}

	private void SetBusy(bool busy)
	{
		SignInButton.IsEnabled = !busy;
		SignInButton.Text = busy ? "Signing in…" : "Sign in securely";
		Busy.IsVisible = Busy.IsRunning = busy;

		if (busy)
			ErrorBox.IsVisible = false;
	}
}
