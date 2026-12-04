using Microsoft.Maui.Controls.Shapes;
using MyFinances.Entities;

namespace MyFinances.Mobile.Pages;

/// <summary>Chips and tiles quick add is made of, in light and dark.</summary>
internal static class QuickAddParts
{
	// The website's colours, light and dark.
	public static readonly (string Light, string Dark) Edge = ("#E7E3DB", "#2C3337");
	public static readonly (string Light, string Dark) Card = ("#FFFFFF", "#1A1F22");
	public static readonly (string Light, string Dark) Soft = ("#F8FAFC", "#161A1D");
	public static readonly (string Light, string Dark) Ink = ("#3F4245", "#E4E7E9");
	public static readonly (string Light, string Dark) Muted = ("#6B6F74", "#9CA5AB");
	public static readonly (string Light, string Dark) OnEdge = ("#10675D", "#5FA79D");
	public static readonly (string Light, string Dark) OnSoft = ("#E8F3F1", "#1F3A36");
	public static readonly (string Light, string Dark) OnInk = ("#10675D", "#9FCDC7");

	public static (string Light, string Dark) KindInk(TransactionType kind) => kind switch
	{
		TransactionType.Income => ("#1F7A55", "#5FD1A0"),
		TransactionType.Transfer => ("#2B62B8", "#8FB4EC"),
		// Lend and Borrow: a debt, neither spending nor income, in the brand's ink.
		TransactionType.DebtOut or TransactionType.DebtIn => ("#2F3B8F", "#B4BFFF"),
		_ => ("#C02B2B", "#F39191")
	};

	public static T Tinted<T>(this T view, BindableProperty property, (string Light, string Dark) color) where T : BindableObject
	{
		view.SetAppThemeColor(property, Color.FromArgb(color.Light), Color.FromArgb(color.Dark));
		return view;
	}

	/// <summary>Makes a tappable border something a screen reader can find and name.</summary>
	public static T Described<T>(this T view, string description) where T : View
	{
		SemanticProperties.SetDescription(view, description);
		AutomationProperties.SetIsInAccessibleTree(view, true);
		return view;
	}

	public static T WhenTapped<T>(this T view, Action action) where T : View =>
		view.OnTap(() =>
		{
			action();
			return Task.CompletedTask;
		});

	/// <summary>A rounded choice, 48 high: an account, a day, "Repeat last".</summary>
	public static Border Chip(string text, bool on, Action tap, string? icon = null, string? sub = null, string? description = null)
	{
		var row = new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };

		if (icon != null)
		{
			row.Children.Add(new Label
			{
				Text = icon,
				FontFamily = "FA",
				FontSize = 13,
				VerticalOptions = LayoutOptions.Center
			}.Tinted(Label.TextColorProperty, on ? OnInk : Muted));
		}

		row.Children.Add(new Label
		{
			Text = text,
			FontFamily = on ? "MontserratBold" : "MontserratSemiBold",
			FontSize = 14,
			VerticalOptions = LayoutOptions.Center,
			LineBreakMode = LineBreakMode.TailTruncation,
			MaximumWidthRequest = 220
		}.Tinted(Label.TextColorProperty, on ? OnInk : Ink));

		if (sub != null)
		{
			row.Children.Add(new Label
			{
				Text = sub,
				FontFamily = "MontserratSemiBold",
				FontSize = 11,
				VerticalOptions = LayoutOptions.Center
			}.Tinted(Label.TextColorProperty, on ? OnInk : Muted));
		}

		var chip = new Border
		{
			Padding = new Thickness(16, 0),
			HeightRequest = 48,
			StrokeThickness = on ? 2 : 1,
			StrokeShape = new RoundRectangle { CornerRadius = 24 },
			Content = row
		}.Themed(on ? OnEdge : Edge, on ? OnSoft : Card);

		var words = description ?? (sub == null ? text : $"{text}, {sub}");
		return chip.Described(on ? $"{words}, selected" : words).WhenTapped(tap);
	}

	/// <summary>A category as an icon tile with its name under it.</summary>
	public static Border Tile(string glyph, string name, (string Light, string Dark) ink, bool on, Action tap, string? description = null)
	{
		var icon = new Border
		{
			WidthRequest = 44,
			HeightRequest = 44,
			HorizontalOptions = LayoutOptions.Center,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 12 },
			Content = new Label
			{
				Text = glyph,
				FontFamily = "FA",
				FontSize = 18,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center
			}.Tinted(Label.TextColorProperty, ink)
		}.Tinted(VisualElement.BackgroundColorProperty, on ? Card : OnSoft);

		var label = new Label
		{
			Text = name,
			FontFamily = on ? "MontserratBold" : "MontserratSemiBold",
			FontSize = 11,
			MaxLines = 2,
			LineBreakMode = LineBreakMode.TailTruncation,
			HorizontalTextAlignment = TextAlignment.Center,
			HorizontalOptions = LayoutOptions.Center
		}.Tinted(Label.TextColorProperty, on ? OnInk : Ink);

		var tile = new Border
		{
			Padding = new Thickness(4, 8),
			MinimumHeightRequest = 92,
			StrokeThickness = on ? 2 : 1,
			StrokeShape = new RoundRectangle { CornerRadius = 12 },
			Content = new VerticalStackLayout { Spacing = 6, Children = { icon, label } }
		}.Themed(on ? OnEdge : Edge, on ? OnSoft : Card);

		var words = description ?? name;
		return tile.Described(on ? $"{words}, selected" : words).WhenTapped(tap);
	}

	/// <summary>A small grey heading over a group of choices.</summary>
	public static Label Caption(string text) =>
		new Label { Text = text, Style = Parts.Style("FieldLabel") };
}
