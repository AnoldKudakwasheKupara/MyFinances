using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>Route names for the Assets &amp; liabilities, Categories and Exchange rates screens.</summary>
public static class HoldingsRoutes
{
	public const string Holdings = "holdings";
	public const string Holding = "holding";
	public const string HoldingForm = "holding-form";
	public const string Categories = "categories";
	public const string CategoryForm = "category-form";
	public const string ExchangeRates = "exchange-rates";
	public const string ExchangeRateForm = "exchange-rate-form";
}

/// <summary>
/// Assets &amp; liabilities, as the website's page: net worth today with
/// what makes it up, and the things counted that are not accounts or
/// debts, such as a house, a car or a store account.
/// </summary>
public sealed class HoldingsPage : ContentPage
{
	public const string Group = "holdings";
	private const string NetWorthKey = "holdings-net-worth";
	private const string TrendKey = "holdings-net-worth-trend";

	private static readonly Dictionary<string, string> GroupIcons = new()
	{
		[NetWorthGroups.Accounts] = Icons.Bank,
		[NetWorthGroups.OwedToMe] = HoldingsParts.HandHoldingDollar,
		[NetWorthGroups.Assets] = HoldingsParts.House,
		[NetWorthGroups.IOwe] = HoldingsParts.MoneyBillWave,
		[NetWorthGroups.Liabilities] = HoldingsParts.CreditCard
	};

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _statement = new() { Spacing = 12 };
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _holdings = new();
	private readonly VerticalStackLayout _trend = new();
	private readonly VerticalStackLayout _projects = new();
	private readonly Label _count = new() { Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private bool _drawn;

	public HoldingsPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Assets & liabilities";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Your net worth: what you have less what you owe. Accounts and debts are counted from their own pages; " +
			"add here only what is not tracked there, such as a house, a car or a store account.");

		var addAsset = new Button { Text = "Add asset" };
		addAsset.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{HoldingsRoutes.HoldingForm}?kind={HoldingKind.Asset}");

		var addLiability = new Button { Text = "Add liability", Style = Parts.Style("LightButton") };
		addLiability.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{HoldingsRoutes.HoldingForm}?kind={HoldingKind.Liability}");

		var listHead = new Grid
		{
			Padding = new Thickness(16, 14, 16, 6),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 10,
			Children =
			{
				new Label { Text = HoldingsParts.House, Style = Parts.Style("Icon"), VerticalOptions = LayoutOptions.Center },
				new Label { Text = "Your other assets & liabilities", Style = Parts.Style("PanelTitle"), VerticalOptions = LayoutOptions.Center }.Column(1),
				_count.Column(2)
			}
		};

		Content = Kit.WithFab(HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children =
			{
				_notice,
				_busy,
				_statement,
				_pending,
				new Border
				{
					Style = Parts.Style("Card"),
					Padding = 0,
					Content = new VerticalStackLayout { Children = { listHead, _holdings } }
				},
				HoldingsParts.Pair(addLiability, addAsset),
				_trend,
				_projects
			}
		}, ReloadAsync), AddAsync, "Add an asset or liability");

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, Group);

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn)
		{
			var statement = await _data.CachedAsync<NetWorthResponse>(NetWorthKey);
			var holdings = await _data.CachedAsync<List<HoldingResponse>>(Group);

			if (statement != null || holdings != null)
				_busy.IsVisible = false;

			if (statement != null)
				DrawStatement(statement);

			if (holdings != null)
				DrawHoldings(holdings);

			if (await _data.CachedAsync<NetWorthTrendResponse>(TrendKey) is { } trend)
				DrawTrend(trend);

			if (await _data.CachedAsync<List<ProjectResponse>>(ProjectsRoutes.ListKey) is { } projects)
				DrawProjects(projects);
		}

		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_sync.Sent -= _onSent;
		_sync.Changed -= _onChanged;
	}

	private async Task ReloadAsync()
	{
		_sync.Kick();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var statement = await _data.LoadAsync(NetWorthKey, () => _api.GetAsync<NetWorthResponse>("holdings/net-worth"));
		var holdings = await _data.LoadAsync(Group, () => _api.GetAsync<List<HoldingResponse>>("holdings"));

		_busy.IsVisible = false;
		_notice.Show(statement.Problem ?? holdings.Problem);

		if (statement.Value != null)
			DrawStatement(statement.Value);

		if (holdings.Value != null)
			DrawHoldings(holdings.Value);

		var trend = await _data.LoadAsync(TrendKey, () => _api.GetAsync<NetWorthTrendResponse>("holdings/net-worth/trend?months=12"));

		if (trend.Value != null)
			DrawTrend(trend.Value);

		var projects = await _data.LoadAsync(ProjectsRoutes.ListKey, () => _api.GetAsync<List<ProjectResponse>>("projects"));

		if (projects.Value != null)
			DrawProjects(projects.Value);
	}

	/// <summary>Net worth at each month end: a line, then the figures, newest first, with what had no rate.</summary>
	private void DrawTrend(NetWorthTrendResponse trend)
	{
		var format = _session.Me?.DateFormat;
		var c = trend.Currency;
		var body = new VerticalStackLayout { Padding = new Thickness(16, 0, 16, 14), Spacing = 8 };

		_trend.Children.Clear();

		if (trend.Months.Count == 0)
			return;

		body.Children.Add(new GraphicsView
		{
			HeightRequest = 170,
			Drawable = new ReportChart
			{
				Chart = new ReportChartResponse("line",
					trend.Months.Select(m => m.Month.ToString("MMM yy", System.Globalization.CultureInfo.InvariantCulture)).ToList(),
					[new ReportSeries("Net worth", trend.Months.Select(m => m.NetWorth).ToList())],
					c)
			}
		}.Let(v => SemanticProperties.SetDescription(v, "Net worth at the end of each month; the same figures are listed below.")));

		foreach (var m in trend.Months.Reverse())
		{
			var label = Display.Date(m.AsOf, format) + (m.AsOf == HoldingsParts.Today ? " (today)" : "") + (m.Unconverted.Count > 0 ? " *" : "");

			body.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					PlanParts.Detail(label),
					PlanParts.Detail(Amounts.Format(m.NetWorth, c), m.NetWorth < 0 ? Palette.Expense : null).Column(1)
				}
			});
		}

		var gaps = trend.Months.Where(m => m.Unconverted.Count > 0).ToList();

		if (gaps.Count > 0)
		{
			body.Children.Add(PlanParts.Muted("* Left out for want of a rate to " + c + ": " + string.Join("; ", gaps.Select(g =>
				g.Month.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + ": " +
				string.Join(", ", g.Unconverted.Select(u => $"{u.Name} ({Amounts.Format(u.Original, u.Currency)})")))) + ".", Palette.Warning));
		}

		body.Children.Add(PlanParts.Muted("Each month uses the balances, debts and latest valuations on its last day, at the rates recorded by then."));

		_trend.Children.Add(HoldingsParts.Panel(HoldingsParts.ChartLine, "Net worth by month", $"In {c}", body));
	}

	/// <summary>Projects that are not done, each with its meter; all of them a tap away.</summary>
	private void DrawProjects(List<ProjectResponse> projects)
	{
		var running = projects.Where(p => p.Status != ProjectStatus.Done).ToList();
		var rows = new VerticalStackLayout();

		_projects.Children.Clear();

		if (running.Count == 0)
		{
			rows.Children.Add(HoldingsParts.Empty(ProjectsRoutes.Hammer, "No projects running",
				"Building, a wedding or a small business: give it a budget and tag its spending in quick add."));
		}
		else
		{
			HoldingsParts.AddRows(rows, running.Select(p => ProjectsRoutes.Row(p, () => Shell.Current.GoToAsync($"{ProjectsRoutes.Project}?id={p.Id}"))));
		}

		var all = Parts.SmallButton(projects.Count == 0 ? "New project" : $"All projects ({projects.Count})",
			() => Shell.Current.GoToAsync(projects.Count == 0 ? ProjectsRoutes.ProjectForm : ProjectsRoutes.Projects));
		all.HorizontalOptions = LayoutOptions.Start;
		all.Margin = new Thickness(16, 4, 16, 14);
		rows.Children.Add(all);

		_projects.Children.Add(HoldingsParts.Panel(ProjectsRoutes.Hammer, "Projects", null, rows));
	}

	private Task AddAsync() => AddAsync(this);

	private static async Task AddAsync(Page page)
	{
		var choice = await page.DisplayActionSheetAsync("Add", "Cancel", null, "Asset", "Liability");

		if (choice == "Asset" || choice == "Liability")
			await Shell.Current.GoToAsync($"{HoldingsRoutes.HoldingForm}?kind={choice}");
	}

	private void DrawStatement(NetWorthResponse s)
	{
		var format = _session.Me?.DateFormat;

		_drawn = true;
		_statement.Children.Clear();

		_statement.Children.Add(HoldingsParts.Hero("Net worth", Amounts.Format(s.NetWorth, s.Currency),
			$"On {Display.Date(s.AsOf, format)}, in {s.Currency}"));

		_statement.Children.Add(HoldingsParts.Pair(
			HoldingsParts.Stat("Total assets", Amounts.Format(s.Assets, s.Currency), "Accounts, money owed to you and other assets"),
			HoldingsParts.Stat("Total liabilities", Amounts.Format(s.Liabilities, s.Currency), "Debts you owe and other liabilities")));

		if (s.Unconverted.Count > 0)
		{
			_statement.Children.Add(HoldingsParts.Alert(
				$"Left out for want of an exchange rate to {s.Currency}: " +
				string.Join(", ", s.Unconverted.Select(u => $"{u.Name} ({Amounts.Format(u.Original, u.Currency)})")) + ".",
				action: () => Shell.Current.GoToAsync(HoldingsRoutes.ExchangeRates),
				actionText: "Record a rate"));
		}

		var body = new VerticalStackLayout { Padding = new Thickness(0, 0, 0, 6) };

		if (s.Groups.Count == 0)
		{
			body.Children.Add(HoldingsParts.Empty(HoldingsParts.ChartLine, "Nothing to count yet",
				"Add accounts, debts or assets and your net worth appears here."));
		}

		foreach (var g in s.Groups)
		{
			var total = new Label
			{
				Text = (g.IsLiability ? "−" : "") + Amounts.Format(g.Total, s.Currency),
				FontFamily = "MontserratBold",
				FontSize = 14,
				VerticalOptions = LayoutOptions.Center
			};

			if (g.IsLiability)
				total.TextColor = Palette.Expense;

			body.Children.Add(new Grid
			{
				Padding = new Thickness(16, 12, 16, 2),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 8,
				Children =
				{
					new Label { Text = GroupIcons.GetValueOrDefault(g.Name, Icons.Wallet), Style = Parts.Style("Icon"), FontSize = 12, VerticalOptions = LayoutOptions.Center },
					new Label { Text = g.Name.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), VerticalOptions = LayoutOptions.Center }.Column(1),
					total.Column(2)
				}
			});

			foreach (var l in g.Lines)
				body.Children.Add(LineRow(l, s.Currency));
		}

		_statement.Children.Add(HoldingsParts.Panel(HoldingsParts.ChartLine, "What makes up your net worth", null, body));
	}

	private static View LineRow(NetWorthLineResponse l, Currency reporting)
	{
		var end = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
		end.Children.Add(new Label { Text = Amounts.Format(l.Original, l.Currency), Style = Parts.Style("Amount"), FontSize = 13, HorizontalOptions = LayoutOptions.End });

		if (l.Currency != reporting)
		{
			end.Children.Add(new Label
			{
				Text = l.Converted == null ? "no rate" : "≈ " + Amounts.Format(l.Converted.Value, reporting),
				Style = Parts.Style("Secondary"),
				FontSize = 12,
				HorizontalOptions = LayoutOptions.End,
				TextColor = l.Converted == null ? Palette.Warning : Palette.Muted
			});
		}

		var route = (l.Source, l.SourceId) switch
		{
			("account", { } id) => $"{AppShell.Routes.Account}?id={id}",
			("holding", { } id) => $"{HoldingsRoutes.Holding}?id={id}",
			("debt", { } id) => $"debt?id={id}",
			_ => null
		};

		var row = new Grid
		{
			Padding = new Thickness(16, 7),
			MinimumHeightRequest = 48,
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				new Label { Text = l.Name, Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation },
				end.Column(1)
			}
		};

		if (route != null)
			row.OnTap(() => Shell.Current.GoToAsync(route));

		return row;
	}

	private void DrawHoldings(List<HoldingResponse> holdings)
	{
		var format = _session.Me?.DateFormat;

		_count.Text = holdings.Count == 1 ? "1 item" : $"{holdings.Count} items";

		if (holdings.Count == 0)
		{
			_holdings.Children.Clear();
			_holdings.Children.Add(HoldingsParts.Empty(HoldingsParts.House, "Nothing added yet",
				"Property, vehicles, electronics, business interests and investments not held in an account."));
			return;
		}

		HoldingsParts.AddRows(_holdings, holdings.Select(h => (View)HoldingsParts.Row(
			Parts.IconTile(h.Kind.Icon(), h.Kind.Ink(), 34),
			h.Name,
			h.Category.Text() + (h.IsClosed ? " · sold or settled" : "") +
				" · valued " + (h.ValuedOn is { } on ? Display.Date(on, format) : "never") +
				(h.Cost?.Cost is { } cost ? " · cost " + Amounts.Format(cost, h.Currency) : ""),
			Value(h),
			() => Shell.Current.GoToAsync($"{HoldingsRoutes.Holding}?id={h.Id}"),
			h.IsClosed ? 0.7 : 1)));
	}

	/// <summary>What it is worth, and under it the gain or loss on what it cost, when a cost is known.</summary>
	private static View Value(HoldingResponse h)
	{
		var end = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
		end.Children.Add(new Label { Text = Amounts.Format(h.LatestValue ?? 0, h.Currency), Style = Parts.Style("Amount"), HorizontalOptions = LayoutOptions.End });

		if (h.Cost?.Gain is { } gain)
		{
			end.Children.Add(new Label
			{
				Text = HoldingsParts.Gain(gain, h.Cost.GainPercent, h.Currency),
				Style = Parts.Style("Muted"),
				TextColor = gain < 0 ? Palette.Expense : Palette.Income,
				HorizontalOptions = LayoutOptions.End
			});
		}

		return end;
	}
}

/// <summary>The statement's group names, as NetWorthService names them.</summary>
public static class NetWorthGroups
{
	public const string Accounts = "Accounts";
	public const string OwedToMe = "Owed to me";
	public const string Assets = "Other assets";
	public const string IOwe = "Debts I owe";
	public const string Liabilities = "Other liabilities";
}
