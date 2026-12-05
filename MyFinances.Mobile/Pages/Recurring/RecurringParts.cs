using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes, outbox groups and pieces for the regular entries screens.</summary>
public static class RecurringRoutes
{
	public const string List = "recurring";
	public const string Form = "recurring-form";
	public const string Confirm = "recurring-confirm";

	/// <summary>Where new entries, changes, confirmations and skips wait to be sent.</summary>
	public const string Group = "recurring";

	public const string CacheKey = "recurring";
	public const string PendingKey = "recurring-pending";
}

public static class RecurringParts
{
	/// <summary>"In" or "Out" in its colour, with the amount.</summary>
	public static string Sign(RecurringEntryResponse r) =>
		r.Type == TransactionType.Income ? "+" + Amounts.Format(r.Amount, r.Currency)
		: r.Type == TransactionType.Expense ? "−" + Amounts.Format(r.Amount, r.Currency)
		: Amounts.Format(r.Amount, r.Currency);

	public static Color Ink(TransactionType type) => type switch
	{
		TransactionType.Income => Palette.Income,
		TransactionType.Transfer => Palette.Transfer,
		_ => Palette.Expense
	};

	public static string When(RecurringEntryResponse r, string? dateFormat)
	{
		var date = Display.Date(r.NextDate, dateFormat);

		return r.DaysUntil switch
		{
			< 0 when r.DueCount > 1 => $"Due since {date} · {r.DueCount} waiting",
			< 0 => $"Due since {date}",
			0 => "Due today",
			1 => "Tomorrow",
			_ => $"{date} · in {r.DaysUntil} days"
		};
	}

	/// <summary>The dashboard's badge: "N regular entries to confirm", opening the pending list.</summary>
	public static Border PendingCard(int count) =>
		new Border
		{
			Padding = new Thickness(14, 12),
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			StrokeThickness = 1,
			Content = new Grid
			{
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					new Label { Text = Icons.Repeat, FontFamily = "FA", FontSize = 14, TextColor = Palette.Warning, VerticalOptions = LayoutOptions.Center },
					new VerticalStackLayout
					{
						Spacing = 2,
						Children =
						{
							new Label
							{
								Text = count == 1 ? "1 regular entry to confirm" : $"{count} regular entries to confirm",
								FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = Palette.Warning
							},
							new Label { Text = "Nothing is recorded until you confirm it.", Style = Parts.Style("Muted") }
						}
					}.Column(1),
					new Label { Text = Icons.ChevronRight, FontFamily = "FA", FontSize = 12, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center }.Column(2)
				}
			}
		}
		.Themed(("#FFE0B3", "#5A4320"), ("#FFF5E6", "#2E2414"))
		.OnTap(() => Shell.Current.GoToAsync(RecurringRoutes.List));
}
