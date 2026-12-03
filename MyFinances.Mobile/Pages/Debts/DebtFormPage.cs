using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new debt, or changes to one, with the website's fields. What is
/// outstanding is never typed: it is the original amount less the
/// principal of each repayment.
/// </summary>
public sealed class DebtFormPage : ContentPage, IQueryAttributable
{
	private static readonly DebtDirection[] Directions = Enum.GetValues<DebtDirection>();
	private static readonly DebtType[] Types = Enum.GetValues<DebtType>();
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();
	private static readonly DebtStatus[] Statuses = Enum.GetValues<DebtStatus>();
	private static readonly Frequency[] Frequencies = Enum.GetValues<Frequency>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Picker _direction = new() { Title = "This is" };
	private readonly Picker _type = new() { Title = "Kind of debt" };
	private readonly Entry _description = new() { Placeholder = "e.g. Car loan" };
	private readonly Entry _counterparty = new() { Placeholder = "e.g. CBZ Bank, or a person's name" };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _currency = new() { Title = "Currency" };
	private readonly Entry _rate = new() { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };
	private readonly DatePicker _start = new() { Format = "dd MMM yyyy" };
	private readonly CheckBox _hasDue = new() { VerticalOptions = LayoutOptions.Center };
	private readonly DatePicker _due = new() { Format = "dd MMM yyyy" };
	private readonly Border _dueBox = new() { IsVisible = false };
	private readonly Picker _status = new() { Title = "Status" };
	private readonly Picker _frequency = new() { Title = "Repayments" };
	private readonly Entry _repayment = new() { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };
	private readonly Picker _account = new() { Title = "Money moved through" };
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70 };

	private readonly Label _descriptionError = Parts.ErrorLabel();
	private readonly Label _counterpartyError = Parts.ErrorLabel();
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Label _rateError = Parts.ErrorLabel();
	private readonly Label _repaymentError = Parts.ErrorLabel();

	private readonly VerticalStackLayout _statusField;
	private readonly VerticalStackLayout _accountField;
	private readonly Button _save = new() { Text = "Add debt" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;
	private List<AccountResponse> _accounts = [];

	public DebtFormPage(ApiClient api, DataStore data, Session session, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_changes = changes;

		Title = "Money I owe";

		foreach (var d in Directions)
			_direction.Items.Add(DebtWords.Direction(d));

		foreach (var t in Types)
			_type.Items.Add(DebtWords.Type(t));

		foreach (var c in Currencies)
			_currency.Items.Add(c.ToString());

		foreach (var s in Statuses)
			_status.Items.Add(DebtWords.Status(s));

		_frequency.Items.Add("No fixed schedule");
		foreach (var f in Frequencies)
			_frequency.Items.Add(f.ToString());

		_direction.SelectedIndex = 0;
		_type.SelectedIndex = Array.IndexOf(Types, DebtType.PersonalLoan);
		_currency.SelectedIndex = Math.Max(0, Array.IndexOf(Currencies, _session.Me?.ReportingCurrency ?? Currency.USD));
		_status.SelectedIndex = 0;
		_frequency.SelectedIndex = 0;
		_start.Date = DateTime.Today;
		_due.Date = DateTime.Today;

		_dueBox.Style = Parts.Style("Field");
		_dueBox.Content = _due;
		_hasDue.CheckedChanged += (_, e) => _dueBox.IsVisible = e.Value;
		_currency.SelectedIndexChanged += (_, _) => FillAccounts();

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		_statusField = Parts.Field("Status", _status);
		_statusField.IsVisible = false;

		_accountField = Parts.Field("Money moved through", _account,
			"Borrowed money arriving, or lent money leaving, changes that account's balance but is not income or spending.");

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
						Text = "What is outstanding is worked out from the original amount and the principal of each repayment.",
						Style = Parts.Style("Secondary")
					},
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("This is", _direction),
								Parts.Field("Kind of debt", _type),
								Parts.Field("Description", _description, error: _descriptionError),
								Parts.Field("Lender or borrower", _counterparty, error: _counterpartyError),
								Parts.Field("Original amount", _amount, error: _amountError),
								Parts.Field("Currency", _currency),
								Parts.Field("Interest rate (% a year)", _rate, error: _rateError),
								Parts.Field("Start date", _start),
								new Label { Text = "Due date", Style = Parts.Style("FieldLabel") },
								new HorizontalStackLayout
								{
									Spacing = 4,
									Children = { _hasDue, new Label { Text = "It has a due date", VerticalOptions = LayoutOptions.Center } }
								},
								_dueBox,
								_statusField,
								Parts.Field("Repayments", _frequency),
								Parts.Field("Repayment amount", _repayment, error: _repaymentError),
								_accountField,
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

	/// <summary>Kept for when the page opens: the accounts have to be loaded first.</summary>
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

		if (_query.TryGetValue("id", out var id))
		{
			await LoadAsync(int.Parse(id.ToString()!));
			return;
		}

		if (_query.TryGetValue("direction", out var direction) && Enum.TryParse<DebtDirection>(direction.ToString(), out var d))
			_direction.SelectedIndex = Array.IndexOf(Directions, d);

		Title = DebtWords.Direction(Directions[_direction.SelectedIndex]);
		FillAccounts();
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		Title = "Edit debt";
		_save.Text = "Save changes";
		_statusField.IsVisible = true;
		_accountField.IsVisible = false;

		DebtResponse? d;

		try
		{
			d = (await _api.GetAsync<DebtDetailsResponse>($"debts/{id}")).Debt;
		}
		catch (OfflineException)
		{
			d = (await _data.CachedAsync<DebtDetailsResponse>(DebtRoutes.CacheKeyOf(id)))?.Debt;
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			_save.IsEnabled = false;
			return;
		}

		if (d == null)
		{
			_notice.Show("This debt can be changed once there's a connection.");
			_save.IsEnabled = false;
			return;
		}

		_direction.SelectedIndex = Array.IndexOf(Directions, d.Direction);
		_type.SelectedIndex = Array.IndexOf(Types, d.Type);
		_description.Text = d.Description;
		_counterparty.Text = d.Counterparty;
		_amount.Text = Parts.AmountText(d.OriginalAmount);
		_currency.SelectedIndex = Array.IndexOf(Currencies, d.Currency);
		_rate.Text = d.InterestRate?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
		_start.Date = d.StartDate.ToDateTime(TimeOnly.MinValue);
		_hasDue.IsChecked = d.DueDate != null;
		_due.Date = (d.DueDate ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
		_status.SelectedIndex = Array.IndexOf(Statuses, d.Status);
		_frequency.SelectedIndex = d.RepaymentFrequency is { } f ? Array.IndexOf(Frequencies, f) + 1 : 0;
		_repayment.Text = d.RepaymentAmount is { } r ? Parts.AmountText(r) : null;
		_notes.Text = d.Notes;
	}

	/// <summary>Active accounts; the money must move in the debt's currency.</summary>
	private List<AccountResponse> Choosable() =>
		_accounts.Where(a => !a.IsArchived).OrderBy(a => a.Name).ToList();

	private void FillAccounts()
	{
		var keep = _account.SelectedIndex > 0 ? Choosable().ElementAtOrDefault(_account.SelectedIndex - 1)?.Id : null;

		_account.Items.Clear();
		_account.Items.Add("Don't record it — it's already in my ledger, or older than my records");

		foreach (var a in Choosable())
			_account.Items.Add($"{a.Name} ({a.Currency})");

		_account.SelectedIndex = keep is { } id ? Choosable().FindIndex(a => a.Id == id) + 1 : 0;
	}

	private async Task SaveAsync()
	{
		var description = _description.Text?.Trim() ?? string.Empty;
		var counterparty = _counterparty.Text?.Trim() ?? string.Empty;
		var amount = 0m;
		decimal? rate = null;
		decimal? repayment = null;

		_descriptionError.Show(description.Length == 0 ? "The Description field is required."
			: description.Length > 200 ? "The Description can be at most 200 characters." : null);

		_counterpartyError.Show(counterparty.Length == 0 ? "The Lender or borrower field is required."
			: counterparty.Length > 100 ? "The Lender or borrower can be at most 100 characters." : null);

		_amountError.Show(!Parts.TryAmount(_amount.Text, out amount) || amount < 0.01m ? "Enter an amount above zero." : null);

		if (!string.IsNullOrWhiteSpace(_rate.Text))
			rate = Parts.TryAmount(_rate.Text, out var r) ? r : -1;

		_rateError.Show(rate is < 0 or > 1000 ? "The field Interest rate (% a year) must be between 0 and 1000." : null);

		if (!string.IsNullOrWhiteSpace(_repayment.Text))
			repayment = Parts.TryAmount(_repayment.Text, out var p) ? p : -1;

		_repaymentError.Show(repayment is < 0 ? "Enter an amount, such as 1250.50." : null);

		if (_descriptionError.IsVisible || _counterpartyError.IsVisible || _amountError.IsVisible ||
			_rateError.IsVisible || _repaymentError.IsVisible)
		{
			return;
		}

		var request = new DebtRequest
		{
			Direction = Directions[Math.Max(0, _direction.SelectedIndex)],
			Type = Types[Math.Max(0, _type.SelectedIndex)],
			Description = description,
			Counterparty = counterparty,
			OriginalAmount = amount,
			Currency = Currencies[Math.Max(0, _currency.SelectedIndex)],
			InterestRate = rate,
			StartDate = DateOnly.FromDateTime(_start.Date ?? DateTime.Today),
			DueDate = _hasDue.IsChecked ? DateOnly.FromDateTime(_due.Date ?? DateTime.Today) : null,
			Status = _id == null ? DebtStatus.Active : Statuses[Math.Max(0, _status.SelectedIndex)],
			RepaymentFrequency = _frequency.SelectedIndex > 0 ? Frequencies[_frequency.SelectedIndex - 1] : null,
			RepaymentAmount = repayment,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim(),
			DisbursementAccountId = _id == null && _account.SelectedIndex > 0 ? Choosable()[_account.SelectedIndex - 1].Id : null
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			if (_id == null)
			{
				var result = await _changes.SendAsync<DebtDetailsResponse>(HttpMethod.Post, "debts", request,
					$"New debt: {description}", DebtRoutes.Group);

				PlanParts.Saved(result.Queued, "Debt saved");

				await Shell.Current.GoToAsync(result.Queued || result.Value == null
					? ".."
					: $"../{DebtRoutes.Debt}?id={result.Value.Debt.Id}");
			}
			else
			{
				var result = await _changes.SendAsync<DebtDetailsResponse>(HttpMethod.Put, $"debts/{_id}", request,
					$"Changes to {description}", DebtRoutes.GroupOf(_id.Value));

				PlanParts.Saved(result.Queued, "Debt saved");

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
