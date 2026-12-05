using Microsoft.Maui.Controls.Shapes;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Pieces the Assets &amp; liabilities, Categories and Exchange rates
/// screens share: the page frame, cards, stats and the icons they use
/// that the shared <see cref="Icons"/> set does not have.
/// </summary>
public static class HoldingsParts
{
	// Font Awesome Free solid.
	public const string Box = "";
	public const string CreditCard = "";
	public const string House = "";
	public const string HandHoldingDollar = "";
	public const string MoneyBillWave = "";
	public const string ChartLine = "";
	public const string Exchange = "";
	public const string Tags = "";
	public const string Ban = "";
	public const string Undo = "";
	public const string Info = "";

	public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

	/// <summary>A screen's content in a pull-to-refresh that never starts a load from code.</summary>
	public static RefreshView Refresher(View content, Func<Task> load)
	{
		var refresher = new RefreshView { Content = new ScrollView { Content = content } };
		refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		refresher.Refreshing += async (_, _) =>
		{
			try
			{
				await load();
			}
			finally
			{
				refresher.IsRefreshing = false;
			}
		};

		return refresher;
	}

	/// <summary>A handler for SyncService events, run on the main thread.</summary>
	public static Action OnMain(Func<Task> work) =>
		() => MainThread.BeginInvokeOnMainThread(async () => await work());

	/// <summary>The "+" in the title bar.</summary>
	public static ToolbarItem AddButton(string text, Func<Task> action)
	{
		var glyph = new FontImageSource { FontFamily = "FA", Glyph = Icons.Plus, Size = 18 };
		glyph.SetAppThemeColor(FontImageSource.ColorProperty, Color.FromArgb("#3F4245"), Color.FromArgb("#E4E7E9"));

		var item = new ToolbarItem { Text = text, IconImageSource = glyph };
		item.Clicked += async (_, _) => await action();
		return item;
	}

	public static VerticalStackLayout Head(string title, string lede) => new()
	{
		Spacing = 4,
		Children =
		{
			new Label { Text = title, Style = Parts.Style("Heading") },
			new Label { Text = lede, Style = Parts.Style("Secondary") }
		}
	};

	/// <summary>The website's green hero card.</summary>
	public static Border Hero(string label, string value, string? note)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 2,
			Children =
			{
				new Label { Text = label, FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = Color.FromArgb("#D9FFFFFF") },
				new Label { Text = value, FontFamily = "MontserratBold", FontSize = 26, TextColor = Colors.White }
			}
		};

		if (note != null)
			stack.Children.Add(new Label { Text = note, FontSize = 12, TextColor = Color.FromArgb("#D9FFFFFF") });

		return new Border
		{
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 10 },
			Padding = new Thickness(18),
			Background = new LinearGradientBrush(new GradientStopCollection
			{
				new GradientStop(Color.FromArgb("#0C5047"), 0),
				new GradientStop(Color.FromArgb("#10675D"), 0.55f),
				new GradientStop(Color.FromArgb("#0A443D"), 1)
			}, new Point(0, 0), new Point(1, 1)),
			Content = stack
		};
	}

	/// <summary>A white stat card: label, figure, note.</summary>
	public static Border Stat(string label, string value, string? note, Color? ink = null)
	{
		var figure = new Label { Text = value, FontFamily = "MontserratBold", FontSize = 17 };

		if (ink != null)
			figure.TextColor = ink;

		var stack = new VerticalStackLayout
		{
			Spacing = 2,
			Children = { new Label { Text = label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10 }, figure }
		};

		if (note != null)
			stack.Children.Add(new Label { Text = note, Style = Parts.Style("Muted") });

		return new Border { Style = Parts.Style("Card"), Padding = new Thickness(14, 12), Content = stack };
	}

	public static Grid Pair(View left, View right) => new()
	{
		ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
		ColumnSpacing = 10,
		Children = { left, right.Column(1) }
	};

	/// <summary>A card with a title row (icon, title, note) over its rows.</summary>
	public static Border Panel(string icon, string title, string? note, View body)
	{
		var head = new Grid
		{
			Padding = new Thickness(16, 14, 16, 6),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 10,
			Children =
			{
				new Label { Text = icon, Style = Parts.Style("Icon"), VerticalOptions = LayoutOptions.Center },
				new Label { Text = title, Style = Parts.Style("PanelTitle"), VerticalOptions = LayoutOptions.Center }.Column(1)
			}
		};

		if (note != null)
			head.Children.Add(new Label { Text = note, Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center }.Column(2));

		return new Border
		{
			Style = Parts.Style("Card"),
			Padding = 0,
			Content = new VerticalStackLayout { Children = { head, body } }
		};
	}

	/// <summary>A list row: tile, title and line under it, and something at the end.</summary>
	public static Grid Row(View tile, string title, string? sub, View? end, Func<Task>? open = null, double opacity = 1)
	{
		var main = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		main.Children.Add(new Label { Text = title, Style = Parts.Style("RowTitle"), LineBreakMode = LineBreakMode.TailTruncation });

		if (!string.IsNullOrEmpty(sub))
			main.Children.Add(new Label { Text = sub, Style = Parts.Style("Muted") });

		var row = new Grid
		{
			Padding = new Thickness(16, 12),
			Opacity = opacity,
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children = { tile, main.Column(1) }
		};

		if (end != null)
			row.Children.Add(end.Column(2));

		if (open != null)
			row.OnTap(open);

		return row;
	}

	/// <summary>The website's empty state: icon, title, a line of help.</summary>
	public static VerticalStackLayout Empty(string icon, string title, string text) => new()
	{
		Padding = new Thickness(16, 18, 16, 22),
		Spacing = 6,
		Children =
		{
			Centered(Parts.IconTile(icon, size: 46, radius: 23)),
			new Label { Text = title, Style = Parts.Style("RowTitle"), HorizontalTextAlignment = TextAlignment.Center },
			new Label { Text = text, Style = Parts.Style("Secondary"), HorizontalTextAlignment = TextAlignment.Center }
		}
	};

	/// <summary>An amber or blue line of warning inside the page, as the website's alerts.</summary>
	public static Border Alert(string text, bool warning = true, Func<Task>? action = null, string? actionText = null)
	{
		var body = new VerticalStackLayout { Spacing = 4 };

		body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 10,
			Children =
			{
				new Label
				{
					Text = warning ? Icons.Warning : Info,
					FontFamily = "FA",
					FontSize = 14,
					TextColor = warning ? Palette.Warning : Palette.Transfer
				},
				new Label { Text = text, FontSize = 13, TextColor = warning ? Palette.Warning : Palette.Transfer }.Column(1)
			}
		});

		if (action != null)
		{
			var button = Parts.SmallButton(actionText ?? "Open", action);
			button.HorizontalOptions = LayoutOptions.Start;
			button.MinimumHeightRequest = 48;
			body.Children.Add(button);
		}

		return new Border
		{
			Padding = new Thickness(14, 12),
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			StrokeThickness = 1,
			Content = body
		}.Themed(
			warning ? ("#FFE0B3", "#5A4320") : ("#C9DCF5", "#24364F"),
			warning ? ("#FFF5E6", "#2E2414") : ("#EEF4FC", "#18222F"));
	}

	private static Border Centered(Border tile)
	{
		tile.HorizontalOptions = LayoutOptions.Center;
		return tile;
	}

	public static void AddRows(Layout into, IEnumerable<View> rows)
	{
		into.Children.Clear();

		foreach (var row in rows)
		{
			if (into.Children.Count > 0)
				into.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			into.Children.Add(row);
		}
	}

	/// <summary>A refusal from the server, or the line for a change that needs a connection.</summary>
	public static string Reason(Exception ex) =>
		ex is OfflineException ? "This needs a connection. Try again when you're back online." : ex.Message;

	// ---------- Words ----------

	public static string Text(this HoldingCategory category) => category switch
	{
		HoldingCategory.BusinessInterest => "Business interest",
		HoldingCategory.OtherPossession => "Other possession",
		HoldingCategory.OutstandingDebt => "Outstanding debt",
		HoldingCategory.OtherObligation => "Other obligation",
		_ => category.ToString()
	};

	/// <summary>"+1,950.00 (+63.9%)", or the loss with a minus.</summary>
	public static string Gain(decimal gain, decimal? percent, Currency currency) =>
		(gain < 0 ? "−" : "+") + Amounts.Format(Math.Abs(gain), currency) +
		(percent is { } p ? " (" + p.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture) + "%)" : "");

	public static string Icon(this HoldingKind kind) => kind == HoldingKind.Asset ? Box : CreditCard;

	public static Color Ink(this HoldingKind kind) => kind == HoldingKind.Asset ? Palette.Income : Palette.Expense;

	/// <summary>
	/// A rate as typed. Unlike an amount, a lone comma is always the
	/// decimal mark, so "0,0556" reads as 0.0556.
	/// </summary>
	public static bool TryRate(string? text, out decimal rate)
	{
		rate = 0;

		if (string.IsNullOrWhiteSpace(text))
			return false;

		var clean = text.Replace(" ", string.Empty).Replace(" ", string.Empty);
		clean = clean.Contains('.') ? clean.Replace(",", string.Empty) : clean.Replace(',', '.');

		return decimal.TryParse(clean, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out rate);
	}

	public static string RateText(decimal rate) =>
		rate.ToString("#,##0.########", System.Globalization.CultureInfo.InvariantCulture);
}
