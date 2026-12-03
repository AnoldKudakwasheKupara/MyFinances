using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// What you owe and what is owed to you, as the website's Debts &amp;
/// loans page: the totals, then each side with what is outstanding.
/// </summary>
public sealed class DebtsPage : ContentPage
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

	public DebtsPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;
		_changes = changes;

		Title = "Debts & loans";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "What you owe and what is owed to you. Repayments split principal from interest, so only interest counts as a cost or earnings.");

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

		Content = Kit.WithFab(_refresher, AddAsync, "Add a debt or loan");

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
		_sync.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await _changes.ShowWaitingAsync(_waiting, DebtRoutes.Group));
	}

	internal static FontImageSource AddIcon()
	{
		var icon = new FontImageSource { FontFamily = "FA", Glyph = Icons.Plus, Size = 18 };
		icon.SetAppThemeColor(FontImageSource.ColorProperty, Color.FromArgb("#3F4245"), Color.FromArgb("#E4E7E9"));
		return icon;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<DebtsResponse>(DebtRoutes.CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(DebtRoutes.CacheKey, () => _api.GetAsync<DebtsResponse>("debts"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);

		await _changes.ShowWaitingAsync(_waiting, DebtRoutes.Group);
	}

	private void Draw(DebtsResponse list)
	{
		_drawn = true;
		_body.Children.Clear();

		if (list.IOwe.Count == 0 && list.OwedToMe.Count == 0)
		{
			_body.Children.Add(Empty());
			return;
		}

		_body.Children.Add(Totals(list));

		foreach (var (title, debts) in new[] { ("Money I owe", list.IOwe), ("Money owed to me", list.OwedToMe) })
		{
			if (debts.Count == 0)
				continue;

			var rows = new VerticalStackLayout();

			rows.Children.Add(new Grid
			{
				Padding = new Thickness(16, 14, 16, 6),
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					new Label { Text = title, Style = Parts.Style("PanelTitle") },
					new Label { Text = $"{debts.Count(d => d.Status == DebtStatus.Active)} active", Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center }.Column(1)
				}
			});

			foreach (var d in debts)
			{
				rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
				rows.Children.Add(Row(d));
			}

			_body.Children.Add(new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows });
		}
	}

	/// <summary>You owe, owed to you and overdue, as the website's three tiles.</summary>
	private View Totals(DebtsResponse list)
	{
		static string Note(DebtTotalResponse t, string complete, string what) =>
			t.IsComplete ? complete : $"Some {what} have no rate to {t.Currency} and are left out";

		View Tile(string label, string value, string note, Color ink) => new Border
		{
			Style = Parts.Style("Card"),
			Padding = new Thickness(14, 12),
			Content = new VerticalStackLayout
			{
				Spacing = 2,
				Children =
				{
					new Label { Text = label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10 },
					new Label { Text = value, FontFamily = "MontserratBold", FontSize = 17, TextColor = ink },
					new Label { Text = note, Style = Parts.Style("Secondary") }
				}
			}
		};

		var grid = new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
			ColumnSpacing = 10,
			RowSpacing = 10,
			Children =
			{
				Tile("You owe", Amounts.Format(list.TotalIOwe.Amount, list.TotalIOwe.Currency),
					Note(list.TotalIOwe, "Outstanding on active debts", "debts"), ViewModels.Palette.Expense),
				Tile("Owed to you", Amounts.Format(list.TotalOwedToMe.Amount, list.TotalOwedToMe.Currency),
					Note(list.TotalOwedToMe, "Outstanding on active loans you made", "loans"), ViewModels.Palette.Income).Column(1)
			}
		};

		var overdue = Tile("Overdue", list.Overdue.ToString(), "Past their due date with money outstanding",
			list.Overdue > 0 ? ViewModels.Palette.Warning : ViewModels.Palette.Head).Row(1);
		Grid.SetColumnSpan(overdue, 2);
		grid.Children.Add(overdue);

		return grid;
	}

	private Grid Row(DebtResponse d)
	{
		var sub = $"{d.Counterparty} · {DebtWords.Type(d.Type)}";

		if (d.DueDate is { } due)
			sub += $" · due {Display.Date(due, _session.Me?.DateFormat)}";

		var main = new VerticalStackLayout
		{
			Spacing = 2,
			VerticalOptions = LayoutOptions.Center,
			Children =
			{
				new Label { Text = d.Description, Style = Parts.Style("RowTitle") },
				new Label { Text = sub, Style = Parts.Style("Muted"), LineBreakMode = LineBreakMode.TailTruncation },
				DebtWords.Meter(d)
			}
		};

		var end = new VerticalStackLayout
		{
			Spacing = 4,
			VerticalOptions = LayoutOptions.Center,
			Children =
			{
				new Label { Text = Amounts.Format(d.Outstanding, d.Currency), Style = Parts.Style("Amount") },
				DebtWords.State(d, LayoutOptions.End)
			}
		};

		var row = new Grid
		{
			Padding = new Thickness(16, 12),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(DebtWords.Icon(d.Direction), DebtWords.Ink(d.Direction), 34),
				main.Column(1),
				end.Column(2)
			}
		};

		return row.OnTap(() => Shell.Current.GoToAsync($"{DebtRoutes.Debt}?id={d.Id}"));
	}

	private Border Empty()
	{
		var owe = new Button { Text = "Money I owe" };
		owe.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{DebtRoutes.Form}?direction={DebtDirection.IOwe}");

		var owed = new Button { Text = "Money owed to me", Style = Parts.Style("LightButton") };
		owed.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{DebtRoutes.Form}?direction={DebtDirection.OwedToMe}");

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
						Content = new Label { Text = Icons.Debts, Style = Parts.Style("Icon"), FontSize = 22, HorizontalOptions = LayoutOptions.Center }
					},
					new Label { Text = "No debts recorded", Style = Parts.Style("PanelTitle"), FontSize = 17, HorizontalTextAlignment = TextAlignment.Center },
					new Label
					{
						Text = "Track a loan, a credit card or money a friend borrowed, and see what is left and when it is due.",
						Style = Parts.Style("Secondary"),
						HorizontalTextAlignment = TextAlignment.Center
					},
					owe,
					owed
				}
			}
		};
	}

	/// <summary>The website has a button for each direction; here the + asks which.</summary>
	private async Task AddAsync()
	{
		const string owe = "Money I owe";
		const string owed = "Money owed to me";

		var pick = await DisplayActionSheetAsync("Add a debt", "Cancel", null, owe, owed);

		if (pick is owe or owed)
			await Shell.Current.GoToAsync($"{DebtRoutes.Form}?direction={(pick == owe ? DebtDirection.IOwe : DebtDirection.OwedToMe)}");
	}
}
