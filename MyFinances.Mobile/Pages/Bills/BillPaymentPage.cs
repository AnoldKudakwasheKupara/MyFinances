using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Paying a bill's current occurrence, as the website's "Pay the … bill"
/// panel. The due date it was opened for travels with the payment, so a
/// payment sent later cannot land on the next occurrence by mistake.
/// </summary>
public sealed class BillPaymentPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Label _lede = new();
	private readonly Label _amountLabel = new();
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly DatePicker _paidOn = new() { Format = "dd MMM yyyy" };
	private readonly Switch _record = new() { IsToggled = true, VerticalOptions = LayoutOptions.Center };
	private readonly Picker _account = new() { Title = "Choose an account" };
	private readonly Entry _notes = new() { Placeholder = "Reference, token number…" };
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Label _accountError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Mark as paid" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private BillResponse? _bill;
	private List<AccountResponse> _choosable = [];

	public BillPaymentPage(ApiClient api, DataStore data, Session session, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_changes = changes;

		Title = "Pay bill";

		_lede.Style = Parts.Style("Secondary");
		_amountLabel.Style = Parts.Style("FieldLabel");
		_paidOn.Date = DateTime.Today;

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
								_amountLabel,
								new Border { Style = Parts.Style("Field"), Content = _amount },
								_amountError,
								Parts.Field("Paid on", _paidOn),
								new Grid
								{
									Margin = new Thickness(0, 14, 0, 0),
									ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
									ColumnSpacing = 10,
									Children =
									{
										new Label { Text = "Record the expense in my transactions", Style = Parts.Style("RowTitle"), LineBreakMode = LineBreakMode.WordWrap, VerticalOptions = LayoutOptions.Center },
										_record.Column(1)
									}
								},
								new Label
								{
									Text = "Turn off if you have already recorded this payment, so it is not counted twice.",
									Style = Parts.Style("Muted"),
									Margin = new Thickness(0, 4, 0, 0)
								},
								Parts.Field("Paid from", _account, error: _accountError),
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
		var bill = (await _data.LoadAsync(BillRoutes.CacheKeyOf(id), () => _api.GetAsync<BillDetailsResponse>($"bills/{id}"))).Value?.Bill
			?? (await _data.CachedAsync<List<BillResponse>>(BillRoutes.CacheKey))?.FirstOrDefault(b => b.Id == id);

		if (bill == null)
		{
			_notice.Show("This bill opens once there's a connection.");
			_save.IsEnabled = false;
			return;
		}

		var accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? [];
		_bill = bill;

		Title = $"Pay {bill.Name}";
		_lede.Text = $"Pay the {Display.Date(bill.NextDueDate, _session.Me?.DateFormat)} bill.";
		_amountLabel.Text = $"Amount ({bill.Currency})";
		_amount.Text = Parts.AmountText(bill.Amount);

		if (!bill.IsActive)
		{
			_notice.Show("This bill is paused. Edit it and turn it on to record payments.", Icons.Warning);
			_save.IsEnabled = false;
		}

		// Only accounts in the bill's currency can pay it.
		_choosable = accounts.Where(a => !a.IsArchived && a.Currency == bill.Currency).OrderBy(a => a.Name).ToList();

		_account.Items.Clear();
		foreach (var a in _choosable)
			_account.Items.Add(a.Name);

		_account.SelectedIndex = bill.AccountId is { } aid ? _choosable.FindIndex(a => a.Id == aid) : (_choosable.Count == 1 ? 0 : -1);
	}

	private async Task SaveAsync()
	{
		if (_bill == null)
			return;

		var b = _bill;

		_amountError.Show(!Parts.TryAmount(_amount.Text, out var amount) || amount < 0.01m ? "Enter the amount paid." : null);
		_accountError.Show(_record.IsToggled && _account.SelectedIndex < 0
			? "Pick the account it was paid from, or untick recording the expense."
			: null);

		if (_amountError.IsVisible || _accountError.IsVisible)
			return;

		var request = new BillPaymentRequest
		{
			DueDate = b.NextDueDate,
			PaidDate = DateOnly.FromDateTime(_paidOn.Date ?? DateTime.Today),
			Amount = amount,
			AccountId = _account.SelectedIndex >= 0 ? _choosable[_account.SelectedIndex].Id : null,
			RecordExpense = _record.IsToggled,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<BillDetailsResponse>(HttpMethod.Post, $"bills/{b.Id}/pay", request,
				$"{b.Name} due {Display.Date(b.NextDueDate, _session.Me?.DateFormat)}: {Amounts.Format(amount, b.Currency)} paid", BillRoutes.GroupOf(b.Id));

			PlanParts.Saved(result.Queued, "Payment saved");

			if (result.Value != null)
				await _data.LoadAsync(BillRoutes.CacheKeyOf(b.Id), () => Task.FromResult(result.Value));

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
