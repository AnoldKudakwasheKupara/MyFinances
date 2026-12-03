using Microsoft.Maui.Controls.Shapes;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Dots for the digits typed so far and a phone-style number pad, white
/// on the app's green. The key at the bottom left is the page's own
/// (a fingerprint, or "done"); the one at the bottom right takes the
/// last digit back. Nothing typed is ever shown, only dots.
/// </summary>
public sealed class PinPad : VerticalStackLayout
{
	private static readonly Color Ink = Colors.White;
	private static readonly Color KeyBack = Color.FromRgba(255, 255, 255, 0.10);
	private static readonly Color Beige = Color.FromArgb("#C2B480");

	private readonly HorizontalStackLayout _dots = new() { Spacing = 16, HorizontalOptions = LayoutOptions.Center, HeightRequest = 18 };
	private readonly Grid _keys = new()
	{
		HorizontalOptions = LayoutOptions.Center,
		ColumnSpacing = 22,
		RowSpacing = 14,
		ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) },
		RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) }
	};
	private readonly Button _left;
	private readonly List<Button> _all = [];
	private string _digits = string.Empty;
	private int _dotCount = 4;

	/// <summary>Raised with what is typed so far after every key.</summary>
	public event Action<string>? Changed;

	public PinPad()
	{
		Spacing = 36;
		HorizontalOptions = LayoutOptions.Center;

		for (var n = 1; n <= 9; n++)
			_keys.Add(Digit(n.ToString()), (n - 1) % 3, (n - 1) / 3);

		_left = Key(string.Empty, "FA", 22, () => { });
		_left.IsVisible = false;
		_keys.Add(_left, 0, 3);
		_keys.Add(Digit("0"), 1, 3);

		var back = Key("", "FA", 22, Backspace);
		back.BackgroundColor = Colors.Transparent;
		SemanticProperties.SetDescription(back, "Delete the last digit");
		_keys.Add(back, 2, 3);

		Children.Add(_dots);
		Children.Add(_keys);
		DrawDots();
	}

	/// <summary>The most digits that can be typed.</summary>
	public int MaxDigits { get; set; } = 6;

	/// <summary>Dots shown even before anything is typed: the PIN's length when it is known.</summary>
	public int DotCount
	{
		get => _dotCount;
		set
		{
			_dotCount = value;
			DrawDots();
		}
	}

	public string Digits => _digits;

	/// <summary>Sets the bottom-left key: an icon, what it says to a screen reader, and what it does.</summary>
	public void SetLeftKey(string glyph, string description, Action tap)
	{
		_left.Text = glyph;
		_left.IsVisible = true;
		_left.BackgroundColor = Colors.Transparent;
		_left.TextColor = Beige;
		SemanticProperties.SetDescription(_left, description);
		_leftTap = tap;
	}

	public void ShowLeftKey(bool show) => _left.IsVisible = show && _leftTap != null;

	public bool LeftKeyEnabled
	{
		set => _left.Opacity = value ? 1 : 0.35;
	}

	private Action? _leftTap;

	/// <summary>Takes the keys away while a wait runs, or gives them back.</summary>
	public bool KeysEnabled
	{
		set
		{
			foreach (var key in _all)
				key.IsEnabled = value;

			_keys.Opacity = value ? 1 : 0.4;
		}
	}

	public void ClearDigits()
	{
		_digits = string.Empty;
		DrawDots();
	}

	/// <summary>A short shake of the dots, for a wrong PIN, then they empty.</summary>
	public async Task ShakeAsync()
	{
		try
		{
			HapticFeedback.Default.Perform(HapticFeedbackType.LongPress);
		}
		catch (Exception)
		{
			// Not every phone can.
		}

		foreach (var x in new[] { -14, 12, -9, 6, -3, 0 })
			await _dots.TranslateToAsync(x, 0, 45);

		ClearDigits();
	}

	private Button Digit(string digit)
	{
		var key = Key(digit, "MontserratSemiBold", 26, () => Type(digit));
		SemanticProperties.SetDescription(key, digit);
		return key;
	}

	private Button Key(string text, string font, double size, Action tap)
	{
		var key = new Button
		{
			Text = text,
			FontFamily = font,
			FontSize = size,
			TextColor = Ink,
			BackgroundColor = KeyBack,
			WidthRequest = 74,
			HeightRequest = 74,
			CornerRadius = 37,
			Padding = 0,
			BorderWidth = 0
		};

		key.Clicked += (_, _) =>
		{
			if (ReferenceEquals(key, _left))
				_leftTap?.Invoke();
			else
				tap();
		};

		_all.Add(key);
		return key;
	}

	private void Type(string digit)
	{
		if (_digits.Length >= MaxDigits)
			return;

		_digits += digit;
		DrawDots();
		Changed?.Invoke(_digits);
	}

	private void Backspace()
	{
		if (_digits.Length == 0)
			return;

		_digits = _digits[..^1];
		DrawDots();
		Changed?.Invoke(_digits);
	}

	private void DrawDots()
	{
		_dots.Children.Clear();

		var count = Math.Max(_dotCount, _digits.Length);

		for (var i = 0; i < count; i++)
		{
			_dots.Children.Add(new Ellipse
			{
				WidthRequest = 14,
				HeightRequest = 14,
				Stroke = new SolidColorBrush(Ink),
				StrokeThickness = 1.5,
				Fill = i < _digits.Length ? new SolidColorBrush(Ink) : null
			});
		}

		SemanticProperties.SetDescription(_dots, _digits.Length == 1 ? "1 digit typed" : $"{_digits.Length} digits typed");
	}
}
