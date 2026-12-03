using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>Where the budget and savings-goal screens live.</summary>
public static class PlanRoutes
{
	public const string Budget = "budget";
	public const string BudgetForm = "budget-form";
	public const string Goal = "goal";
	public const string GoalForm = "goal-form";
	public const string GoalContribution = "goal-contribution";
}

/// <summary>Pieces the budget and savings-goal screens draw the same way.</summary>
public static class PlanParts
{
	public const string Minus = "";
	public const string PlusGlyph = "";

	public static readonly Currency[] Currencies = Enum.GetValues<Currency>();

	/// <summary>The website's meter: a filled bar up to 100%.</summary>
	public static Grid Meter(decimal percent, Color fill, double height = 8)
	{
		var filled = (double)Math.Clamp(percent, 0, 100);

		var grid = new Grid
		{
			HeightRequest = height,
			VerticalOptions = LayoutOptions.Center,
			ColumnDefinitions =
			{
				new ColumnDefinition(new GridLength(Math.Max(filled, 0.001), GridUnitType.Star)),
				new ColumnDefinition(new GridLength(Math.Max(100 - filled, 0.001), GridUnitType.Star))
			}
		};

		var track = new Border
		{
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = height / 2 }
		};
		track.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#EEEAE0"), Color.FromArgb("#2C3337"));
		Grid.SetColumnSpan(track, 2);

		grid.Children.Add(track);

		if (filled > 0)
		{
			grid.Children.Add(new Border
			{
				StrokeThickness = 0,
				BackgroundColor = fill,
				StrokeShape = new RoundRectangle { CornerRadius = height / 2 }
			});
		}

		return grid;
	}

	public static Color Tone(BudgetState state) => state switch
	{
		BudgetState.Over => Palette.Expense,
		BudgetState.Warning => Palette.Warning,
		_ => Palette.Bright
	};

	public static string Text(this BudgetPeriod period) => period.ToString();

	public static string Text(this GoalStatus status) => status.ToString();

	/// <summary>A small figure card: label, value and a note under it.</summary>
	public static Border Stat(string label, string value, string? note, Color? valueColor = null)
	{
		var valueLabel = new Label { Text = value, FontFamily = "MontserratBold", FontSize = 18 };

		if (valueColor != null)
			valueLabel.TextColor = valueColor;

		var stack = new VerticalStackLayout
		{
			Spacing = 2,
			Children =
			{
				new Label { Text = label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10 },
				valueLabel
			}
		};

		if (note != null)
			stack.Children.Add(new Label { Text = note, Style = Parts.Style("Muted") });

		return new Border { Style = Parts.Style("Card"), Padding = new Thickness(14, 12), Content = stack };
	}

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

	/// <summary>Two cards side by side.</summary>
	public static Grid Pair(View left, View right) => new()
	{
		ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
		ColumnSpacing = 10,
		Children = { left, right.Column(1) }
	};

	/// <summary>The "+" in the title bar, as on the accounts list.</summary>
	public static ToolbarItem AddItem(string text, Func<Task> add)
	{
		var item = new ToolbarItem { Text = text };
		var glyph = new FontImageSource { FontFamily = "FA", Glyph = Icons.Plus, Size = 18 };
		glyph.SetAppThemeColor(FontImageSource.ColorProperty, Color.FromArgb("#3F4245"), Color.FromArgb("#E4E7E9"));
		item.IconImageSource = glyph;
		item.Clicked += async (_, _) => await add();
		return item;
	}

	/// <summary>A scrolling page with pull-to-refresh on the page's own background.</summary>
	public static RefreshView Refresher(View content, Func<Task> reload)
	{
		var refresher = new RefreshView { Content = new ScrollView { Content = content } };
		refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		refresher.Refreshing += async (_, _) =>
		{
			await reload();
			refresher.IsRefreshing = false;
		};
		return refresher;
	}

	/// <summary>An empty list's welcome, as the website's empty state.</summary>
	public static Border Empty(string icon, string title, string text, View? action = null)
	{
		var tile = Parts.IconTile(icon, size: 52, radius: 26);
		tile.HorizontalOptions = LayoutOptions.Center;

		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Padding = new Thickness(8, 16),
			Children =
			{
				tile,
				new Label { Text = title, Style = Parts.Style("PanelTitle"), HorizontalTextAlignment = TextAlignment.Center },
				new Label { Text = text, Style = Parts.Style("Secondary"), HorizontalTextAlignment = TextAlignment.Center }
			}
		};

		if (action != null)
			stack.Children.Add(action);

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	/// <summary>A picker filled with the currencies, one picked.</summary>
	public static Picker CurrencyPicker()
	{
		var picker = new Picker { Title = "Currency" };

		foreach (var c in Currencies)
			picker.Items.Add(c.ToString());

		picker.SelectedIndex = 0;
		return picker;
	}

	public static Currency PickedCurrency(Picker picker) => Currencies[Math.Max(0, picker.SelectedIndex)];

	/// <summary>"1 Dec – 31 Dec" or across years "1 Dec 2026 – 28 Feb 2027".</summary>
	public static string Window(DateOnly from, DateOnly to) =>
		from.Year == to.Year
			? $"{from:d MMM} – {to:d MMM}"
			: $"{from:d MMM yyyy} – {to:d MMM yyyy}";

	/// <summary>A queued or refused change: says so in the form, kindly.</summary>
	public static string Problem(Exception ex) =>
		ex is OfflineException ? "This needs a connection. Try again when you're back online." : ex.Message;

	/// <summary>Runs a reaction to a sync event on the main thread.</summary>
	public static Action OnMain(Func<Task> action) =>
		() => MainThread.BeginInvokeOnMainThread(async () => await action());

	/// <summary>Today's date on the phone.</summary>
	public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

	public static T SpanColumns<T>(this T view, int span) where T : BindableObject
	{
		Grid.SetColumnSpan(view, span);
		return view;
	}

	/// <summary>A small grey line, in another colour when one is given.</summary>
	public static Label Muted(string text, Color? color = null)
	{
		var label = new Label { Text = text, Style = Parts.Style("Muted") };

		if (color != null)
			label.TextColor = color;

		return label;
	}

	/// <summary>
	/// A line worth reading (amounts, what is left): the darker 13 px
	/// secondary text rather than the small grey, in another colour when
	/// one is given.
	/// </summary>
	public static Label Detail(string text, Color? color = null)
	{
		var label = new Label { Text = text, Style = Parts.Style("Secondary") };

		if (color != null)
			label.TextColor = color;

		return label;
	}

	/// <summary>What the phone says after a save: done, or kept on the phone until there's a connection.</summary>
	public const string SavedOffline = "Saved on your phone — it goes when you're back online";

	/// <summary>The snackbar after a save: <paramref name="online"/>, or that it waits on the phone.</summary>
	public static void Saved(bool queued, string online) => Feedback.Done(queued ? SavedOffline : online);

	/// <summary>
	/// The grey rows a list shows until its first load, and shows only
	/// then: hidden for good once anything (a copy or the server's
	/// answer) has been drawn.
	/// </summary>
	public static VerticalStackLayout Placeholder() => Kit.Skeleton(4, 72);

	/// <summary>Room under a list so the round "+" never covers its last row.</summary>
	public static readonly Thickness FabPadding = new(16, 16, 16, 96);

	/// <summary>Money as the website writes it.</summary>
	public static string Format(decimal amount, Currency currency) => Amounts.Format(amount, currency);
}
