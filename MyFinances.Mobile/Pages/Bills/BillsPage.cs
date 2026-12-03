using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Rent, utilities, subscriptions and anything else that comes round
/// again, soonest due first, as the website's Bills page.
/// </summary>
public sealed class BillsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly RefreshView _refresher;
	private bool _drawn;

	public BillsPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;
		_changes = changes;

		Title = "Bills & recurring";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Rent, utilities, subscriptions and anything else that comes round again, soonest due first. Each due date can be paid once.");

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = PlanParts.FabPadding,
					Spacing = 16,
					Children =
					{
						_notice,
						_busy,
						_body,
						_waiting
					}
				}
			}
		};
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			_sync.Kick();
			await LoadAsync();
			_refresher.IsRefreshing = false;
		};

		Content = Kit.WithFab(_refresher, () => Shell.Current.GoToAsync(BillRoutes.Form), "Add bill");

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
		_sync.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await _changes.ShowWaitingAsync(_waiting, BillRoutes.Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<List<BillResponse>>(BillRoutes.CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(BillRoutes.CacheKey, () => _api.GetAsync<List<BillResponse>>("bills"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);

		await _changes.ShowWaitingAsync(_waiting, BillRoutes.Group);
	}

	private void Draw(List<BillResponse> bills)
	{
		_drawn = true;
		_body.Children.Clear();

		if (bills.Count == 0)
		{
			_body.Children.Add(Empty());
			return;
		}

		var overdue = bills.Count(b => b.State == BillState.Overdue);
		var soon = bills.Count(b => b.State == BillState.DueSoon);

		if (overdue > 0 || soon > 0)
		{
			var text = string.Join(" ", new[] { overdue > 0 ? $"{overdue} overdue." : null, soon > 0 ? $"{soon} due soon." : null }.Where(t => t != null));
			var ink = overdue > 0 ? Palette.Expense : Palette.Warning;

			_body.Children.Add(new Border
			{
				Padding = new Thickness(14, 12),
				StrokeShape = new RoundRectangle { CornerRadius = 8 },
				StrokeThickness = 1,
				Content = new Grid
				{
					ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
					ColumnSpacing = 10,
					Children =
					{
						new Label { Text = BillWords.Bell, FontFamily = "FA", FontSize = 14, TextColor = ink, VerticalOptions = LayoutOptions.Center },
						new Label { Text = text, FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = ink }.Column(1)
					}
				}
			}.Themed(
				overdue > 0 ? ("#FED7D7", "#5C2A2A") : ("#FFE0B3", "#5A4320"),
				overdue > 0 ? ("#FFF5F5", "#321B1B") : ("#FFF5E6", "#2E2414")));
		}

		var rows = new VerticalStackLayout();

		foreach (var b in bills)
		{
			if (rows.Children.Count > 0)
				rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			rows.Children.Add(Row(b));
		}

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows });
	}

	private Grid Row(BillResponse b)
	{
		var state = BillWords.State(b);
		state.HorizontalOptions = LayoutOptions.End;

		var sub = $"{Display.Date(b.NextDueDate, _session.Me?.DateFormat)} · {b.Frequency}";

		if (b.AccountName != null)
			sub += $" · {b.AccountName}";

		var row = new Grid
		{
			Padding = new Thickness(16, 12),
			Opacity = b.IsActive ? 1 : 0.75,
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(BillWords.Icon(b.Type), size: 34),
				new VerticalStackLayout
				{
					Spacing = 2,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = b.Name, Style = Parts.Style("RowTitle") },
						new Label { Text = sub, Style = Parts.Style("Muted"), LineBreakMode = LineBreakMode.TailTruncation }
					}
				}.Column(1),
				new VerticalStackLayout
				{
					Spacing = 4,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = Amounts.Format(b.Amount, b.Currency), Style = Parts.Style("Amount") },
						state
					}
				}.Column(2)
			}
		};

		return row.OnTap(() => Shell.Current.GoToAsync($"{BillRoutes.Bill}?id={b.Id}"));
	}

	private static Border Empty()
	{
		var add = new Button { Text = "Add bill", Margin = new Thickness(0, 6, 0, 0) };
		add.Clicked += async (_, _) => await Shell.Current.GoToAsync(BillRoutes.Form);

		return new Border
		{
			Style = Parts.Style("Card"),
			Padding = new Thickness(24, 28),
			Content = new VerticalStackLayout
			{
				Spacing = 10,
				Children =
				{
					new Border
					{
						Style = Parts.Style("IconTile"),
						WidthRequest = 56,
						HeightRequest = 56,
						StrokeShape = new RoundRectangle { CornerRadius = 28 },
						HorizontalOptions = LayoutOptions.Center,
						Content = new Label { Text = Icons.Bills, Style = Parts.Style("Icon"), FontSize = 22, HorizontalOptions = LayoutOptions.Center }
					},
					new Label { Text = "No bills yet", Style = Parts.Style("PanelTitle"), FontSize = 17, HorizontalTextAlignment = TextAlignment.Center },
					new Label
					{
						Text = "Add the bills you pay regularly and MyFinances will remind you before each one is due.",
						Style = Parts.Style("Secondary"),
						HorizontalTextAlignment = TextAlignment.Center
					},
					add
				}
			}
		};
	}
}
