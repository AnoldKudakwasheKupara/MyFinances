using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The reports, as the website's Reports &amp; analytics page lists
/// them. Each opens on its own screen with dates, figures, a chart, the
/// table and CSV/PDF downloads.
/// </summary>
public sealed class ReportsPage : ContentPage
{
	public const string Route = "report";

	private const string CacheKey = "reports";

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _rows = new();
	private readonly Border _list;
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly RefreshView _refresher;
	private bool _drawn;

	public ReportsPage(ApiClient api, DataStore data, SyncService sync)
	{
		_api = api;
		_data = data;
		_sync = sync;

		Title = "Reports & analytics";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Every report is worked out from your own records, can be filtered by date, and downloads as CSV or PDF with exactly the figures shown.");

		_list = new Border { Style = Parts.Style("Card"), Padding = 0, IsVisible = false, Content = _rows };

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = new Thickness(16, 16, 16, 32),
					Spacing = 14,
					Children =
					{
						_notice,
						_busy,
						_list
					}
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

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(() => _ = LoadAsync());
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<List<ReportInfo>>(CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var reports = await _data.LoadAsync(CacheKey, () => _api.GetAsync<List<ReportInfo>>("reports"));

		_busy.IsVisible = false;
		_notice.Show(reports.Problem);

		if (reports.Value != null)
			Draw(reports.Value);
	}

	private void Draw(List<ReportInfo> reports)
	{
		_drawn = true;
		_rows.Children.Clear();

		for (var i = 0; i < reports.Count; i++)
		{
			var r = reports[i];

			if (i > 0)
				_rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			_rows.Children.Add(Row(r));
		}

		_list.IsVisible = reports.Count > 0;
	}

	private static Grid Row(ReportInfo r)
	{
		var row = new Grid
		{
			Padding = new Thickness(16, 14),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(ReportIcons.For(r.Key)),
				new VerticalStackLayout
				{
					Spacing = 2,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = r.Title, Style = Parts.Style("RowTitle") },
						new Label { Text = r.Description, Style = Parts.Style("Secondary") }
					}
				}.Column(1),
				new Label { Text = Icons.ChevronRight, Style = Parts.Style("Icon"), FontSize = 12, TextColor = ViewModels.Palette.Muted }.Column(2)
			}
		};

		row.OnTap(() => Shell.Current.GoToAsync($"{Route}?key={Uri.EscapeDataString(r.Key)}"));
		SemanticProperties.SetDescription(row, $"{r.Title}. {r.Description}");

		return row;
	}
}

/// <summary>Font Awesome glyphs for each report, matching the website's icons.</summary>
public static class ReportIcons
{
	public const string ChartColumn = "";
	public const string ChartPie = "";
	public const string Water = "";
	public const string Gauge = "";
	public const string FileCsv = "";
	public const string FilePdf = "";

	public static string For(string key) => key switch
	{
		"plan-vs-actual" => Icons.ListCheck,
		"income" => Icons.ArrowDown,
		"expenses" => Icons.ArrowUp,
		"income-vs-expenses" => ChartColumn,
		"spending-by-category" => ChartPie,
		"spending-by-group" => Icons.Layers,
		"income-by-source" => Icons.HandCoins,
		"spending-by-recipient" => Icons.Cart,
		"spending-by-member" => Icons.Users,
		"family-support-and-giving" => Icons.Gift,
		"habit-spending" => Icons.MugHot,
		"account-balances" => Icons.Bank,
		"cash-flow" => Water,
		"budget-performance" => Gauge,
		"savings" => "%",
		"savings-goals" => Icons.PiggyBank,
		"debt-summary" => Icons.Debts,
		"people" => Icons.Handshake,
		"projects" => ProjectsRoutes.Hammer,
		"investments" => HoldingsParts.ChartLine,
		"net-worth" => Icons.TrendUp,
		"financial-position" => "",
		"insights" => Icons.Lightbulb,
		"intent" => Icons.SignsPost,
		_ => Icons.Reports
	};
}
