using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One imported row: correct the date, description, amount, money in or
/// out, account, category or who, or skip it. A change to who or the
/// category is remembered for the next import unless switched off.
/// </summary>
public sealed class ImportRowPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;

	private readonly Notice _notice = new();
	private readonly Label _raw = new() { Style = Parts.Style("Muted"), FontFamily = "monospace", FontSize = 12 };
	private readonly DatePicker _date = new() { Format = "dd MMM yyyy" };
	private readonly Entry _description = new() { Placeholder = "What it was" };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _type = new() { Title = "Money out or in", ItemsSource = new List<string> { "Money out", "Money in" } };
	private readonly Picker _account = new() { Title = "Account" };
	private readonly Picker _category = new() { Title = "Category" };
	private readonly Entry _payer = new() { Placeholder = "Who it was paid to or from" };
	private readonly Switch _learn = new() { IsToggled = true };
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Save" };
	private readonly Button _skip = new() { Text = "Skip this row", Style = Parts.Style("LightButton") };

	private int _batch;
	private int _rowId;
	private bool _started;
	private ImportRowResponse? _row;
	private List<AccountResponse> _accounts = [];
	private List<CategoryResponse> _allCategories = [];
	private List<CategoryResponse> _categories = [];

	public ImportRowPage(ApiClient api, DataStore data)
	{
		_api = api;
		_data = data;

		Title = "Imported row";

		_type.SelectedIndexChanged += (_, _) => FillCategories(SelectedCategoryId);
		_save.Clicked += async (_, _) => await SaveAsync(skip: null);
		_skip.Clicked += async (_, _) => await SaveAsync(skip: _row?.Status != ImportRowStatus.Skipped);

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 12,
				Children =
				{
					_notice,
					new Border { Style = Parts.Style("Card"), Content = new VerticalStackLayout { Spacing = 4, Children = { new Label { Text = "As read", Style = Parts.Style("FieldLabel") }, _raw } } },
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Date", _date),
								Parts.Field("Description", _description),
								Parts.Field("Amount", _amount, error: _amountError),
								Parts.Field("Money out or in", _type),
								Parts.Field("Account", _account),
								Parts.Field("Category", _category),
								Parts.Field("Who", _payer, hint: "A new name is added to your people and places.")
							}
						}
					},
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
						ColumnSpacing = 12,
						Children =
						{
							new VerticalStackLayout
							{
								Spacing = 2,
								Children =
								{
									new Label { Text = "Remember for next time", Style = Parts.Style("RowTitle") },
									PlanParts.Muted("Rows with this description get the same who and category.")
								}
							},
							_learn.Column(1)
						}
					},
					_save,
					_skip
				}
			}
		};
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_batch = int.Parse(query["batch"].ToString()!);
		_rowId = int.Parse(query["row"].ToString()!);
	}

	private int? SelectedCategoryId =>
		_category.SelectedIndex > 0 && _category.SelectedIndex - 1 < _categories.Count ? _categories[_category.SelectedIndex - 1].Id : null;

	private TransactionType SelectedType => _type.SelectedIndex == 1 ? TransactionType.Income : TransactionType.Expense;

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;
		_accounts = ((await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? []).Where(a => !a.IsArchived).ToList();
		_allCategories = ((await _data.LoadAsync("categories", _api.CategoriesAsync)).Value ?? []).Where(c => c.IsActive).ToList();

		var details = (await _data.LoadAsync(ImportRoutes.CacheKeyOf(_batch), () => _api.ImportAsync(_batch))).Value;
		_row = details?.Rows.FirstOrDefault(r => r.Id == _rowId);

		if (_row is not { } r)
		{
			_notice.Show("This row could not be found. It may have been posted or discarded.", Icons.Warning);
			_save.IsEnabled = _skip.IsEnabled = false;
			return;
		}

		_raw.Text = r.Raw;
		_date.Date = (r.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
		_description.Text = r.Description;
		_amount.Text = r.Amount is { } a ? Parts.AmountText(a) : null;
		_type.SelectedIndex = r.Type == TransactionType.Income ? 1 : 0;
		_payer.Text = r.CounterpartyName;
		_skip.Text = r.Status == ImportRowStatus.Skipped ? "Bring this row back" : "Skip this row";

		foreach (var acc in _accounts)
			_account.Items.Add($"{acc.Name} · {acc.Currency}");
		_account.SelectedIndex = _accounts.FindIndex(x => x.Id == r.AccountId);

		FillCategories(r.CategoryId);

		if (r.Problem != null)
			_notice.Show(r.Problem, Icons.Warning);
		else if (r.DuplicateText != null)
			_notice.Show(r.DuplicateText, Icons.Warning);
	}

	private void FillCategories(int? keep)
	{
		var kind = SelectedType == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;
		_categories = _allCategories.Where(c => c.Kind == kind).OrderBy(c => c.Name).ToList();

		_category.Items.Clear();
		_category.Items.Add("No category");
		foreach (var c in _categories)
			_category.Items.Add(c.Name);

		var index = keep is { } id ? _categories.FindIndex(c => c.Id == id) : -1;
		_category.SelectedIndex = index + 1;
	}

	private async Task SaveAsync(bool? skip)
	{
		if (_row is not { } r)
			return;

		var request = new ImportRowRequest { Learn = _learn.IsToggled, Skip = skip };

		if (skip != true)
		{
			_amountError.Show(!Parts.TryAmount(_amount.Text, out var amount) || amount <= 0 ? "Enter an amount above zero." : null);

			if (_amountError.IsVisible)
				return;

			var payer = string.IsNullOrWhiteSpace(_payer.Text) ? null : _payer.Text.Trim();

			request.Date = DateOnly.FromDateTime(_date.Date ?? DateTime.Today);
			request.Description = _description.Text?.Trim();
			request.Amount = amount;
			request.Type = SelectedType;
			request.AccountId = _account.SelectedIndex >= 0 ? _accounts[_account.SelectedIndex].Id : null;
			request.CategoryId = SelectedCategoryId ?? 0;

			if (payer == null)
				request.CounterpartyId = 0;
			else if (!string.Equals(payer, r.CounterpartyName, StringComparison.OrdinalIgnoreCase))
				request.Counterparty = payer;
		}

		_save.IsEnabled = _skip.IsEnabled = false;
		_notice.Hide();

		try
		{
			await _api.EditImportRowAsync(_batch, r.Id, request);
			Feedback.Done(skip == true ? "Row skipped" : skip == false ? "Row brought back" : "Row saved");
			await Shell.Current.GoToAsync("..");
		}
		catch (OfflineException)
		{
			// What was typed stays.
			_notice.Show("Changing an imported row needs a connection. Your changes are still here; save again when you're online.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_save.IsEnabled = _skip.IsEnabled = true;
		}
	}
}
