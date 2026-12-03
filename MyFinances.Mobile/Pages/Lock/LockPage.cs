using Microsoft.Maui.Controls.Shapes;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The app lock, over everything: the website's green, the person's
/// first name, the PIN pad and a fingerprint key (which also opens by
/// itself). Shown by <see cref="AppLock.ShowAsync"/>, and to confirm the
/// PIN before the lock is changed in Settings.
/// </summary>
public sealed class LockPage : ContentPage
{
	public enum Purpose
	{
		/// <summary>Opening the app: the way out is signing out.</summary>
		Unlock,

		/// <summary>Before turning the lock off or changing the PIN: the way out is Cancel.</summary>
		Confirm
	}

	private static readonly Color Beige = Color.FromArgb("#C2B480");
	private static readonly Color Soft = Color.FromRgba(255, 255, 255, 0.78);
	private static readonly Color Alert = Color.FromArgb("#FFD7A8");

	private readonly Purpose _purpose;
	private readonly Action<bool> _done;
	private readonly PinPad _pad = new();
	private readonly Label _message = new() { FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, TextColor = Soft };
	private readonly Button _way;

	private int _length = 6;
	private bool _checking;
	private bool _prompting;
	private bool _finished;
	private IDispatcherTimer? _timer;

	/// <param name="done">Called once: true when the PIN or fingerprint was right, false on Cancel or sign-out.</param>
	public LockPage(Purpose purpose, Action<bool> done)
	{
		_purpose = purpose;
		_done = done;

		Shell.SetNavBarIsVisible(this, false);
		NavigationPage.SetHasNavigationBar(this, false);

		Background = new LinearGradientBrush(
			[
				new GradientStop(Color.FromArgb("#0C5047"), 0),
				new GradientStop(Color.FromArgb("#10675D"), 0.45f),
				new GradientStop(Color.FromArgb("#0A443D"), 1)
			],
			new Point(0, 0), new Point(1, 1));

		_pad.Changed += OnDigits;
		_pad.SetLeftKey(Icons.Fingerprint, "Unlock with fingerprint or face", OfferBiometrics);
		_pad.ShowLeftKey(AppLock.UseBiometrics);

		_way = new Button
		{
			Text = purpose == Purpose.Unlock ? "Forgot PIN? Sign out" : "Cancel",
			BackgroundColor = Colors.Transparent,
			TextColor = Beige,
			FontFamily = "MontserratSemiBold",
			FontSize = 14,
			MinimumHeightRequest = 48,
			HorizontalOptions = LayoutOptions.Center
		};
		_way.Clicked += async (_, _) => await LeaveAsync();

		var name = FirstName();

		var greeting = new Label
		{
			Text = purpose == Purpose.Confirm ? "Confirm it's you" : name == null ? "Welcome back" : $"Welcome back, {name}",
			FontFamily = "MontserratBold",
			FontSize = 24,
			TextColor = Colors.White,
			HorizontalTextAlignment = TextAlignment.Center
		};

		var brand = new HorizontalStackLayout
		{
			Spacing = 10,
			HorizontalOptions = LayoutOptions.Center,
			Children =
			{
				new Label { Text = "", FontFamily = "FA", FontSize = 22, TextColor = Beige, VerticalOptions = LayoutOptions.Center },
				new Label { Text = "MyFinances", FontFamily = "MontserratBold", FontSize = 17, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center }
			}
		};

		// The beige thread the website draws across its green panel.
		var thread = new Microsoft.Maui.Controls.Shapes.Path
		{
			Data = (Geometry?)new PathGeometryConverter().ConvertFromInvariantString("M 420 0 C 300 90, 330 190, 210 300"),
			Stroke = new SolidColorBrush(Beige),
			StrokeThickness = 1.5,
			Opacity = 0.45,
			InputTransparent = true
		};

		Content = new Grid
		{
			Children =
			{
				thread,
				new ScrollView
				{
					Content = new VerticalStackLayout
					{
						Padding = new Thickness(24, 48, 24, 24),
						Spacing = 0,
						Children =
						{
							brand,
							new BoxView { HeightRequest = 36, Color = Colors.Transparent },
							greeting,
							new BoxView { HeightRequest = 8, Color = Colors.Transparent },
							_message,
							new BoxView { HeightRequest = 36, Color = Colors.Transparent },
							_pad,
							new BoxView { HeightRequest = 24, Color = Colors.Transparent },
							_way
						}
					}
				}
			}
		};

		ShowMessage(null);
	}

	private static string? FirstName()
	{
		var me = IPlatformApplication.Current?.Services.GetService<Session>()?.Me;
		var first = me?.FullName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
		return string.IsNullOrEmpty(first) ? null : first;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_length = await AppLock.PinLengthAsync();
		_pad.MaxDigits = _length;
		_pad.DotCount = _length;
		_pad.ShowLeftKey(AppLock.UseBiometrics);

		if (AppLock.WaitLeft > TimeSpan.Zero)
			StartWait();

		// The fingerprint opens by itself, once the page is on screen.
		await Task.Delay(350);
		OfferBiometrics();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_timer?.Stop();
	}

	/// <summary>Asks for the fingerprint or face, if the person chose it and it isn't already asking.</summary>
	public async void OfferBiometrics()
	{
		if (_prompting || _finished || !AppLock.UseBiometrics)
			return;

		_prompting = true;

		try
		{
			if (await AppLock.BiometricAsync(_purpose == Purpose.Unlock ? "Unlock MyFinances" : "Confirm it's you"))
				Finish(true);
		}
		finally
		{
			_prompting = false;
		}
	}

	private async void OnDigits(string digits)
	{
		if (_checking || digits.Length < _length)
			return;

		_checking = true;
		_pad.KeysEnabled = false;

		try
		{
			switch (await AppLock.CheckPinAsync(digits))
			{
				case AppLock.PinCheck.Right:
					Finish(true);
					return;

				case AppLock.PinCheck.Wrong:
					var left = AppLock.TriesLeft;
					ShowMessage(left == 1 ? "Wrong PIN. One more try before a short wait." : $"Wrong PIN. {left} tries left.", alert: true);
					await _pad.ShakeAsync();
					break;

				default:
					await _pad.ShakeAsync();
					StartWait();
					break;
			}
		}
		finally
		{
			_checking = false;

			if (!_finished && AppLock.WaitLeft <= TimeSpan.Zero)
				_pad.KeysEnabled = true;
		}
	}

	/// <summary>Too many wrong PINs: the keys rest, with a countdown.</summary>
	private void StartWait()
	{
		_pad.KeysEnabled = false;
		_pad.ClearDigits();
		_timer?.Stop();

		void Tick()
		{
			var left = AppLock.WaitLeft;

			if (left <= TimeSpan.Zero)
			{
				_timer?.Stop();
				_pad.KeysEnabled = true;
				ShowMessage(null);
				return;
			}

			var words = left.TotalSeconds < 60 ? $"{Math.Ceiling(left.TotalSeconds)} s" : $"{(int)left.TotalMinutes}:{left.Seconds:00}";
			ShowMessage($"Too many wrong PINs. Try again in {words}.", alert: true);
		}

		Tick();

		_timer = Dispatcher.CreateTimer();
		_timer.Interval = TimeSpan.FromSeconds(1);
		_timer.Tick += (_, _) => Tick();
		_timer.Start();
	}

	private void ShowMessage(string? text, bool alert = false)
	{
		_message.Text = text ?? (AppLock.UseBiometrics ? "Enter your PIN, or use your fingerprint or face" : "Enter your PIN");
		_message.TextColor = alert ? Alert : Soft;
	}

	private async Task LeaveAsync()
	{
		if (_purpose == Purpose.Confirm)
		{
			Finish(false);
			return;
		}

		var sync = IPlatformApplication.Current?.Services.GetService<SyncService>();
		var waiting = sync == null ? 0 : await sync.Outbox.CountAsync();

		var message = "To get back in without the PIN, sign in again with your password. The app lock is turned off. " + (waiting switch
		{
			0 => "Everything you recorded is already on the website.",
			1 => "One change hasn't reached the website yet and will be lost.",
			_ => $"{waiting} changes haven't reached the website yet and will be lost."
		});

		if (!await DisplayAlertAsync("Sign out?", message, "Sign out", "Cancel"))
			return;

		AppLock.Reset();
		Finish(false);
		await ((App)Application.Current!).SignOutAsync();
	}

	private void Finish(bool ok)
	{
		if (_finished)
			return;

		_finished = true;
		_timer?.Stop();

		if (ok)
			AppLock.Unlocked();

		_done(ok);
	}

	/// <summary>Back leaves the app (the lock stays); while confirming, it cancels.</summary>
	protected override bool OnBackButtonPressed()
	{
		if (_purpose == Purpose.Confirm)
		{
			Finish(false);
			return true;
		}

#if ANDROID
		Platform.CurrentActivity?.MoveTaskToBack(true);
#endif
		return true;
	}
}
