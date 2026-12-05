using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// "Change": one occurrence of a regular entry confirmed with another
/// amount, date or account (this time only; the template stays as it is).
/// </summary>
public sealed class RecurringConfirmPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Label _heading = new() { Style = Parts.Style("Heading"), FontSize = 20 };
	private readonly Label _sub = new() { Style = Parts.Style("Secondary") };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly DatePicker _date = new() { Format = "dd MMM yyyy" };
	private readonly Picker _account = new() { Title = "Account" };
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 60 };
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Button _confirm = new() { Text = "Confirm" };

	private int _id;
	private bool _started;
	private RecurringEntryResponse? _entry;
	private List<AccountResponse> _accounts = [];

	public RecurringConfirmPage(ApiClient api, DataStore data, Session session, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_changes = changes;

		Title = "Change and confirm";

		_confirm.Clicked += async (_, _) => await ConfirmAsync();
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
					_heading,
					_sub,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Amount this time", _amount, error: _amountError),
								Parts.Field("Date", _date),
								Parts.Field("Account", _account),
								Parts.Field("Notes", _notes)
							}
						}
					},
					PlanParts.Muted("This changes this time only. To change every time, edit the regular entry."),
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _confirm.Column(1) }
					}
				}
			}
		};
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query) =>
		_id = int.Parse(query["id"].ToString()!);

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;
		_accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? [];

		try
		{
			_entry = await _api.RecurringEntryAsync(_id);
		}
		catch (OfflineException)
		{
			_entry = (await _data.CachedAsync<List<RecurringEntryResponse>>(RecurringRoutes.CacheKey))?.FirstOrDefault(r => r.Id == _id);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}

		if (_entry == null)
		{
			_confirm.IsEnabled = false;
			return;
		}

		var r = _entry;
		_heading.Text = r.Name;
		_sub.Text = $"Due {Display.Date(r.NextDate, _session.Me?.DateFormat)} · usually {RecurringParts.Sign(r)}";
		_amount.Text = Parts.AmountText(r.Amount);
		_date.Date = r.NextDate.ToDateTime(TimeOnly.MinValue);
		_notes.Text = r.Notes;

		// Accounts in the entry's currency.
		_accounts = _accounts.Where(a => (!a.IsArchived && a.Currency == r.Currency) || a.Id == r.AccountId).ToList();
		foreach (var a in _accounts)
			_account.Items.Add($"{a.Name} · {a.Currency}");
		_account.SelectedIndex = _accounts.FindIndex(a => a.Id == r.AccountId);
	}

	private async Task ConfirmAsync()
	{
		if (_entry is not { } r)
			return;

		_amountError.Show(!Parts.TryAmount(_amount.Text, out var amount) || amount <= 0 ? "Enter an amount above zero." : null);

		if (_amountError.IsVisible)
			return;

		var request = new RecurringConfirmRequest
		{
			Date = r.NextDate,
			PostedOn = DateOnly.FromDateTime(_date.Date ?? DateTime.Today),
			Amount = amount,
			AccountId = _account.SelectedIndex >= 0 ? _accounts[_account.SelectedIndex].Id : null,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim(),
			ClientId = Guid.NewGuid()
		};

		_confirm.IsEnabled = false;

		try
		{
			var result = await _changes.SendAsync<RecurringDone>(HttpMethod.Post, $"recurring/{r.Id}/confirm", request,
				$"Confirm {r.Name} for {r.NextDate:d MMM}", RecurringRoutes.Group);

			if (result.Value is { } done)
				Feedback.WithAction(Amounts.Text(done.Message), "Undo", () => Undo.RunAsync(done.TransactionId, null, r.Name, isNew: true), Capture.UndoSeconds);
			else
				Feedback.Done(PlanParts.SavedOffline);

			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			// Turned down: what was typed stays, with the reason.
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_confirm.IsEnabled = true;
		}
	}
}
