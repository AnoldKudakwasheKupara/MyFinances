using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The amber note at the top of a screen: offline, showing an older
/// copy, or something the server refused.
/// </summary>
public sealed class Notice : ContentView
{
	private readonly Label _text = new() { FontSize = 13 };
	private readonly Label _icon = new() { FontFamily = "FA", FontSize = 14, VerticalOptions = LayoutOptions.Center };

	public Notice()
	{
		IsVisible = false;

		Content = new Border
		{
			Padding = new Thickness(14, 12),
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			StrokeThickness = 1,
			Content = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
				ColumnSpacing = 10,
				Children = { _icon, _text.Column(1) }
			}
		}.Themed(
			stroke: ("#FFE0B3", "#5A4320"),
			background: ("#FFF5E6", "#2E2414"));
	}

	public void Show(string? text, string icon = Icons.Wifi)
	{
		IsVisible = !string.IsNullOrEmpty(text);
		_text.Text = text;
		_icon.Text = icon;
		_text.TextColor = _icon.TextColor = Palette.Warning;
	}

	public void Hide() => IsVisible = false;
}

/// <summary>Small pieces several screens draw the same way.</summary>
public static class Parts
{
	public static Style Style(string key) => (Style)Application.Current!.Resources[key];

	public static T Column<T>(this T view, int column) where T : BindableObject
	{
		Grid.SetColumn(view, column);
		return view;
	}

	public static T Row<T>(this T view, int row) where T : BindableObject
	{
		Grid.SetRow(view, row);
		return view;
	}

	/// <summary>Light and dark colours for a border, picked again when the theme changes.</summary>
	public static Border Themed(this Border border, (string Light, string Dark) stroke, (string Light, string Dark) background)
	{
		border.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb(stroke.Light), Color.FromArgb(stroke.Dark));
		border.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb(background.Light), Color.FromArgb(background.Dark));
		return border;
	}

	public static T OnTap<T>(this T view, Func<Task> action) where T : View
	{
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await action();
		view.GestureRecognizers.Add(tap);
		return view;
	}

	/// <summary>A round or rounded tile with an icon in it.</summary>
	public static Border IconTile(string icon, Color? ink = null, double size = 38, double radius = 10)
	{
		var label = new Label
		{
			Text = icon,
			Style = Style("Icon"),
			FontSize = size * 0.36,
			HorizontalOptions = LayoutOptions.Center
		};

		if (ink != null)
			label.TextColor = ink;

		return new Border
		{
			Style = Style("IconTile"),
			WidthRequest = size,
			HeightRequest = size,
			StrokeShape = new RoundRectangle { CornerRadius = radius },
			Content = label
		};
	}

	/// <summary>The beige currency pill the website puts beside balances.</summary>
	public static Border CurrencyTag(Currency currency) =>
		new Border
		{
			Padding = new Thickness(7, 1),
			HorizontalOptions = LayoutOptions.End,
			VerticalOptions = LayoutOptions.Start,
			StrokeShape = new RoundRectangle { CornerRadius = 9 },
			StrokeThickness = 1,
			Content = new Label { Text = currency.ToString(), FontFamily = "MontserratBold", FontSize = 9 }
				.ThemedText(("#7E6E1E", "#BFB68F"))
		}.Themed(("#ECE4C2", "#4A4428"), ("#F4EFDB", "#2F2C1E"));

	/// <summary>A small rounded label, such as "Archived" or "Waiting to send".</summary>
	public static Border Pill(string text, Color ink, (string Light, string Dark) background) =>
		new Border
		{
			Padding = new Thickness(8, 2),
			HorizontalOptions = LayoutOptions.Start,
			StrokeShape = new RoundRectangle { CornerRadius = 10 },
			StrokeThickness = 0,
			Content = new Label { Text = text, FontFamily = "MontserratSemiBold", FontSize = 11, TextColor = ink }
		}.Themed(background, background);

	public static Label ThemedText(this Label label, (string Light, string Dark) color)
	{
		label.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb(color.Light), Color.FromArgb(color.Dark));
		return label;
	}

	// ---------- Accounts ----------

	public static Border AccountCard(AccountResponse a, Func<Task> open)
	{
		var balance = new Label
		{
			Text = Amounts.Format(a.Balance, a.Currency),
			FontFamily = "MontserratBold",
			FontSize = 21
		};

		if (a.Balance < 0)
			balance.TextColor = Palette.Expense;
		else
			balance.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#1E293B"), Color.FromArgb("#E4E7E9"));

		var card = new Border
		{
			Style = Style("Card"),
			Opacity = a.IsArchived ? 0.7 : 1,
			Content = new VerticalStackLayout
			{
				Spacing = 12,
				Children =
				{
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
						ColumnSpacing = 12,
						Children =
						{
							IconTile(a.Type.Icon()),
							new VerticalStackLayout
							{
								Spacing = 2,
								VerticalOptions = LayoutOptions.Center,
								Children =
								{
									new Label { Text = a.Name, Style = Style("RowTitle") },
									new Label { Text = a.Type.Text() + (a.IsArchived ? " · archived" : ""), Style = Style("Muted") }
								}
							}.Column(1),
							CurrencyTag(a.Currency).Column(2)
						}
					},
					new VerticalStackLayout
					{
						Spacing = 2,
						Children =
						{
							new Label { Text = "BALANCE", Style = Style("Eyebrow"), FontSize = 10 },
							balance
						}
					}
				}
			}
		};

		return card.OnTap(open);
	}

	// ---------- Transactions ----------

	/// <summary>A row in a transaction list, as the website's table shows it.</summary>
	public static Grid TransactionRow(TransactionResponse t, string? dateFormat, Func<Task> open, int? fromAccount = null)
	{
		var (amount, color) = Display.Amount(t, fromAccount);

		var sub = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		sub.Children.Add(new Label { Text = t.Description, Style = Style("RowTitle") });
		sub.Children.Add(new Label { Text = Display.Where(t, dateFormat), Style = Style("Muted"), LineBreakMode = LineBreakMode.TailTruncation });

		var end = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		end.Children.Add(new Label { Text = amount, Style = Style("Amount"), TextColor = color });

		if (t.HasReceipt)
			end.Children.Add(new Label { Text = Icons.Paperclip, FontFamily = "FA", FontSize = 11, HorizontalOptions = LayoutOptions.End, TextColor = Palette.Muted });

		var row = new Grid
		{
			Padding = new Thickness(16, 12),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children = { IconTile(t.Type.Icon(), color, 34), sub.Column(1), end.Column(2) }
		};

		row.OnTap(open);
		return row;
	}

	/// <summary>
	/// A change waiting to reach the server, or one it turned down with
	/// the reason and what can be done about it.
	/// </summary>
	public static Border PendingRow(PendingOperation op, Func<Task>? edit, Func<Task> retry, Func<Task> discard)
	{
		var what = op.Kind switch
		{
			OperationKind.CreateTransaction => op.Summary,
			OperationKind.UpdateTransaction => $"Changes to {op.Summary}",
			OperationKind.DeleteTransaction => $"Deleting {op.Summary}",
			OperationKind.AttachReceipt => $"Receipt for {op.Summary}",
			OperationKind.Send => op.Summary,
			_ => $"Removing the receipt from {op.Summary}"
		};

		var body = new VerticalStackLayout { Spacing = 6 };

		body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 10,
			Children =
			{
				new Label
				{
					Text = op.Failed ? Icons.Warning : Icons.Clock,
					FontFamily = "FA",
					FontSize = 14,
					VerticalOptions = LayoutOptions.Center,
					TextColor = op.Failed ? Palette.Expense : Palette.Warning
				},
				new Label { Text = what, Style = Style("RowTitle") }.Column(1)
			}
		});

		if (!op.Failed)
		{
			body.Children.Add(new Label { Text = "Waiting to send. It goes as soon as there's a connection.", Style = Style("Muted") });
		}
		else
		{
			body.Children.Add(new Label { Text = $"Not accepted: {op.Error}", FontSize = 13, TextColor = Palette.Expense });

			var actions = new HorizontalStackLayout { Spacing = 4 };

			if (edit != null)
				actions.Children.Add(SmallButton("Fix it", edit));

			actions.Children.Add(SmallButton("Try again", retry));
			actions.Children.Add(SmallButton("Discard", discard));
			body.Children.Add(actions);
		}

		return new Border
		{
			Padding = new Thickness(14, 12),
			StrokeShape = new RoundRectangle { CornerRadius = 10 },
			StrokeThickness = 1,
			Content = body
		}.Themed(
			op.Failed ? ("#FED7D7", "#5C2A2A") : ("#FFE0B3", "#5A4320"),
			op.Failed ? ("#FFF5F5", "#321B1B") : ("#FFF5E6", "#2E2414"));
	}

	// ---------- Forms ----------

	/// <summary>A labelled field in the website's bordered box, with an optional hint and error under it.</summary>
	public static VerticalStackLayout Field(string label, View input, string? hint = null, Label? error = null)
	{
		var field = new VerticalStackLayout
		{
			Children =
			{
				new Label { Text = label, Style = Style("FieldLabel") },
				new Border { Style = Style("Field"), Content = input }
			}
		};

		if (hint != null)
			field.Children.Add(new Label { Text = hint, Style = Style("Muted"), Margin = new Thickness(0, 4, 0, 0) });

		if (error != null)
			field.Children.Add(error);

		return field;
	}

	public static Label ErrorLabel() =>
		new() { FontSize = 12, TextColor = Palette.Expense, IsVisible = false, Margin = new Thickness(0, 4, 0, 0) };

	public static void Show(this Label error, string? message)
	{
		error.Text = message;
		error.IsVisible = !string.IsNullOrEmpty(message);
	}

	/// <summary>
	/// An amount as typed: "1250.50", "1 250,50" or "1,250.50". A lone
	/// comma is taken as the decimal mark, as many phones offer it.
	/// </summary>
	public static bool TryAmount(string? text, out decimal amount)
	{
		amount = 0;

		if (string.IsNullOrWhiteSpace(text))
			return false;

		var clean = text.Replace(" ", string.Empty).Replace(" ", string.Empty);

		if (clean.Contains(',') && !clean.Contains('.') && clean.Count(c => c == ',') == 1 && clean.Length - clean.IndexOf(',') <= 3)
			clean = clean.Replace(',', '.');
		else
			clean = clean.Replace(",", string.Empty);

		return decimal.TryParse(clean, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out amount);
	}

	public static string AmountText(decimal amount) =>
		amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

	public static Button SmallButton(string text, Func<Task> action)
	{
		// At least 48 high, so it's easy to hit with a thumb.
		var button = new Button { Text = text, Style = Style("LinkButton"), Padding = new Thickness(8, 4), MinimumHeightRequest = 48 };
		button.Clicked += async (_, _) => await action();
		return button;
	}
}
