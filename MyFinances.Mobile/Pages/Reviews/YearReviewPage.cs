using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The year-end review, as the website's Reports, Year-end review: totals
/// by source, group, category and recipient, giving per person per month,
/// where the money went, lines over plan and goals against their first
/// dates. The PDF has the same figures.
/// </summary>
public sealed class YearReviewPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly Button _pdf = new() { Text = "Download PDF", Style = Parts.Style("LightButton") };
	private int? _year;
	private YearReviewResponse? _review;

	public YearReviewPage(ApiClient api, DataStore data, SyncService sync)
	{
		_api = api;
		_data = data;

		Title = "Year-end review";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Your financial year in totals: where money came from and went, giving and family support per person, " +
			"debts, investments, projects and saving, the lines that went over plan and how goals moved. " +
			"Amounts in other currencies use the rate on each entry's date.");

		_pdf.Clicked += async (_, _) => await DownloadAsync();

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body }
		}, LoadAsync);
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("year", out var year) && int.TryParse(year?.ToString(), CultureInfo.InvariantCulture, out var y))
			_year = y;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_review == null)
			await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var path = _year is { } y ? $"reviews/year?year={y}" : "reviews/year";
		var loaded = await _data.LoadAsync(ReviewRoutes.YearKey(_year), () => _api.GetAsync<YearReviewResponse>(path));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } review)
			Draw(review);
	}

	private void Draw(YearReviewResponse r)
	{
		_review = r;
		_body.Children.Clear();
		var c = r.Currency;

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				Parts.SmallButton("‹ Earlier", () => GoAsync(r.Year - 1)),
				new Label
				{
					Text = PlanParts.Window(r.From, r.To),
					FontFamily = "MontserratBold",
					FontSize = 15,
					HorizontalTextAlignment = TextAlignment.Center,
					VerticalOptions = LayoutOptions.Center
				}.Column(1),
				Parts.SmallButton("Later ›", () => GoAsync(r.Year + 1)).Let(b => b.IsVisible = r.To < PlanParts.Today).Column(2)
			}
		});

		_body.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Came in", Amounts.Format(r.TotalIn, c), null, Palette.Income),
			PlanParts.Stat("Went out", Amounts.Format(r.TotalOut, c), null)));

		var w = r.Where;
		_body.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Debts repaid", Amounts.Format(w.Debts, c), null),
			PlanParts.Stat("Invested", Amounts.Format(w.Investments, c), null)));
		_body.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Projects", Amounts.Format(w.Projects, c), null),
			PlanParts.Stat("Saved", Amounts.Format(w.Saving, c), null, w.Saving < 0 ? Palette.Expense : null)));

		foreach (var section in r.Sections)
			_body.Children.Add(SectionCard(section));

		foreach (var note in r.Notes)
			_body.Children.Add(PlanParts.Muted(note));

		_body.Children.Add(_pdf);
		_body.Children.Add(PlanParts.Muted(Amounts.Text(r.Warning)));
	}

	private Task GoAsync(int year)
	{
		_year = year;
		_busy.IsVisible = true;
		_body.Children.Clear();
		return LoadAsync();
	}

	/// <summary>A section as a table: the first column wide, the rest narrow, scrolling sideways when it is wide.</summary>
	private static Border SectionCard(ReviewSection s)
	{
		var stack = new VerticalStackLayout { Spacing = 8, Children = { new Label { Text = s.Title, Style = Parts.Style("PanelTitle") } } };

		if (s.Rows.Count == 0)
		{
			stack.Children.Add(PlanParts.Muted("Nothing this year."));
		}
		else
		{
			var grid = new Grid { ColumnSpacing = 12, RowSpacing = 6 };

			for (var i = 0; i < s.Columns.Count; i++)
				grid.ColumnDefinitions.Add(new ColumnDefinition(i == 0 ? new GridLength(150) : GridLength.Auto));

			var row = 0;

			void Add(IReadOnlyList<string> texts, bool bold)
			{
				grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

				for (var i = 0; i < texts.Count && i < s.Columns.Count; i++)
				{
					var label = new Label
					{
						Text = texts[i],
						FontSize = 12.5,
						FontFamily = bold ? "MontserratBold" : null,
						HorizontalTextAlignment = s.Columns[i].Numeric ? TextAlignment.End : TextAlignment.Start
					};

					Grid.SetRow(label, row);
					Grid.SetColumn(label, i);
					grid.Children.Add(label);
				}

				row++;
			}

			Add(s.Columns.Select(col => col.Header).ToList(), true);

			foreach (var cells in s.Rows)
				Add(cells.Select(cell => cell.Text).ToList(), false);

			if (s.Totals is { } totals)
				Add(totals.Select(cell => cell.Text).ToList(), true);

			stack.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = grid });
		}

		foreach (var note in s.Notes)
			stack.Children.Add(PlanParts.Muted(note));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private async Task DownloadAsync()
	{
		if (_review == null)
			return;

		_pdf.IsEnabled = false;

		try
		{
			var file = await _api.DownloadAsync($"reviews/year/pdf?year={_review.Year}");
			var name = string.Join("_", file.FileName.Split(Path.GetInvalidFileNameChars()));
			var saved = Path.Combine(FileSystem.CacheDirectory, name);
			await File.WriteAllBytesAsync(saved, file.Bytes);

			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "Year-end review (PDF)",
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
			_pdf.IsEnabled = true;
		}
	}
}
