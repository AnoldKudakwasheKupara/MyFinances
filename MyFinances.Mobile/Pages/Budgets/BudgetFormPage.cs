using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new budget or changes to one, with the website's fields. Without
/// a connection the change waits in the outbox and the budgets list
/// shows it as waiting to send.
/// </summary>
public sealed class BudgetFormPage : ContentPage, IQueryAttributable
{
	private static readonly BudgetPeriod[] PeriodChoices = Enum.GetValues<BudgetPeriod>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly Picker _category = new() { Title = "Choose an expense category" };
	private readonly Entry _name = new() { Placeholder = "Defaults to the category name", MaxLength = 80 };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _currency = PlanParts.CurrencyPicker();
	private readonly Picker _period = new() { Title = "Repeats" };
	private readonly DatePicker _start = new() { Format = "dd MMM yyyy" };
	private readonly CheckBox _hasEnd = new() { VerticalOptions = LayoutOptions.Center };
	private readonly DatePicker _end = new() { Format = "dd MMM yyyy" };
	private readonly Border _endBox;
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70, MaxLength = 500 };

	private readonly Label _categoryError = Parts.ErrorLabel();
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Create budget" };

	private List<CategoryResponse> _choices = [];
	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;

	public BudgetFormPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "New budget";

		foreach (var p in PeriodChoices)
			_period.Items.Add(p.Text());

		_period.SelectedIndex = 0;
		_start.Date = DateTime.Today.AddDays(1 - DateTime.Today.Day);
		_end.Date = DateTime.Today;
		_endBox = new Border { Style = Parts.Style("Field"), Content = _end, IsVisible = false };
		_hasEnd.CheckedChanged += (_, e) => _endBox.IsVisible = e.Value;

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 12,
				Children =
				{
					_notice,
					new Label
					{
						Text = "Spending in the category is counted against this amount every period. Spending in other currencies is converted at the rate of its own date.",
						Style = Parts.Style("Secondary")
					},
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Category", _category, error: _categoryError),
								Parts.Field("Budget name", _name),
								Parts.Field("Amount", _amount, error: _amountError),
								Parts.Field("Currency", _currency),
								Parts.Field("Repeats", _period),
								Parts.Field("Starts", _start, "Periods run from the first of this month."),
								new HorizontalStackLayout
								{
									Margin = new Thickness(0, 10, 0, 0),
									Children =
									{
										_hasEnd,
										new Label { Text = "Ends on a date", Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center }
									}
								},
								_endBox,
								Parts.Field("Notes", _notes)
							}
						}
					},
					new Grid
					{
						Margin = new Thickness(0, 8, 0, 0),
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _save.Column(1) }
					}
				}
			}
		};
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_query = new Dictionary<string, object>(query);
		query.Clear();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;

		var categories = (await _data.LoadAsync("categories", () => _api.GetAsync<List<CategoryResponse>>("categories"))).Value ?? [];
		int? categoryId = null;

		if (_query.TryGetValue("id", out var id))
		{
			_id = int.Parse(id.ToString()!);
			Title = "Edit budget";
			_save.Text = "Save changes";

			var loaded = await _data.LoadAsync(BudgetPage.CacheKey(_id.Value), () => _api.GetAsync<BudgetDetailResponse>($"budgets/{_id}"));

			if (loaded.Value is not { } detail)
			{
				_notice.Show(loaded.Problem ?? "This budget could not be loaded.", Icons.Warning);
				_save.IsEnabled = false;
				return;
			}

			var b = detail.Budget;
			categoryId = b.CategoryId;
			_name.Text = b.Name;
			_amount.Text = Parts.AmountText(b.Amount);
			_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, b.Currency);
			_period.SelectedIndex = Array.IndexOf(PeriodChoices, b.Period);
			_start.Date = b.StartDate.ToDateTime(TimeOnly.MinValue);
			_hasEnd.IsChecked = b.EndDate != null;
			_end.Date = (b.EndDate ?? PlanParts.Today).ToDateTime(TimeOnly.MinValue);
			_notes.Text = b.Notes;
		}
		else
		{
			if (_session.Me?.ReportingCurrency is { } currency)
				_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, currency);

			if (_query.TryGetValue("categoryId", out var c) && int.TryParse(c.ToString(), out var cid))
				categoryId = cid;
		}

		// Expense categories in use, and the budget's own even if switched off since.
		_choices = categories.Where(c => c.Kind == CategoryKind.Expense && (c.IsActive || c.Id == categoryId)).ToList();

		_category.Items.Clear();
		foreach (var c in _choices)
			_category.Items.Add(c.Name);

		_category.SelectedIndex = categoryId is { } picked ? _choices.FindIndex(c => c.Id == picked) : -1;

		if (_choices.Count == 0)
			_notice.Show("The expense categories show once there's a connection.", Icons.Warning);
	}

	private async Task SaveAsync()
	{
		var amount = 0m;

		_categoryError.Show(_category.SelectedIndex < 0 ? "Choose an expense category." : null);
		_amountError.Show(!Parts.TryAmount(_amount.Text, out amount) || amount < 0.01m || amount > 9_999_999_999_999m
			? "Enter an amount above zero."
			: null);

		if (_categoryError.IsVisible || _amountError.IsVisible)
			return;

		var category = _choices[_category.SelectedIndex];
		var request = new BudgetRequest
		{
			Name = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim(),
			CategoryId = category.Id,
			Period = PeriodChoices[Math.Max(0, _period.SelectedIndex)],
			Amount = amount,
			Currency = PlanParts.PickedCurrency(_currency),
			StartDate = DateOnly.FromDateTime(_start.Date ?? DateTime.Today),
			EndDate = _hasEnd.IsChecked ? DateOnly.FromDateTime(_end.Date ?? DateTime.Today) : null,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		var name = request.Name ?? category.Name;

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = _id == null
				? await _changes.SendAsync<BudgetDetailResponse>(HttpMethod.Post, "budgets", request, $"New budget: {name}", BudgetsPage.Group)
				: await _changes.SendAsync<BudgetDetailResponse>(HttpMethod.Put, $"budgets/{_id}", request, $"Changes to the {name} budget", BudgetsPage.Group);

			PlanParts.Saved(result.Queued, "Budget saved");

			if (_id == null && result.Value is { } created)
				await Shell.Current.GoToAsync($"../{PlanRoutes.Budget}?id={created.Budget.Id}");
			else
				await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_save.IsEnabled = true;
		}
	}
}
