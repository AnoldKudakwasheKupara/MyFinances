using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One budget: how this period is going and how the last twelve went,
/// with its spending, edit and delete, as the website's budget page.
/// </summary>
public sealed class BudgetPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly Action _onSent;

	private int _id;

	public BudgetPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Budget";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddInfo(this, "How this budget's current period is going, and how each period before it went against the same amount. " +
			"Spending shows the expenses counted against it.");

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _body }
		}, LoadAsync);

		_onSent = PlanParts.OnMain(LoadAsync);
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		_sync.Sent += _onSent;
		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_sync.Sent -= _onSent;
	}

	public static string CacheKey(int id) => $"budget-{id}";

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(CacheKey(_id), () => _api.GetAsync<BudgetDetailResponse>($"budgets/{_id}"));
		var detail = loaded.Value;

		// Without a connection and no copy of this one, the list's copy gives this period.
		if (detail == null && await _data.CachedAsync<BudgetListResponse>(BudgetsPage.Group) is { } list &&
			list.Items.FirstOrDefault(i => i.Budget.Id == _id) is { } item)
		{
			detail = new BudgetDetailResponse(item.Budget, [item.Period]);
		}

		_notice.Show(loaded.Problem);

		if (detail != null)
			Draw(detail);
	}

	private void Draw(BudgetDetailResponse detail)
	{
		var b = detail.Budget;
		var format = _session.Me?.DateFormat;
		var current = detail.History.FirstOrDefault();

		Title = b.Name;
		_body.Children.Clear();

		// The name is the top bar's; what the budget is comes first here.
		_body.Children.Add(new Label
		{
			Text = $"{Amounts.Format(b.Amount, b.Currency)} {b.Period.Text().ToLowerInvariant()} for {b.CategoryName}, " +
				$"from {Display.Date(b.StartDate, format)}" + (b.EndDate is { } end ? $" to {Display.Date(end, format)}" : "") + ".",
			Style = Parts.Style("Secondary")
		});

		if (!string.IsNullOrWhiteSpace(b.Notes))
			_body.Children.Add(new Label { Text = b.Notes, Style = Parts.Style("Secondary") });

		if (current != null)
		{
			var daysLeft = current.To.DayNumber - PlanParts.Today.DayNumber;

			_body.Children.Add(PlanParts.Hero("This period", $"{current.Percent:0}% used",
				$"{Display.Date(current.From, format)} – {Display.Date(current.To, format)}"));

			_body.Children.Add(PlanParts.Pair(
				PlanParts.Stat("Spent", Amounts.Format(current.Spent, b.Currency), $"of {Amounts.Format(b.Amount, b.Currency)}"),
				PlanParts.Stat(current.Remaining >= 0 ? "Remaining" : "Over by",
					Amounts.Format(Math.Abs(current.Remaining), b.Currency),
					daysLeft >= 0 ? $"{daysLeft} day(s) to go" : "Period ended",
					current.Remaining < 0 ? ViewModels.Palette.Expense : null)));

			if (current.Unconverted > 0)
			{
				_body.Children.Add(PlanParts.Muted(
					$"{current.Unconverted} expense(s) in another currency have no rate and are not counted.",
					ViewModels.Palette.Warning));
			}
		}

		// What can be done with it.
		var spending = new Button { Text = "Spending", Style = Parts.Style("LightButton") };
		spending.Clicked += async (_, _) =>
		{
			var window = current == null ? "" : $"&from={current.From:yyyy-MM-dd}&to={current.To:yyyy-MM-dd}";
			await Shell.Current.GoToAsync($"//transactions?type={TransactionType.Expense}&categoryId={b.CategoryId}{window}");
		};

		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{PlanRoutes.BudgetForm}?id={b.Id}");

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = ViewModels.Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(b);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 8,
			Children = { spending, edit.Column(1), delete.Column(2) }
		});

		_body.Children.Add(History(b, detail.History));
	}

	private static Border History(BudgetResponse b, IReadOnlyList<BudgetPeriodResponse> history)
	{
		var rows = new VerticalStackLayout();

		rows.Children.Add(new Grid
		{
			Padding = new Thickness(16, 14, 16, 6),
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				new Label { Text = "Period by period", Style = Parts.Style("PanelTitle") },
				new Label { Text = "Budget line at 100%", Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center }.Column(1)
			}
		});

		if (history.Count == 0)
		{
			rows.Children.Add(new Label
			{
				Text = "This budget has not started yet",
				Style = Parts.Style("Secondary"),
				Margin = new Thickness(16, 4, 16, 16)
			});
		}

		foreach (var h in history)
		{
			var tone = PlanParts.Tone(h.State);

			rows.Children.Add(new Grid
			{
				Padding = new Thickness(16, 10),
				ColumnDefinitions = { new(new GridLength(120)), new(GridLength.Star) },
				ColumnSpacing = 12,
				Children =
				{
					new VerticalStackLayout
					{
						Spacing = 2,
						Children =
						{
							new Label { Text = h.From.ToString(b.Period == BudgetPeriod.Monthly ? "MMMM yyyy" : "MMM yyyy"), Style = Parts.Style("RowTitle") },
							PlanParts.Detail($"{h.Percent:0}% · {Amounts.Format(h.Spent, b.Currency)}")
						}
					},
					PlanParts.Meter(h.Percent, tone).Column(1)
				}
			});
		}

		return new Border { Style = Parts.Style("Card"), Padding = new Thickness(0, 0, 0, 8), Content = rows };
	}

	private async Task DeleteAsync(BudgetResponse b)
	{
		if (!await DisplayAlertAsync($"Delete the {b.Name} budget?", "Your transactions stay as they are.", "Delete", "Cancel"))
			return;

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"budgets/{b.Id}", null, $"Deleting the {b.Name} budget", BudgetsPage.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
