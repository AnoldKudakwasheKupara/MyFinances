using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>The website's bell: what needs attention now, most urgent first.</summary>
public sealed class RemindersPage : ContentPage
{
	private readonly Reminders _reminders;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _list = new() { Spacing = 10 };
	private readonly Label _empty = new()
	{
		Text = "Nothing needs your attention. Bills due, budgets running over and late debts show up here.",
		HorizontalTextAlignment = TextAlignment.Center,
		Margin = new Thickness(20, 40),
		IsVisible = false
	};
	private readonly RefreshView _refresher;

	public RemindersPage(Reminders reminders)
	{
		_reminders = reminders;

		Title = "Reminders";
		_empty.Style = Parts.Style("Muted");

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = new Thickness(16, 16, 16, 32),
					Spacing = 12,
					Children = { _notice, _list, _empty }
				}
			}
		};
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			await LoadAsync();
			_refresher.IsRefreshing = false;
		};

		Content = _refresher;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _reminders.LoadAsync();

		_notice.Show(loaded.Problem);

		if (loaded.Value == null)
			return;

		_list.Children.Clear();
		_empty.IsVisible = loaded.Value.Count == 0;

		foreach (var r in loaded.Value)
			_list.Children.Add(Row(r));
	}

	private static Border Row(ReminderResponse r)
	{
		var (color, light, dark) = r.Level switch
		{
			ReminderLevelCode.Urgent => (Palette.Expense, "#FFF5F5", "#321B1B"),
			ReminderLevelCode.Warning => (Palette.Warning, "#FFF5E6", "#2E2414"),
			_ => (Palette.Transfer, "#EEF6FB", "#18242C")
		};

		var icon = r.Kind switch
		{
			"bills" => Icons.Bills,
			"budgets" => Icons.Budgets,
			"debts" => Icons.Debts,
			"goals" => Icons.PiggyBank,
			"exchangerates" => Icons.Exchange,
			_ => Icons.Bell
		};

		var row = new Border
		{
			Padding = new Thickness(14, 12),
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
			StrokeThickness = 0,
			Content = new Grid
			{
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 12,
				Children =
				{
					Parts.IconTile(icon, color, 36),
					new VerticalStackLayout
					{
						Spacing = 3,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label { Text = r.Title, Style = Parts.Style("RowTitle") },
							new Label { Text = r.Detail, Style = Parts.Style("Muted") }
						}
					}.Column(1),
					new Label { Text = Icons.ChevronRight, FontFamily = "FA", FontSize = 12, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center }.Column(2)
				}
			}
		}.Themed((light, dark), (light, dark));

		return row.OnTap(async () =>
		{
			if (Reminders.RouteFor(r.Kind, r.Id) is { } route && route != AppShell.Routes.Reminders)
				await Shell.Current.GoToAsync(route);
		});
	}
}
