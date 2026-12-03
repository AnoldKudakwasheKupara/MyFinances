using System.Globalization;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// An amount as it is typed on the number pad: digits, one decimal
/// point, at most two decimals and thirteen whole digits (the website's
/// largest amount is 9,999,999,999,999).
/// </summary>
public sealed class TypedAmount
{
	public const int MaxWholeDigits = 13;

	private string _text = string.Empty;

	public bool IsEmpty => _text.Length == 0;

	public decimal Value =>
		decimal.TryParse(_text.TrimEnd('.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : 0;

	/// <summary>A digit, "." or backspace ('\b').</summary>
	public void Press(char key)
	{
		if (key == '\b')
		{
			if (_text.Length > 0)
				_text = _text[..^1];

			if (_text == "0")
				_text = string.Empty;

			return;
		}

		if (key == '.')
		{
			if (!_text.Contains('.'))
				_text = _text.Length == 0 ? "0." : _text + ".";

			return;
		}

		if (!char.IsAsciiDigit(key))
			return;

		var dot = _text.IndexOf('.');

		if (dot >= 0)
		{
			if (_text.Length - dot - 1 < 2)
				_text += key;

			return;
		}

		if (_text == "0")
			_text = key.ToString();
		else if (_text.Length < MaxWholeDigits)
			_text += key;
	}

	public void Set(decimal amount) =>
		_text = amount <= 0 ? string.Empty : amount.ToString("0.##", CultureInfo.InvariantCulture);

	public void Clear() => _text = string.Empty;

	/// <summary>"1,250.5" while typing: thousands grouped, the decimals as typed.</summary>
	public string Display
	{
		get
		{
			if (_text.Length == 0)
				return "0";

			var dot = _text.IndexOf('.');
			var whole = dot < 0 ? _text : _text[..dot];
			var grouped = long.TryParse(whole.Length == 0 ? "0" : whole, out var number)
				? number.ToString("#,##0", CultureInfo.InvariantCulture)
				: whole;

			return dot < 0 ? grouped : grouped + _text[dot..];
		}
	}
}

/// <summary>
/// The app's own big number pad: 1–9, ".", 0 and backspace, so an
/// amount is typed without the phone's keyboard covering the screen.
/// </summary>
public sealed class NumberPad : Grid
{
	/// <summary>Font Awesome's "delete-left".</summary>
	private const string Backspace = "";

	/// <summary>A digit, '.' or '\b' for backspace.</summary>
	public event Action<char>? Pressed;

	public NumberPad()
	{
		RowSpacing = 8;
		ColumnSpacing = 8;

		for (var c = 0; c < 3; c++)
			ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

		for (var r = 0; r < 4; r++)
			RowDefinitions.Add(new RowDefinition(GridLength.Auto));

		const string keys = "123456789.0\b";

		for (var i = 0; i < keys.Length; i++)
		{
			var key = keys[i];
			var button = Key(key);
			Grid.SetRow(button, i / 3);
			Grid.SetColumn(button, i % 3);
			Children.Add(button);
		}
	}

	private Button Key(char key)
	{
		var button = new Button
		{
			Style = Parts.Style("LightButton"),
			Text = key switch { '\b' => Backspace, _ => key.ToString() },
			FontFamily = key == '\b' ? "FA" : "MontserratSemiBold",
			FontSize = key == '\b' ? 20 : 24,
			HeightRequest = 54,
			MinimumHeightRequest = 54,
			Padding = 0,
			CornerRadius = 12
		};

		button.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#1E293B"), Color.FromArgb("#E4E7E9"));

		SemanticProperties.SetDescription(button, key switch
		{
			'\b' => "Delete the last digit",
			'.' => "Decimal point",
			_ => key.ToString()
		});

		button.Clicked += (_, _) => Pressed?.Invoke(key);
		return button;
	}
}
