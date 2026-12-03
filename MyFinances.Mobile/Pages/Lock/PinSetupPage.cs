namespace MyFinances.Mobile.Pages;

/// <summary>
/// Choosing the app lock's PIN: 4 to 6 digits, then the same again.
/// Opened over Settings by <see cref="Services.AppLock"/>; gives back the
/// PIN, or null when the person cancels.
/// </summary>
public sealed class PinSetupPage : ContentPage
{
	private const int Shortest = 4;
	private const int Longest = 6;

	private static readonly Color Beige = Color.FromArgb("#C2B480");
	private static readonly Color Soft = Color.FromRgba(255, 255, 255, 0.78);
	private static readonly Color Alert = Color.FromArgb("#FFD7A8");

	private readonly TaskCompletionSource<string?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly PinPad _pad = new() { MaxDigits = Longest, DotCount = Shortest };
	private readonly Label _heading = new() { FontFamily = "MontserratBold", FontSize = 24, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center };
	private readonly Label _message = new() { FontSize = 14, HorizontalTextAlignment = TextAlignment.Center };

	private string? _first;
	private bool _finished;

	private PinSetupPage()
	{
		Shell.SetNavBarIsVisible(this, false);
		NavigationPage.SetHasNavigationBar(this, false);

		Background = new LinearGradientBrush(
			[
				new GradientStop(Color.FromArgb("#0C5047"), 0),
				new GradientStop(Color.FromArgb("#10675D"), 0.45f),
				new GradientStop(Color.FromArgb("#0A443D"), 1)
			],
			new Point(0, 0), new Point(1, 1));

		_pad.SetLeftKey("", "Done", Next);
		_pad.LeftKeyEnabled = false;
		_pad.Changed += digits =>
		{
			_pad.LeftKeyEnabled = digits.Length >= Shortest;

			// The second time, the PIN's length is known: check as soon as it is in.
			if (_first != null && digits.Length == _first.Length)
				Next();
		};

		var cancel = new Button
		{
			Text = "Cancel",
			BackgroundColor = Colors.Transparent,
			TextColor = Beige,
			FontFamily = "MontserratSemiBold",
			FontSize = 14,
			MinimumHeightRequest = 48,
			HorizontalOptions = LayoutOptions.Center
		};
		cancel.Clicked += (_, _) => Finish(null);

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(24, 64, 24, 24),
				Children =
				{
					new Label { Text = Services.Icons.Lock, FontFamily = "FA", FontSize = 30, TextColor = Beige, HorizontalOptions = LayoutOptions.Center },
					new BoxView { HeightRequest = 20, Color = Colors.Transparent },
					_heading,
					new BoxView { HeightRequest = 8, Color = Colors.Transparent },
					_message,
					new BoxView { HeightRequest = 36, Color = Colors.Transparent },
					_pad,
					new BoxView { HeightRequest = 24, Color = Colors.Transparent },
					cancel
				}
			}
		};

		FirstStep(null);
	}

	/// <summary>Opens the page over whatever is open and waits for the new PIN.</summary>
	public static async Task<string?> ChooseAsync(INavigation navigation)
	{
		var page = new PinSetupPage();
		await navigation.PushModalAsync(page, false);

		var pin = await page._answer.Task;

		if (navigation.ModalStack.Contains(page))
			await navigation.PopModalAsync(false);

		return pin;
	}

	private void FirstStep(string? problem)
	{
		_first = null;
		_heading.Text = "Choose a PIN";
		Say(problem ?? "4 to 6 digits. You'll enter it to open MyFinances.", problem != null);
		_pad.DotCount = Shortest;
		_pad.MaxDigits = Longest;
		_pad.ClearDigits();
		_pad.ShowLeftKey(true);
		_pad.LeftKeyEnabled = false;
	}

	private async void Next()
	{
		var digits = _pad.Digits;

		if (_first == null)
		{
			if (digits.Length < Shortest)
			{
				Say("Use at least 4 digits.", alert: true);
				return;
			}

			if (digits.Distinct().Count() == 1 || "0123456789".Contains(digits) || "9876543210".Contains(digits))
			{
				await _pad.ShakeAsync();
				Say("That one is easy to guess. Try another.", alert: true);
				return;
			}

			_first = digits;
			_heading.Text = "Enter it again";
			Say("The same PIN, to be sure.");
			_pad.DotCount = digits.Length;
			_pad.MaxDigits = digits.Length;
			_pad.ShowLeftKey(false);
			_pad.ClearDigits();
			return;
		}

		if (digits == _first)
		{
			Finish(digits);
			return;
		}

		await _pad.ShakeAsync();
		FirstStep("Those didn't match. Choose a PIN again.");
	}

	private void Say(string text, bool alert = false)
	{
		_message.Text = text;
		_message.TextColor = alert ? Alert : Soft;
	}

	private void Finish(string? pin)
	{
		if (_finished)
			return;

		_finished = true;
		_answer.TrySetResult(pin);
	}

	protected override bool OnBackButtonPressed()
	{
		Finish(null);
		return true;
	}
}
