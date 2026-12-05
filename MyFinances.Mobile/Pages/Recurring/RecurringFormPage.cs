using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new regular entry, or changes to one: what it is, how much, from or
/// to which account, its category, who pays or is paid, who spends it,
/// its project, how often and the next date. It is never recorded on its
/// own: on its date it waits to be confirmed.
/// </summary>
public sealed class RecurringFormPage : ContentPage, IQueryAttributable
{
	private static readonly TransactionType[] Kinds = [TransactionType.Expense, TransactionType.Income, TransactionType.Transfer];
	private static readonly Frequency[] Frequencies = Enum.GetValues<Frequency>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Picker _type = new() { Title = "Kind" };
	private readonly Entry _name = new() { Placeholder = "e.g. Salary, Rent, Netflix, Support for Mum" };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _account = new() { Title = "Account" };
	private readonly Picker _toAccount = new() { Title = "To account" };
	private readonly Picker _category = new() { Title = "Category" };
	private readonly Entry _payer = new() { Placeholder = "Optional: employer, landlord, relative", MaxLength = Counterparties.MaxName };
	private readonly Picker _spender = new() { Title = "Spent by" };
	private readonly Picker _project = new() { Title = "Project" };
	private readonly Picker _frequency = new() { Title = "Repeats" };
	private readonly Entry _every = new() { Keyboard = Keyboard.Numeric, Text = "1" };
	private readonly DatePicker _next = new() { Format = "dd MMM yyyy" };
	private readonly Switch _hasEnd = new() { HorizontalOptions = LayoutOptions.Start };
	private readonly DatePicker _end = new() { Format = "dd MMM yyyy", IsVisible = false };
	private readonly Switch _active = new() { IsToggled = true, HorizontalOptions = LayoutOptions.Start };
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 60 };

	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Label _accountError = Parts.ErrorLabel();
	private readonly Label _categoryError = Parts.ErrorLabel();
	private readonly Label _everyError = Parts.ErrorLabel();

	private readonly VerticalStackLayout _toField;
	private readonly VerticalStackLayout _categoryField;
	private readonly VerticalStackLayout _payerField;
	private readonly VerticalStackLayout _spenderField;
	private readonly VerticalStackLayout _projectField;
	private readonly VerticalStackLayout _activeField;
	private readonly Button _save = new() { Text = "Add regular entry" };
	private readonly Button _delete = new() { Text = "Delete this regular entry", IsVisible = false };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;
	private List<AccountResponse> _accounts = [];
	private List<CategoryResponse> _categories = [];
	private List<MemberResponse> _members = [];
	private List<ProjectResponse> _projects = [];
	private List<CategoryResponse> _categoryChoices = [];
	private List<ProjectResponse> _projectChoices = [];

	public RecurringFormPage(ApiClient api, DataStore data, Session session, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_changes = changes;

		Title = "Add regular entry";

		foreach (var k in Kinds)
			_type.Items.Add(k == TransactionType.Expense ? "Money out" : k == TransactionType.Income ? "Money in" : "Transfer");

		foreach (var f in Frequencies)
			_frequency.Items.Add(f switch { Frequency.Weekly => "Weekly", Frequency.Quarterly => "Quarterly", Frequency.Yearly => "Yearly", _ => "Monthly" });

		_type.SelectedIndex = 0;
		_frequency.SelectedIndex = Array.IndexOf(Frequencies, Frequency.Monthly);
		_next.Date = DateTime.Today;
		_end.Date = DateTime.Today.AddYears(1);
		_type.SelectedIndexChanged += (_, _) => KindChanged(null, null);
		_hasEnd.Toggled += (_, e) => _end.IsVisible = e.Value;

		_toField = Parts.Field("To account", _toAccount);
		_categoryField = Parts.Field("Category", _category, error: _categoryError);
		_payerField = Parts.Field("Paid to / received from", _payer, "Found or added by name.");
		_spenderField = Parts.Field("Spent by (optional)", _spender);
		_projectField = Parts.Field("Project (optional)", _project);
		_activeField = new VerticalStackLayout
		{
			IsVisible = false,
			Children =
			{
				new Label { Text = "Active", Style = Parts.Style("FieldLabel") },
				_active,
				PlanParts.Muted("Pause it to stop it waiting for you, and keep what it recorded.")
			}
		};

		_save.Clicked += async (_, _) => await SaveAsync();
		_delete.Style = Parts.Style("LightButton");
		_delete.TextColor = Palette.Expense;
		_delete.Clicked += async (_, _) => await DeleteAsync();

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
					PlanParts.Detail(Capture.PendingHelp),
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Kind", _type),
								Parts.Field("Name", _name, error: _nameError),
								Parts.Field("Amount", _amount, "In the account's currency.", _amountError),
								Parts.Field("Account", _account, error: _accountError),
								_toField,
								_categoryField,
								_payerField,
								_spenderField,
								_projectField,
								Parts.Field("Repeats", _frequency),
								Parts.Field("Every", _every, "1 for every time; 2 with Weekly is fortnightly.", _everyError),
								Parts.Field("Next date", _next),
								new Label { Text = "Ends", Style = Parts.Style("FieldLabel") },
								_hasEnd,
								_end,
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
					},
					_delete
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

		_accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? [];
		_categories = (await _data.LoadAsync("categories", _api.CategoriesAsync)).Value ?? [];
		_members = (await _data.LoadAsync(HouseholdParts.CacheKey, () => _api.GetAsync<List<MemberResponse>>("members"))).Value ?? [];
		_projects = (await _data.LoadAsync(ProjectsRoutes.ListKey, () => _api.GetAsync<List<ProjectResponse>>("projects"))).Value ?? [];

		FillAccounts(_session.Me?.DefaultAccountId, null);

		if (_query.TryGetValue("id", out var id))
		{
			await LoadAsync(int.Parse(id.ToString()!));
			return;
		}

		KindChanged(null, null);
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		Title = "Edit regular entry";
		_save.Text = "Save changes";
		_activeField.IsVisible = true;
		_delete.IsVisible = true;

		RecurringEntryResponse? r;

		try
		{
			r = await _api.RecurringEntryAsync(id);
		}
		catch (OfflineException)
		{
			r = (await _data.CachedAsync<List<RecurringEntryResponse>>(RecurringRoutes.CacheKey))?.FirstOrDefault(x => x.Id == id);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			_save.IsEnabled = false;
			return;
		}

		if (r == null)
		{
			_notice.Show("This regular entry can be changed once there's a connection.");
			_save.IsEnabled = false;
			return;
		}

		_type.SelectedIndex = Math.Max(0, Array.IndexOf(Kinds, r.Type));
		_name.Text = r.Name;
		_amount.Text = Parts.AmountText(r.Amount);
		_payer.Text = r.CounterpartyName;
		_frequency.SelectedIndex = Math.Max(0, Array.IndexOf(Frequencies, r.Frequency));
		_every.Text = r.Every.ToString();
		_next.Date = r.NextDate.ToDateTime(TimeOnly.MinValue);
		_hasEnd.IsToggled = r.EndDate != null;
		_end.Date = (r.EndDate ?? DateOnly.FromDateTime(DateTime.Today.AddYears(1))).ToDateTime(TimeOnly.MinValue);
		_active.IsToggled = r.IsActive;
		_notes.Text = r.Notes;

		FillAccounts(r.AccountId, r.ToAccountId);
		KindChanged(r.CategoryId, r);
	}

	private TransactionType Kind => Kinds[Math.Max(0, _type.SelectedIndex)];

	private void FillAccounts(int? accountId, int? toAccountId)
	{
		var choices = _accounts.Where(a => !a.IsArchived || a.Id == accountId || a.Id == toAccountId).ToList();
		_account.Items.Clear();
		_toAccount.Items.Clear();

		foreach (var a in choices)
		{
			_account.Items.Add($"{a.Name} · {a.Currency}");
			_toAccount.Items.Add($"{a.Name} · {a.Currency}");
		}

		_account.SelectedIndex = accountId is { } id ? choices.FindIndex(a => a.Id == id) : choices.Count == 1 ? 0 : -1;
		_toAccount.SelectedIndex = toAccountId is { } to ? choices.FindIndex(a => a.Id == to) : -1;
		_accountChoices = choices;
	}

	private List<AccountResponse> _accountChoices = [];

	/// <summary>Shows the fields that fit the kind, keeping a category, member and project where they still fit.</summary>
	private void KindChanged(int? categoryId, RecurringEntryResponse? r)
	{
		var kind = Kind;
		var keep = categoryId ?? (_category.SelectedIndex >= 0 && _category.SelectedIndex < _categoryChoices.Count ? _categoryChoices[_category.SelectedIndex].Id : null);
		var catKind = kind == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;

		_categoryChoices = _categories.Where(c => c.Kind == catKind && (c.IsActive || c.Id == keep)).ToList();
		_category.Items.Clear();
		foreach (var c in _categoryChoices)
			_category.Items.Add(c.Name);
		_category.SelectedIndex = keep is { } k ? _categoryChoices.FindIndex(c => c.Id == k) : -1;

		_spender.Items.Clear();
		_spender.Items.Add(MyFinances.Contracts.Household.NotRecorded);
		foreach (var m in _members.Where(m => m.IsActive || m.Id == r?.SpenderId))
			_spender.Items.Add(m.Name);
		_spender.SelectedIndex = r?.SpenderName is { } spender ? Math.Max(0, _spender.Items.IndexOf(spender)) : 0;

		_projectChoices = _projects.Where(p => Projects.Takes(p.Kind, kind) && (p.Status != ProjectStatus.Done || p.Id == r?.ProjectId)).ToList();
		_project.Items.Clear();
		_project.Items.Add("None");
		foreach (var p in _projectChoices)
			_project.Items.Add(p.Name);
		_project.SelectedIndex = r?.ProjectId is { } pid ? _projectChoices.FindIndex(p => p.Id == pid) + 1 : 0;

		_toField.IsVisible = kind == TransactionType.Transfer;
		_categoryField.IsVisible = kind != TransactionType.Transfer;
		_payerField.IsVisible = kind != TransactionType.Transfer;
		_spenderField.IsVisible = kind == TransactionType.Expense && _members.Count > 0;
		_projectField.IsVisible = kind != TransactionType.Transfer && _projectChoices.Count > 0;
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;
		var kind = Kind;

		_nameError.Show(name.Length == 0 ? "Give it a name, such as Salary or Rent." : name.Length > 100 ? "Keep the name to 100 characters." : null);
		_amountError.Show(!Parts.TryAmount(_amount.Text, out var amount) || amount <= 0 ? "Enter an amount above zero." : null);
		_accountError.Show(_account.SelectedIndex < 0 ? "Choose an account."
			: kind == TransactionType.Transfer && (_toAccount.SelectedIndex < 0 || _toAccount.SelectedIndex == _account.SelectedIndex) ? "Choose a different account for the money to go to."
			: null);
		_categoryError.Show(kind != TransactionType.Transfer && _category.SelectedIndex < 0 ? "Choose a category." : null);
		_everyError.Show(int.TryParse(_every.Text?.Trim(), out var every) && every is >= 1 and <= 12 ? null : "Enter 1 to 12.");

		if (_nameError.IsVisible || _amountError.IsVisible || _accountError.IsVisible || _categoryError.IsVisible || _everyError.IsVisible)
			return;

		var request = new RecurringEntryRequest
		{
			Name = name,
			Type = kind,
			Amount = amount,
			AccountId = _accountChoices[_account.SelectedIndex].Id,
			ToAccountId = kind == TransactionType.Transfer ? _accountChoices[_toAccount.SelectedIndex].Id : null,
			CategoryId = kind == TransactionType.Transfer ? null : _categoryChoices[_category.SelectedIndex].Id,
			Counterparty = kind == TransactionType.Transfer || Counterparties.Clean(_payer.Text).Length == 0 ? null : Counterparties.Clean(_payer.Text),
			SpenderId = kind == TransactionType.Expense && _spender.SelectedIndex > 0
				? _members.FirstOrDefault(m => m.Name == _spender.Items[_spender.SelectedIndex])?.Id
				: null,
			ProjectId = _projectField.IsVisible && _project.SelectedIndex > 0 ? _projectChoices[_project.SelectedIndex - 1].Id : null,
			Frequency = Frequencies[Math.Max(0, _frequency.SelectedIndex)],
			Every = every,
			NextDate = DateOnly.FromDateTime(_next.Date ?? DateTime.Today),
			EndDate = _hasEnd.IsToggled ? DateOnly.FromDateTime(_end.Date ?? DateTime.Today) : null,
			IsActive = _id == null || _active.IsToggled,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			// Turned down: the form keeps everything typed, with the reason at the top.
			var result = _id == null
				? await _changes.SendAsync<RecurringEntryResponse>(HttpMethod.Post, "recurring", request, $"New regular entry: {name}", RecurringRoutes.Group)
				: await _changes.SendAsync<RecurringEntryResponse>(HttpMethod.Put, $"recurring/{_id}", request, $"Changes to {name}", RecurringRoutes.Group);

			PlanParts.Saved(result.Queued, _id == null ? $"Added. It waits for you on {Display.Date(request.NextDate, _session.Me?.DateFormat)}." : "Saved");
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

	private async Task DeleteAsync()
	{
		if (_id == null || !await DisplayAlertAsync("Delete this regular entry?", "Entries already recorded from it stay in your records.", "Delete", "Keep"))
			return;

		try
		{
			var queued = await _changes.SendAsync(HttpMethod.Delete, $"recurring/{_id}", null, $"Delete {_name.Text}", RecurringRoutes.Group);
			PlanParts.Saved(queued, "Deleted");
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
