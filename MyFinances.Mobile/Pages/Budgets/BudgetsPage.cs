using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The budgets running in a month, each with what has been spent in
/// its current period, as the website's budgets page. Opens offline
/// from the last copy.
/// </summary>
public sealed class BudgetsPage : ContentPage
{
	public const string Group = "budgets";

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Label _month = new() { FontFamily = "MontserratBold", FontSize = 15, VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center };
	private readonly Button _thisMonth;
	private readonly CheckBox _ended = new() { VerticalOptions = LayoutOptions.Center };
	private readonly HorizontalStackLayout _pills = new() { Spacing = 6 };
	private readonly Grid _controls;
	private readonly VerticalStackLayout _list = new() { Spacing = 12 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();

	private DateOnly _shown = MonthStart(PlanParts.Today);
	private bool _drawn;
	private readonly Action _onSent;
	private readonly Action _onChanged;

	public BudgetsPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Budgets";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Limits on what you spend by category, counted afresh each period. " +
			"A budget turns amber as it nears its limit and red once it goes over; you set those points in Settings.");

		var previous = new Button { Text = "", FontFamily = "FA", Style = Parts.Style("LightButton"), WidthRequest = 48, Padding = 0 };
		previous.Clicked += async (_, _) => { _shown = _shown.AddMonths(-1); await LoadAsync(); };
		SemanticProperties.SetDescription(previous, "Previous month");

		var next = new Button { Text = "", FontFamily = "FA", Style = Parts.Style("LightButton"), WidthRequest = 48, Padding = 0 };
		next.Clicked += async (_, _) => { _shown = _shown.AddMonths(1); await LoadAsync(); };
		SemanticProperties.SetDescription(next, "Next month");

		_thisMonth = Parts.SmallButton("This month", async () => { _shown = MonthStart(PlanParts.Today); await LoadAsync(); });
		_thisMonth.MinimumHeightRequest = 48;
		_ended.CheckedChanged += async (_, _) => await LoadAsync();

		// The words tick the box too, so the target is more than the box.
		var endedLabel = new Label { Text = "Show ended budgets", Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center, MinimumHeightRequest = 48, VerticalTextAlignment = TextAlignment.Center };
		endedLabel.OnTap(() =>
		{
			_ended.IsChecked = !_ended.IsChecked;
			return Task.CompletedTask;
		});

		_controls = new Grid
		{
			RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			RowSpacing = 6,
			Children =
			{
				previous,
				_month.Column(1),
				next.Column(2),
				new HorizontalStackLayout
				{
					Spacing = 2,
					Children =
					{
						_ended,
						endedLabel,
						_thisMonth
					}
				}.Row(1).SpanColumns(3)
			}
		};

		var content = new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children =
			{
				HoldingsParts.Alert("Your monthly plan now shows what's left to spend and what you can save. Budgets keep working here as your budget history.",
					warning: false, action: () => Shell.Current.GoToAsync(MonthPlanRoutes.Month), actionText: "Open my plan"),
				_notice,
				_waiting,
				_controls,
				_pills,
				_busy,
				_list
			}
		};

		Content = Kit.WithFab(PlanParts.Refresher(content, async () =>
		{
			_sync.Kick();
			await LoadAsync();
		}), () => Shell.Current.GoToAsync(PlanRoutes.BudgetForm), "New budget");

		_onSent = PlanParts.OnMain(LoadAsync);
		_onChanged = PlanParts.OnMain(() => _changes.ShowWaitingAsync(_waiting, Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_waiting, Group);

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<BudgetListResponse>(CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			_month.Text = $"{_shown:MMMM yyyy}";
			_thisMonth.IsVisible = _shown != MonthStart(PlanParts.Today);
			Draw(cached);
		}

		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_sync.Sent -= _onSent;
		_sync.Changed -= _onChanged;
	}

	private static DateOnly MonthStart(DateOnly day) => new(day.Year, day.Month, 1);

	/// <summary>This month's running budgets are the copy kept for offline use; other views are kept apart.</summary>
	private string CacheKey =>
		_shown == MonthStart(PlanParts.Today) && !_ended.IsChecked
			? Group
			: $"{Group}-{_shown:yyyy-MM}{(_ended.IsChecked ? "-all" : "")}";

	private async Task LoadAsync()
	{
		var month = _shown;
		var path = $"budgets?month={month:yyyy-MM}" + (_ended.IsChecked ? "&includeEnded=true" : "");

		var loaded = await _data.LoadAsync(CacheKey, () => _api.GetAsync<BudgetListResponse>(path));

		if (month != _shown)
			return;

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		_month.Text = $"{month:MMMM yyyy}";
		_thisMonth.IsVisible = month != MonthStart(PlanParts.Today);

		if (loaded.Value is { } list)
			Draw(list);
	}

	private void Draw(BudgetListResponse list)
	{
		_drawn = true;
		_list.Children.Clear();
		_pills.Children.Clear();
		_controls.IsVisible = list.AnyBudgets;

		if (!list.AnyBudgets)
		{
			var create = new Button { Text = "New budget" };
			create.Clicked += async (_, _) => await Shell.Current.GoToAsync(PlanRoutes.BudgetForm);

			_list.Children.Add(PlanParts.Empty(Icons.Budgets, "Set your first budget",
				"Pick a category such as groceries or transport and how much you mean to spend on it each month.", create));
			return;
		}

		var over = list.Items.Count(b => b.Period.State == BudgetState.Over);
		var warning = list.Items.Count(b => b.Period.State == BudgetState.Warning);

		if (over > 0)
			_pills.Children.Add(Parts.Pill($"{over} over", ViewModels.Palette.Expense, ("#FDECEC", "#3A1E1E")));

		if (warning > 0)
			_pills.Children.Add(Parts.Pill($"{warning} near the limit", ViewModels.Palette.Warning, ("#FFF5E6", "#2E2414")));

		if (list.Items.Count == 0)
		{
			_list.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Content = new Label
				{
					Text = $"No budgets were running in {list.Month:MMMM yyyy}",
					Style = Parts.Style("Secondary"),
					HorizontalTextAlignment = TextAlignment.Center
				}
			});
			return;
		}

		foreach (var item in list.Items)
			_list.Children.Add(Card(item));
	}

	private static Border Card(BudgetStatusResponse s)
	{
		var b = s.Budget;
		var p = s.Period;
		var tone = PlanParts.Tone(p.State);

		var body = new VerticalStackLayout
		{
			Spacing = 10,
			Children =
			{
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 12,
					Children =
					{
						Parts.IconTile(Icons.Budgets, tone),
						new VerticalStackLayout
						{
							Spacing = 2,
							VerticalOptions = LayoutOptions.Center,
							Children =
							{
								new Label { Text = b.Name, Style = Parts.Style("RowTitle") },
								new Label
								{
									Text = $"{b.Period.Text()} · {PlanParts.Window(p.From, p.To)}" + (s.Running ? "" : " · ended"),
									Style = Parts.Style("Muted")
								}
							}
						}.Column(1),
						new Label { Text = $"{p.Percent:0}%", FontFamily = "MontserratBold", FontSize = 15, VerticalOptions = LayoutOptions.Center }.Column(2)
					}
				},
				PlanParts.Meter(p.Percent, tone),
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					Children =
					{
						new Label { Text = $"{Amounts.Format(p.Spent, b.Currency)} of {Amounts.Format(b.Amount, b.Currency)}", Style = Parts.Style("Secondary") },
						PlanParts.Detail(
							p.Remaining >= 0 ? $"{Amounts.Format(p.Remaining, b.Currency)} left" : $"Over by {Amounts.Format(-p.Remaining, b.Currency)}",
							p.Remaining < 0 ? ViewModels.Palette.Expense : null).Column(1)
					}
				}
			}
		};

		if (p.Unconverted > 0)
		{
			body.Children.Add(new Label
			{
				Text = $"{p.Unconverted} expense(s) in another currency have no rate and are not counted.",
				Style = Parts.Style("Secondary"),
				TextColor = ViewModels.Palette.Warning
			});
		}

		return new Border { Style = Parts.Style("Card"), Opacity = s.Running ? 1 : 0.7, Content = body }
			.OnTap(() => Shell.Current.GoToAsync($"{PlanRoutes.Budget}?id={b.Id}"));
	}
}
