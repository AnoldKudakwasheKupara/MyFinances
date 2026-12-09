using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Mobile.Controls;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One report, drawn from whatever the server's report holds: the dates
/// and quick choices the website offers, the totals as tiles, its chart,
/// the table as rows, the notes, and CSV/PDF downloads to share. Read
/// only, so offline it shows the last copy for the same dates.
/// </summary>
public sealed class ReportPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;

	private readonly Notice _notice = new();
	private readonly DatePicker _from = new() { Format = "dd MMM yyyy" };
	private readonly DatePicker _to = new() { Format = "dd MMM yyyy" };
	private readonly Label _toLabel = new() { Text = "To", Style = Parts.Style("FieldLabel") };
	private readonly VerticalStackLayout _fromField;
	private readonly FlexLayout _presets = new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
	private readonly Button _csv = new() { Text = "CSV" };
	private readonly Button _pdf = new() { Text = "PDF" };
	private readonly Grid _filters;
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly ActivityIndicator _busy = new() { IsRunning = true, Margin = new Thickness(0, 30) };
	private readonly RefreshView _refresher;

	private string _key = string.Empty;
	private ReportInfo? _info;
	private ReportResponse? _report;
	private bool _loaded;
	private bool _infoAdded;
	private GraphicsView? _chartView;

	public ReportPage(ApiClient api, DataStore data, SyncService sync)
	{
		_api = api;
		_data = data;
		_sync = sync;

		Title = "Report";

		_fromField = new VerticalStackLayout
		{
			Children =
			{
				new Label { Text = "From", Style = Parts.Style("FieldLabel") },
				new Border { Style = Parts.Style("Field"), Content = _from }
			}
		};

		var update = new Button { Text = "Update", VerticalOptions = LayoutOptions.End };
		update.Clicked += async (_, _) => await ChooseAsync(Day(_from.Date), Day(_to.Date));

		_filters = new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) },
			ColumnSpacing = 10,
			RowSpacing = 10,
			Children =
			{
				_fromField,
				new VerticalStackLayout
				{
					Children = { _toLabel, new Border { Style = Parts.Style("Field"), Content = _to } }
				}.Column(1),
				update.Row(1).ReportSpan(2),
				_presets.Row(2).ReportSpan(2)
			}
		};

		_csv.Style = _pdf.Style = Parts.Style("LightButton");
		_csv.Clicked += async (_, _) => await DownloadAsync("csv");
		_pdf.Clicked += async (_, _) => await DownloadAsync("pdf");
		SemanticProperties.SetDescription(_csv, "Download as CSV");
		SemanticProperties.SetDescription(_pdf, "Download as PDF");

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
						new Grid
						{
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
							ColumnSpacing = 8,
							Children = { _csv, _pdf.Column(1) }
						},
						new Border { Style = Parts.Style("Card"), Content = _filters },
						_busy,
						_body
					}
				}
			}
		};
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			await LoadAsync(_report?.From, _report?.To);
			_refresher.IsRefreshing = false;
		};

		Content = _refresher;

		// The chart picks its colours when drawn, so draw again in the other theme.
		if (Application.Current != null)
			Application.Current.RequestedThemeChanged += (_, _) => _chartView?.Invalidate();

		// New records change the figures, so a sent change reloads the same dates.
		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(() =>
		{
			if (_loaded)
				_ = LoadAsync(_report?.From, _report?.To);
		});
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("key", out var key))
			_key = Uri.UnescapeDataString(key.ToString() ?? string.Empty);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_loaded)
			return;

		_loaded = true;

		// The list's copy gives the title straight away, even offline.
		_info = (await _data.CachedAsync<List<ReportInfo>>("reports"))?.FirstOrDefault(r => r.Key == _key);
		ShowInfo();

		await LoadAsync(null, null);
	}

	private async Task ChooseAsync(DateOnly from, DateOnly to)
	{
		_busy.IsVisible = true;
		await LoadAsync(from, to);
	}

	private async Task LoadAsync(DateOnly? from, DateOnly? to)
	{
		var query = new List<string>();

		if (from != null && _info?.UsesRange != false)
			query.Add($"from={Iso(from.Value)}");

		if (to != null)
			query.Add($"to={Iso(to.Value)}");

		// Without dates the server picks the financial year to date; that copy has a key of its own.
		var cacheKey = $"report-{_key}" + (query.Count == 0 ? string.Empty : "-" + string.Join("-", query).Replace("from=", "").Replace("to=", ""));
		var path = $"reports/{Uri.EscapeDataString(_key)}" + (query.Count == 0 ? string.Empty : "?" + string.Join("&", query));

		var loaded = await _data.LoadAsync(cacheKey, () => _api.GetAsync<ReportResponse>(path));

		_busy.IsVisible = false;
		if (loaded.Value == null)
		{
			// Offline with no copy for these dates: keep what is on screen and say so.
			_notice.Show(_report != null && loaded.Problem != null
				? $"{loaded.Problem} These dates haven't been opened before; the figures below are for {_report.Period}."
				: loaded.Problem);

			if (_report != null)
				Draw(_report);

			return;
		}

		_notice.Show(loaded.Problem);

		_report = loaded.Value;
		_info = _report.Report;
		ShowInfo();
		Draw(_report);
	}

	private void ShowInfo()
	{
		if (_info == null)
			return;

		Title = _info.Title;

		// What the report is, behind the ⓘ; added once the first time it is known.
		if (!_infoAdded)
		{
			_infoAdded = true;
			Kit.AddInfo(this, _info.Description + " The CSV and PDF hold exactly the figures shown for the dates chosen.");
		}

		_fromField.IsVisible = _info.UsesRange;
		_presets.IsVisible = _info.UsesRange;
		_toLabel.Text = _info.UsesRange ? "To" : "As of";
	}

	// ---------- Drawing ----------

	private void Draw(ReportResponse r)
	{
		_from.Date = r.From.ToDateTime(TimeOnly.MinValue);
		_to.Date = r.To.ToDateTime(TimeOnly.MinValue);

		DrawPresets(r);

		_body.Children.Clear();

		if (r.Figures.Count > 0 && r.Rows.Count > 0)
			_body.Children.Add(Figures(r.Figures));

		if (r.Chart != null && r.Rows.Count > 0 && Chart(r.Chart) is { } chart)
			_body.Children.Add(chart);

		_body.Children.Add(Table(r));
	}

	private void DrawPresets(ReportResponse r)
	{
		_presets.Children.Clear();

		foreach (var p in r.Presets)
		{
			var active = p.From == r.From && p.To == r.To;

			var button = new Button
			{
				Text = p.Label,
				Style = Parts.Style(active ? "PrimaryButton" : "LightButton"),
				FontSize = 12,
				Padding = new Thickness(12, 6),
				MinimumHeightRequest = 48,
				Margin = new Thickness(0, 0, 6, 6)
			};

			button.Clicked += async (_, _) => await ChooseAsync(p.From, p.To);
			_presets.Children.Add(button);
		}
	}

	/// <summary>The totals, two to a row, as tiles.</summary>
	private static Grid Figures(IReadOnlyList<ReportFigure> figures)
	{
		var grid = new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 10,
			RowSpacing = 10
		};

		for (var i = 0; i < figures.Count; i++)
		{
			if (i % 2 == 0)
				grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

			var f = figures[i];
			var value = new Label { Text = f.Text, FontFamily = "MontserratBold", FontSize = 17, LineBreakMode = LineBreakMode.TailTruncation };

			if (f.Value < 0)
				value.TextColor = Palette.Expense;
			else
				value.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#1E293B"), Color.FromArgb("#E4E7E9"));

			grid.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Padding = new Thickness(14, 12),
				Content = new VerticalStackLayout
				{
					Spacing = 4,
					Children =
					{
						new Label { Text = f.Label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10, LineBreakMode = LineBreakMode.TailTruncation },
						value
					}
				}
			}.Row(i / 2).Column(i % 2));
		}

		return grid;
	}

	private Border? Chart(ReportChartResponse c)
	{
		var view = new GraphicsView { HeightRequest = 210 };
		var legend = new VerticalStackLayout { Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };

		if (c.Kind == "flows" && c.Series.Count >= 2)
		{
			var income = c.Series[0].Values;
			var expenses = c.Series[1].Values;

			view.Drawable = new FlowsChart
			{
				Currency = c.Currency,
				Points = c.Labels
					.Select((label, i) => new SeriesPointResponse(label, default, default,
						i < income.Count ? income[i] : 0, i < expenses.Count ? expenses[i] : 0))
					.ToList()
			};

			legend = new VerticalStackLayout
			{
				Margin = new Thickness(0, 10, 0, 0),
				Children =
				{
					new HorizontalStackLayout
					{
						Spacing = 16,
						HorizontalOptions = LayoutOptions.Center,
						Children = { Key(Palette.ChartIncome, c.Series[0].Name), Key(Palette.ChartExpense, c.Series[1].Name) }
					}
				}
			};
		}
		else if (c.Kind == "share" && c.Series.Count > 0)
		{
			view.Drawable = new ReportChart { Chart = c };
			view.HeightRequest = 190;

			var values = c.Series[0].Values;
			var total = values.Where(v => v > 0).Sum();
			var colors = Palette.Series;

			for (var i = 0; i < c.Labels.Count && i < values.Count; i++)
			{
				legend.Children.Add(new Grid
				{
					ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 8,
					Children =
					{
						new BoxView { WidthRequest = 10, HeightRequest = 10, CornerRadius = 3, Color = ReportChart.Colour(colors, i, values.Count), VerticalOptions = LayoutOptions.Center },
						new Label { Text = c.Labels[i], Style = Parts.Style("Secondary"), LineBreakMode = LineBreakMode.TailTruncation }.Column(1),
						new Label
						{
							Text = $"{Amounts.Format(values[i], c.Currency)}" + (total > 0 ? $" · {values[i] / total * 100:0.#}%" : ""),
							Style = Parts.Style("Muted"),
							VerticalOptions = LayoutOptions.Center
						}.Column(2)
					}
				});
			}
		}
		else if (c.Kind == "line" && c.Series.Count > 0)
		{
			view.Drawable = new ReportChart { Chart = c };
			legend.Children.Add(new HorizontalStackLayout
			{
				HorizontalOptions = LayoutOptions.Center,
				Children = { Key(Palette.Bright, c.Series[0].Name) }
			});
		}
		else
		{
			return null;
		}

		SemanticProperties.SetDescription(view, $"{_info?.Title} chart; the same figures are in the table below");

		_chartView = view;

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout { Children = { view, legend } }
		};
	}

	private static HorizontalStackLayout Key(Color color, string text) => new()
	{
		Spacing = 6,
		Children =
		{
			new BoxView { WidthRequest = 10, HeightRequest = 10, CornerRadius = 3, Color = color, VerticalOptions = LayoutOptions.Center },
			new Label { Text = text, Style = Parts.Style("Muted") }
		}
	};

	/// <summary>
	/// The website's table, one row to a block: the first column as the
	/// title, other words under it, and each amount on a line of its own.
	/// </summary>
	private View Table(ReportResponse r)
	{
		var card = new VerticalStackLayout();

		card.Children.Add(new VerticalStackLayout
		{
			Padding = new Thickness(16, 14, 16, 10),
			Spacing = 2,
			Children =
			{
				new Label { Text = r.Period, Style = Parts.Style("PanelTitle") },
				new Label { Text = $"Amounts in {r.Currency} unless a currency is shown", Style = Parts.Style("Muted") }
			}
		});

		if (r.Rows.Count == 0)
		{
			card.Children.Add(new VerticalStackLayout
			{
				Padding = new Thickness(16, 20, 16, 24),
				Spacing = 8,
				Children =
				{
					Parts.IconTile(ReportIcons.For(r.Report.Key), size: 48, radius: 24).ReportCenter(),
					new Label { Text = "Nothing to report for these dates", Style = Parts.Style("RowTitle"), HorizontalTextAlignment = TextAlignment.Center },
					new Label { Text = "Try a wider range, or add the records this report is built from.", Style = Parts.Style("Secondary"), HorizontalTextAlignment = TextAlignment.Center }
				}
			});
		}
		else
		{
			for (var i = 0; i < r.Rows.Count; i++)
			{
				var style = r.RowStyles is { } styles && i < styles.Count ? styles[i] : "Line";
				card.Children.Add(new BoxView { Style = Parts.Style("Rule") });

				// A statement's group header (Assets, Current assets): small muted capitals, as on the website.
				if (style == "Heading")
				{
					card.Children.Add(new Label
					{
						Text = (r.Rows[i].Count > 0 ? r.Rows[i][0].Text : string.Empty).ToUpperInvariant(),
						Style = Parts.Style("Muted"),
						FontFamily = "MontserratBold",
						FontSize = 11,
						CharacterSpacing = 1,
						Padding = new Thickness(16, 10, 16, 6)
					});
					continue;
				}

				card.Children.Add(Row(r.Columns, r.Rows[i], bold: style == "Subtotal"));
			}

			if (r.Totals != null)
			{
				card.Children.Add(new BoxView { Style = Parts.Style("Rule"), HeightRequest = 2 });
				card.Children.Add(Row(r.Columns, r.Totals, bold: true));
			}
		}

		if (r.Notes.Count > 0)
		{
			var notes = new VerticalStackLayout { Padding = new Thickness(16, 10, 16, 14), Spacing = 6 };

			foreach (var note in r.Notes)
			{
				notes.Children.Add(new Grid
				{
					ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
					ColumnSpacing = 8,
					Children =
					{
						new Label { Text = InfoIcon, Style = Parts.Style("Icon"), FontSize = 11, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 2, 0, 0) },
						new Label { Text = note, Style = Parts.Style("Secondary") }.Column(1)
					}
				});
			}

			card.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			card.Children.Add(notes);
		}

		return new Border { Style = Parts.Style("Card"), Padding = 0, Content = card };
	}

	private const string InfoIcon = "";

	private static View Row(IReadOnlyList<ReportColumnResponse> columns, IReadOnlyList<ReportCellResponse> cells, bool bold)
	{
		string Text(int i) => i < cells.Count ? cells[i].Text : string.Empty;

		var block = new VerticalStackLayout { Padding = new Thickness(16, 12), Spacing = 4 };

		var title = new Label { Text = Text(0), Style = Parts.Style("RowTitle"), LineBreakMode = LineBreakMode.WordWrap };
		if (bold)
			title.FontFamily = "MontserratBold";
		block.Children.Add(title);

		// Other words (type, currency, period, status) on one muted line.
		var words = Enumerable.Range(1, columns.Count - 1)
			.Where(i => !columns[i].Numeric && !string.IsNullOrWhiteSpace(Text(i)))
			.Select(i => Text(i))
			.ToList();

		if (words.Count > 0)
			block.Children.Add(new Label { Text = string.Join(" · ", words), Style = Parts.Style("Muted") });

		var numbers = Enumerable.Range(1, columns.Count - 1)
			.Where(i => columns[i].Numeric && !string.IsNullOrWhiteSpace(Text(i)))
			.ToList();

		foreach (var i in numbers)
		{
			var value = new Label
			{
				Text = Text(i),
				Style = Parts.Style("Amount"),
				FontSize = 13,
				FontFamily = bold ? "MontserratBold" : "MontserratSemiBold"
			};

			if (i < cells.Count && cells[i].Value < 0)
				value.TextColor = Palette.Expense;

			block.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					new Label { Text = columns[i].Header, Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center },
					value.Column(1)
				}
			});
		}

		return block;
	}

	// ---------- Downloads ----------

	private async Task DownloadAsync(string format)
	{
		if (_report == null)
		{
			await DisplayAlertAsync("Not downloaded", "The report hasn't loaded yet.", "OK");
			return;
		}

		_csv.IsEnabled = _pdf.IsEnabled = false;

		try
		{
			var path = $"reports/{Uri.EscapeDataString(_key)}/{format}?from={Iso(_report.From)}&to={Iso(_report.To)}";
			var file = await _api.DownloadAsync(path);

			var name = string.Join("_", file.FileName.Split(Path.GetInvalidFileNameChars()));
			var saved = Path.Combine(FileSystem.CacheDirectory, name);
			await File.WriteAllBytesAsync(saved, file.Bytes);

			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = $"{_report.Report.Title} ({format.ToUpperInvariant()})",
				File = new ShareFile(saved, file.ContentType)
			});
		}
		catch (OfflineException)
		{
			await DisplayAlertAsync("Not downloaded", "Downloads need a connection. Try again when you're back online.", "OK");
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not downloaded", ex.Message, "OK");
		}
		finally
		{
			_csv.IsEnabled = _pdf.IsEnabled = true;
		}
	}

	// ---------- Helpers ----------

	private static DateOnly Day(DateTime? date) => DateOnly.FromDateTime(date ?? DateTime.Today);

	private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

internal static class ReportLayout
{
	public static T ReportSpan<T>(this T view, int span) where T : BindableObject
	{
		Grid.SetColumnSpan(view, span);
		return view;
	}

	public static T ReportCenter<T>(this T view) where T : View
	{
		view.HorizontalOptions = LayoutOptions.Center;
		return view;
	}
}
