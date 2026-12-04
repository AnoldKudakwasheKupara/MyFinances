using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes, outbox group, cache keys and words for the People screens.</summary>
public static class PeopleRoutes
{
	public const string People = "people";
	public const string Person = "person";

	/// <summary>Where lends, borrows, repayments and reminders wait to be sent.</summary>
	public const string Group = "people";

	public const string CacheKey = "people";

	public static string CacheKeyOf(int id) => $"person-{id}";
}

public static class PeopleWords
{
	/// <summary>+200 owed to you, −80 you owe, in the currency's own format.</summary>
	public static string Signed(decimal net, Currency currency) =>
		net > 0 ? "+" + Amounts.Format(net, currency) : net < 0 ? "−" + Amounts.Format(-net, currency) : Amounts.Format(0, currency);

	public static string Standing(PersonStanding s)
	{
		var word = Contracts.People.Standing(s);
		return char.ToUpperInvariant(word[0]) + word[1..];
	}

	public static string Initials(string name)
	{
		var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

		return parts.Length switch
		{
			0 => "?",
			1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
			_ => $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant()
		};
	}

	/// <summary>Overdue, due soon, settled, or nothing: status always has a word.</summary>
	public static View? Badge(PersonSummaryResponse p)
	{
		var today = DateOnly.FromDateTime(DateTime.Today);

		if (p.IsOverdue)
			return Parts.Pill("Overdue", Palette.Expense, ("#FDECEC", "#3A1E1E"));

		if (p.Standing == PersonStanding.Settled)
			return Parts.Pill("Settled", Palette.Muted, ("#F1EFEA", "#262C30"));

		if (p.NextDue is { } due && due.DayNumber - today.DayNumber is >= 0 and <= 30)
		{
			var days = due.DayNumber - today.DayNumber;
			return Parts.Pill(days == 0 ? "Due today" : $"Due in {days} d", Palette.Warning, ("#FFF4E0", "#3A2E1A"));
		}

		return null;
	}

	/// <summary>The round initials, as the style guide's People rows.</summary>
	public static Border Avatar(string name) => new Border
	{
		WidthRequest = 42,
		HeightRequest = 42,
		StrokeThickness = 0,
		StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 21 },
		Content = new Label
		{
			Text = Initials(name),
			FontFamily = "MontserratBold",
			FontSize = 14,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center
		}.Let(l => l.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#2F3B8F"), Color.FromArgb("#B4BFFF")))
	}.Let(b => b.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#E8EAF7"), Color.FromArgb("#232A5E")));
}

/// <summary>
/// People, as the website's People tab: totals per currency (owed to
/// you, you owe, net), Everyone / I owe / Owed to me, and one row per
/// person with the net in each currency and an overdue badge. Lend and
/// Borrow open quick add.
/// </summary>
public sealed class PeoplePage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly RefreshView _refresher;
	private PeopleResponse? _list;
	private string _show = "all";
	private bool _drawn;

	public PeoplePage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "People";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Who owes you and whom you owe, with the net in each currency. Lend and Borrow make a debt; " +
			"repayments are a tap on the person. Lending and borrowing are never counted as income or spending.");

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = PlanParts.FabPadding,
					Spacing = 16,
					Children = { _notice, _busy, _body, _waiting }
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

		Content = Kit.WithFab(_refresher, AddAsync, "Lend or borrow");

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
		_sync.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await _changes.ShowWaitingAsync(_waiting, PeopleRoutes.Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (!_drawn && await _data.CachedAsync<PeopleResponse>(PeopleRoutes.CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(PeopleRoutes.CacheKey, () => _api.GetAsync<PeopleResponse>("people"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);

		await _changes.ShowWaitingAsync(_waiting, PeopleRoutes.Group);
	}

	private void Draw(PeopleResponse list)
	{
		_drawn = true;
		_list = list;
		_body.Children.Clear();

		if (list.People.Count == 0)
		{
			_body.Children.Add(Empty());
			return;
		}

		_body.Children.Add(Totals(list));
		_body.Children.Add(Segments());

		var shown = _show switch
		{
			"owe" => list.People.Where(p => p.Amounts.Any(a => a.IOwe > 0)),
			"owed" => list.People.Where(p => p.Amounts.Any(a => a.OwedToMe > 0)),
			_ => list.People
		};

		var rows = new VerticalStackLayout();

		foreach (var p in shown)
		{
			if (rows.Children.Count > 0)
				rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			rows.Children.Add(Row(p));
		}

		if (rows.Children.Count == 0)
			rows.Children.Add(new Label { Text = "Nobody here.", Style = Parts.Style("Muted"), Padding = new Thickness(16, 14) });

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows });

		var lend = new Button { Text = "Lend", Style = Parts.Style("LightButton") };
		lend.Clicked += async (_, _) => await OpenQuickAddAsync(TransactionType.DebtOut, null);
		var borrow = new Button { Text = "Borrow", Style = Parts.Style("LightButton") };
		borrow.Clicked += async (_, _) => await OpenQuickAddAsync(TransactionType.DebtIn, null);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 10,
			Children = { lend, borrow.Column(1) }
		});
	}

	/// <summary>Owed to you and you owe, each currency on its own line, and the net.</summary>
	private View Totals(PeopleResponse list)
	{
		View Tile(string label, IEnumerable<string> values, Color ink) => new Border
		{
			Style = Parts.Style("Card"),
			Padding = new Thickness(14, 12),
			Content = new VerticalStackLayout
			{
				Spacing = 2,
				Children =
				{
					new Label { Text = label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10 },
					new Label { Text = string.Join("\n", values.DefaultIfEmpty("0")), FontFamily = "MontserratBold", FontSize = 17, TextColor = ink }
				}
			}
		};

		var t = list.Totals;

		var grid = new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
			ColumnSpacing = 10,
			RowSpacing = 10,
			Children =
			{
				Tile("Owed to you", t.Select(x => Amounts.Format(x.OwedToMe, x.Currency)), Palette.Income),
				Tile("You owe", t.Select(x => Amounts.Format(x.IOwe, x.Currency)), Palette.Expense).Column(1)
			}
		};

		var net = Tile(list.Overdue > 0 ? $"Net · {list.Overdue} overdue" : "Net", t.Select(x => PeopleWords.Signed(x.Net, x.Currency)), Palette.Head).Row(1);
		Grid.SetColumnSpan(net, 2);
		grid.Children.Add(net);

		return grid;
	}

	private View Segments()
	{
		var row = new Grid { ColumnSpacing = 6 };
		var options = new[] { ("all", "Everyone"), ("owe", "I owe"), ("owed", "Owed to me") };

		for (var i = 0; i < options.Length; i++)
		{
			var (key, text) = options[i];
			var on = key == _show;
			var button = new Button
			{
				Text = text,
				FontSize = 13,
				MinimumHeightRequest = 44,
				Style = Parts.Style(on ? "PrimaryButton" : "LightButton")
			};

			SemanticProperties.SetDescription(button, on ? $"{text}, selected" : text);
			button.Clicked += (_, _) =>
			{
				_show = key;

				if (_list != null)
					Draw(_list);
			};

			row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			row.Children.Add(button.Column(i));
		}

		return row;
	}

	private Grid Row(PersonSummaryResponse p)
	{
		var sub = PeopleWords.Standing(p.Standing);

		if (p.NextDue is { } due)
			sub += $" · due {due:d MMM}";

		var end = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };

		foreach (var a in p.Amounts)
		{
			end.Children.Add(new Label
			{
				Text = PeopleWords.Signed(a.Net, a.Currency),
				Style = Parts.Style("Amount"),
				TextColor = a.Net > 0 ? Palette.Income : Palette.Head,
				HorizontalOptions = LayoutOptions.End
			});
		}

		if (PeopleWords.Badge(p) is { } badge)
		{
			badge.HorizontalOptions = LayoutOptions.End;
			end.Children.Add(badge);
		}

		var row = new Grid
		{
			Padding = new Thickness(16, 12),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				PeopleWords.Avatar(p.Name),
				new VerticalStackLayout
				{
					Spacing = 2,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = p.Name, Style = Parts.Style("RowTitle") },
						new Label { Text = sub, Style = Parts.Style("Muted") }
					}
				}.Column(1),
				end.Column(2)
			}
		};

		SemanticProperties.SetDescription(row, $"{p.Name}, {sub}, " + string.Join(", ", p.Amounts.Select(a => PeopleWords.Signed(a.Net, a.Currency))));

		return row.OnTap(() => Shell.Current.GoToAsync($"{PeopleRoutes.Person}?id={p.CounterpartyId}"));
	}

	private Border Empty()
	{
		var lend = new Button { Text = "Lend money" };
		lend.Clicked += async (_, _) => await OpenQuickAddAsync(TransactionType.DebtOut, null);

		var borrow = new Button { Text = "Borrow money", Style = Parts.Style("LightButton") };
		borrow.Clicked += async (_, _) => await OpenQuickAddAsync(TransactionType.DebtIn, null);

		return new Border
		{
			Style = Parts.Style("Card"),
			Padding = new Thickness(24, 28),
			Content = new VerticalStackLayout
			{
				Spacing = 10,
				Children =
				{
					Parts.IconTile(Icons.Handshake, null, 56).Let(t => t.HorizontalOptions = LayoutOptions.Center),
					new Label { Text = "Nobody owes or is owed yet", Style = Parts.Style("PanelTitle"), FontSize = 17, HorizontalTextAlignment = TextAlignment.Center },
					new Label
					{
						Text = "Record money you lend or borrow, and see who owes whom, when it is due and what has been paid back.",
						Style = Parts.Style("Secondary"),
						HorizontalTextAlignment = TextAlignment.Center
					},
					lend,
					borrow
				}
			}
		};
	}

	private async Task AddAsync()
	{
		const string lend = "Lend";
		const string borrow = "Borrow";

		var pick = await DisplayActionSheetAsync("Lend or borrow", "Cancel", null, lend, borrow);

		if (pick is lend or borrow)
			await OpenQuickAddAsync(pick == lend ? TransactionType.DebtOut : TransactionType.DebtIn, null);
	}

	/// <summary>Quick add, already on Lend or Borrow, with the person when known.</summary>
	internal static Task OpenQuickAddAsync(TransactionType kind, string? person)
	{
		var query = new Dictionary<string, object> { ["type"] = kind.ToString() };

		if (person != null)
			query["counterparty"] = person;

		return Shell.Current.GoToAsync(AppShell.Routes.QuickAdd, query);
	}
}
