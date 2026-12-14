using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Recording a repayment, split into principal and interest as on the
/// website. Through an account it is written to the ledger too; "debt
/// only" is for money already recorded there.
/// </summary>
public sealed class DebtPaymentPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Label _lede = new();
	private readonly Entry _principal = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Entry _interest = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Label _principalLabel = new();
	private readonly Label _interestLabel = new();
	private readonly DatePicker _date = new() { Format = "dd MMM yyyy" };
	private readonly Label _accountLabel = new();
	private readonly Picker _account = new() { Title = "Account" };
	private readonly Label _accountHint = new();
	private readonly Entry _notes = new() { Placeholder = "Optional" };
	private readonly Label _principalError = Parts.ErrorLabel();
	private readonly Label _interestError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Record payment" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private DebtResponse? _debt;
	private List<AccountResponse> _choosable = [];

	public DebtPaymentPage(ApiClient api, DataStore data, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "Record a payment";

		_lede.Style = Parts.Style("Secondary");
		_principalLabel.Style = _interestLabel.Style = _accountLabel.Style = Parts.Style("FieldLabel");
		_accountHint.Style = Parts.Style("Muted");
		_accountHint.Margin = new Thickness(0, 4, 0, 0);
		_date.Date = DateTime.Today;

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
					_lede,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								_principalLabel,
								new Border { Style = Parts.Style("Field"), Content = _principal },
								_principalError,
								_interestLabel,
								new Border { Style = Parts.Style("Field"), Content = _interest },
								_interestError,
								Parts.Field("Date", _date),
								_accountLabel,
								new Border { Style = Parts.Style("Field"), Content = _account },
								_accountHint,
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

		if (_started || !_query.TryGetValue("id", out var value))
			return;

		_started = true;

		var id = int.Parse(value.ToString()!);
		var details = (await _data.LoadAsync(DebtRoutes.CacheKeyOf(id), () => _api.GetAsync<DebtDetailsResponse>($"debts/{id}"))).Value;

		if (details == null)
		{
			_notice.Show("This debt opens once there's a connection.");
			_save.IsEnabled = false;
			return;
		}

		var accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? [];
		var d = _debt = details.Debt;
		var iOwe = d.Direction == DebtDirection.IOwe;

		Title = iOwe ? "Record a repayment" : "Record a payment received";
		_lede.Text = $"{d.Description} · {Amounts.Format(d.Outstanding, d.Currency)} outstanding";

		if (d.Outstanding <= 0 && d.Status != DebtStatus.Active)
			_lede.Text += ". This debt is settled; interest-only payments can still be recorded.";

		_principalLabel.Text = $"Principal ({d.Currency})";
		_interestLabel.Text = $"Interest ({d.Currency})";
		_principal.Text = details.SuggestedPrincipal > 0 ? Parts.AmountText(details.SuggestedPrincipal) : null;
		_accountLabel.Text = iOwe ? "Paid from" : "Paid into";
		_accountHint.Text = "Picking an account writes the principal as a debt movement and the interest as " +
			(iOwe ? "an expense" : "income") + " — so pick one only if you have not recorded the payment already. " +
			"A principal above what is outstanding settles the debt; the extra is counted as interest.";

		// Only accounts in the debt's currency can carry its money.
		_choosable = accounts.Where(a => !a.IsArchived && a.Currency == d.Currency).OrderBy(a => a.Name).ToList();

		_account.Items.Clear();
		_account.Items.Add("Debt only — it's already in my ledger");
		foreach (var a in _choosable)
			_account.Items.Add(a.Name);

		_account.SelectedIndex = 0;
	}

	private async Task SaveAsync()
	{
		if (_debt == null)
			return;

		var principal = 0m;
		var interest = 0m;

		_principalError.Show(!string.IsNullOrWhiteSpace(_principal.Text) && (!Parts.TryAmount(_principal.Text, out principal) || principal < 0)
			? "Enter an amount, such as 1250.50." : null);
		_interestError.Show(!string.IsNullOrWhiteSpace(_interest.Text) && (!Parts.TryAmount(_interest.Text, out interest) || interest < 0)
			? "Enter an amount, such as 1250.50." : null);

		if (!_principalError.IsVisible && !_interestError.IsVisible && principal + interest <= 0)
			_principalError.Show("Enter the principal, the interest, or both.");

		if (_principalError.IsVisible || _interestError.IsVisible)
			return;

		var d = _debt;
		var request = new DebtPaymentRequest
		{
			Date = DateOnly.FromDateTime(_date.Date ?? DateTime.Today),
			Principal = principal,
			Interest = interest,
			AccountId = _account.SelectedIndex > 0 ? _choosable[_account.SelectedIndex - 1].Id : null,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<DebtDetailsResponse>(HttpMethod.Post, $"debts/{d.Id}/payments", request,
				$"{Amounts.Format(principal + interest, d.Currency)} payment on {d.Description}", DebtRoutes.GroupOf(d.Id));

			PlanParts.Saved(result.Queued, "Payment saved");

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
