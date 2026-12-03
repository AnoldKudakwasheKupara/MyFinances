using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new bill, or changes to one, with the website's fields. After
/// each payment the bill moves on by its repeat.
/// </summary>
public sealed class BillFormPage : ContentPage, IQueryAttributable
{
	private static readonly BillType[] Types = Enum.GetValues<BillType>();
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();
	private static readonly Frequency[] Frequencies = Enum.GetValues<Frequency>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Entry _name = new() { Placeholder = "e.g. ZESA prepaid, Netflix, Rent" };
	private readonly Picker _type = new() { Title = "Kind of bill" };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _currency = new() { Title = "Currency" };
	private readonly Picker _category = new() { Title = "Choose a category" };
	private readonly Picker _frequency = new() { Title = "Repeats" };
	private readonly DatePicker _nextDue = new() { Format = "dd MMM yyyy" };
	private readonly Entry _reminder = new() { Keyboard = Keyboard.Numeric, Text = "3" };
	private readonly Picker _account = new() { Title = "Usually paid from" };
	private readonly Switch _active = new() { IsToggled = true, HorizontalOptions = LayoutOptions.Start };
	private readonly Editor _notes = new() { Placeholder = "Account number, meter number, how to pay", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70 };

	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Label _categoryError = Parts.ErrorLabel();
	private readonly Label _reminderError = Parts.ErrorLabel();

	private readonly VerticalStackLayout _activeField;
	private readonly Button _save = new() { Text = "Add bill" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;
	private List<AccountResponse> _accounts = [];
	private List<CategoryResponse> _categories = [];
	private List<AccountResponse> _accountChoices = [];
	private List<CategoryResponse> _categoryChoices = [];

	public BillFormPage(ApiClient api, DataStore data, Session session, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_changes = changes;

		Title = "Add bill";

		foreach (var t in Types)
			_type.Items.Add(BillWords.Type(t));

		foreach (var c in Currencies)
			_currency.Items.Add(c.ToString());

		foreach (var f in Frequencies)
			_frequency.Items.Add(f.ToString());

		_type.SelectedIndex = Array.IndexOf(Types, BillType.Utilities);
		_currency.SelectedIndex = Math.Max(0, Array.IndexOf(Currencies, _session.Me?.ReportingCurrency ?? Currency.USD));
		_frequency.SelectedIndex = Array.IndexOf(Frequencies, Frequency.Monthly);
		_nextDue.Date = DateTime.Today;

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		_activeField = new VerticalStackLayout
		{
			IsVisible = false,
			Children =
			{
				new Label { Text = "Active", Style = Parts.Style("FieldLabel") },
				_active,
				new Label { Text = "Pause a bill to stop its reminders and keep its history.", Style = Parts.Style("Muted") }
			}
		};

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 12,
				Children =
				{
					_notice,
					new Label { Text = "Set the next due date; after each payment the bill moves on by its repeat.", Style = Parts.Style("Secondary") },
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Bill", _name, error: _nameError),
								Parts.Field("Kind of bill", _type),
								Parts.Field("Amount", _amount, error: _amountError),
								Parts.Field("Currency", _currency),
								Parts.Field("Category", _category, error: _categoryError),
								Parts.Field("Repeats", _frequency),
								Parts.Field("Next due", _nextDue),
								Parts.Field("Remind me (days before)", _reminder, "0 for no reminder.", _reminderError),
								Parts.Field("Usually paid from", _account),
								_activeField,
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

	/// <summary>Kept for when the page opens: the choices have to be loaded first.</summary>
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

		_accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? [];
		_categories = (await _data.LoadAsync("categories", _api.CategoriesAsync)).Value ?? [];

		if (_query.TryGetValue("id", out var id))
		{
			await LoadAsync(int.Parse(id.ToString()!));
			return;
		}

		FillChoices(null, _session.Me?.DefaultAccountId);
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		Title = "Edit bill";
		_save.Text = "Save changes";
		_activeField.IsVisible = true;

		BillResponse? b;

		try
		{
			b = (await _api.GetAsync<BillDetailsResponse>($"bills/{id}")).Bill;
		}
		catch (OfflineException)
		{
			b = (await _data.CachedAsync<BillDetailsResponse>(BillRoutes.CacheKeyOf(id)))?.Bill
				?? (await _data.CachedAsync<List<BillResponse>>(BillRoutes.CacheKey))?.FirstOrDefault(x => x.Id == id);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			_save.IsEnabled = false;
			return;
		}

		if (b == null)
		{
			_notice.Show("This bill can be changed once there's a connection.");
			_save.IsEnabled = false;
			return;
		}

		_name.Text = b.Name;
		_type.SelectedIndex = Array.IndexOf(Types, b.Type);
		_amount.Text = Parts.AmountText(b.Amount);
		_currency.SelectedIndex = Array.IndexOf(Currencies, b.Currency);
		_frequency.SelectedIndex = Array.IndexOf(Frequencies, b.Frequency);
		_nextDue.Date = b.NextDueDate.ToDateTime(TimeOnly.MinValue);
		_reminder.Text = b.ReminderDays.ToString();
		_active.IsToggled = b.IsActive;
		_notes.Text = b.Notes;

		FillChoices(b.CategoryId, b.AccountId);
	}

	/// <summary>
	/// Expense categories in use, and active accounts, keeping the ones
	/// this bill already uses even if switched off or archived since.
	/// </summary>
	private void FillChoices(int? categoryId, int? accountId)
	{
		_categoryChoices = _categories
			.Where(c => c.Kind == CategoryKind.Expense && (c.IsActive || c.Id == categoryId))
			.ToList();

		_category.Items.Clear();
		foreach (var c in _categoryChoices)
			_category.Items.Add(c.Name);

		_category.SelectedIndex = categoryId is { } cid ? _categoryChoices.FindIndex(c => c.Id == cid) : -1;

		_accountChoices = _accounts
			.Where(a => !a.IsArchived || a.Id == accountId)
			.OrderBy(a => a.Name)
			.ToList();

		_account.Items.Clear();
		_account.Items.Add("Not set");
		foreach (var a in _accountChoices)
			_account.Items.Add($"{a.Name} ({a.Currency})");

		_account.SelectedIndex = accountId is { } aid ? _accountChoices.FindIndex(a => a.Id == aid) + 1 : 0;
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;
		var amount = 0m;

		_nameError.Show(name.Length == 0 ? "The Bill field is required."
			: name.Length > 80 ? "The Bill can be at most 80 characters." : null);

		_amountError.Show(!Parts.TryAmount(_amount.Text, out amount) || amount < 0.01m ? "Enter an amount above zero." : null);

		_categoryError.Show(_category.SelectedIndex < 0 ? "Pick an expense category for the bill." : null);

		var reminderOk = int.TryParse(_reminder.Text?.Trim(), out var reminder) && reminder is >= 0 and <= 60;
		_reminderError.Show(reminderOk ? null : "The field Remind me (days before) must be between 0 and 60.");

		if (_nameError.IsVisible || _amountError.IsVisible || _categoryError.IsVisible || _reminderError.IsVisible)
			return;

		var request = new BillRequest
		{
			Name = name,
			Type = Types[Math.Max(0, _type.SelectedIndex)],
			Amount = amount,
			Currency = Currencies[Math.Max(0, _currency.SelectedIndex)],
			CategoryId = _categoryChoices[_category.SelectedIndex].Id,
			AccountId = _account.SelectedIndex > 0 ? _accountChoices[_account.SelectedIndex - 1].Id : null,
			Frequency = Frequencies[Math.Max(0, _frequency.SelectedIndex)],
			NextDueDate = DateOnly.FromDateTime(_nextDue.Date ?? DateTime.Today),
			ReminderDays = reminder,
			IsActive = _id == null || _active.IsToggled,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			if (_id == null)
			{
				var result = await _changes.SendAsync<BillDetailsResponse>(HttpMethod.Post, "bills", request,
					$"New bill: {name}", BillRoutes.Group);

				PlanParts.Saved(result.Queued, "Bill saved");

				await Shell.Current.GoToAsync(result.Queued || result.Value == null
					? ".."
					: $"../{BillRoutes.Bill}?id={result.Value.Bill.Id}");
			}
			else
			{
				var result = await _changes.SendAsync<BillDetailsResponse>(HttpMethod.Put, $"bills/{_id}", request,
					$"Changes to {name}", BillRoutes.GroupOf(_id.Value));

				PlanParts.Saved(result.Queued, "Bill saved");

				await Shell.Current.GoToAsync("..");
			}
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
