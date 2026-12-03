using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new account, or changes to one. Accounts are set up rarely and
/// other entries hang off them, so this needs a connection; the
/// server's rules (a fixed currency once money has moved, an opening
/// date no later than the first entry) answer here as on the website.
/// </summary>
public sealed class AccountFormPage : ContentPage, IQueryAttributable
{
	private static readonly AccountType[] Types = Enum.GetValues<AccountType>();
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();

	private readonly ApiClient _api;

	private readonly Entry _name = new() { Placeholder = "e.g. CABS current account" };
	private readonly Picker _type = new() { Title = "Account type" };
	private readonly Picker _currency = new() { Title = "Currency" };
	private readonly Entry _opening = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly DatePicker _openedOn = new() { Format = "dd MMM yyyy" };
	private readonly Editor _description = new() { Placeholder = "Optional — account number ending, branch, what it is for", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 80 };

	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Label _openingError = Parts.ErrorLabel();
	private readonly Label _currencyHint = new() { IsVisible = false, Margin = new Thickness(0, 4, 0, 0) };
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Save account" };

	private int? _id;

	public AccountFormPage(ApiClient api)
	{
		_api = api;

		Title = "Add account";

		foreach (var t in Types)
			_type.Items.Add(t.Text());

		foreach (var c in Currencies)
			_currency.Items.Add(c.ToString());

		_type.SelectedIndex = 0;
		_currency.SelectedIndex = 0;
		_openedOn.Date = DateTime.Today;

		_currencyHint.Style = Parts.Style("Muted");
		_currencyHint.Text = "The currency cannot change once money has moved in or out of this account.";

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Children =
				{
					_notice,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Account name", _name, error: _nameError),
								Parts.Field("Account type", _type),
								Parts.Field("Currency", _currency, error: _currencyHint),
								Parts.Field("Opening balance", _opening, "What it held on the opening date. Can be negative for an overdrawn account.", _openingError),
								Parts.Field("Opening date", _openedOn),
								Parts.Field("Description", _description)
							}
						}
					},
					new Grid
					{
						Margin = new Thickness(0, 20, 0, 0),
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _save.Column(1) }
					}
				}
			}
		};
	}

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (!query.TryGetValue("id", out var value))
			return;

		_id = int.Parse(value.ToString()!);
		Title = "Edit account";

		try
		{
			var a = await _api.AccountAsync(_id.Value);

			_name.Text = a.Name;
			_type.SelectedIndex = Array.IndexOf(Types, a.Type);
			_currency.SelectedIndex = Array.IndexOf(Currencies, a.Currency);
			_currency.IsEnabled = !a.CurrencyLocked;
			_currencyHint.IsVisible = a.CurrencyLocked;
			_opening.Text = Parts.AmountText(a.OpeningBalance);
			_openedOn.Date = a.OpeningDate.ToDateTime(TimeOnly.MinValue);
			_description.Text = a.Description;
		}
		catch (Exception ex) when (ex is ApiException or OfflineException)
		{
			_notice.Show(ex is OfflineException ? "Changes to accounts need a connection." : ex.Message);
			_save.IsEnabled = false;
		}
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;
		var opening = 0m;

		_nameError.Show(name.Length == 0 ? "Give the account a name." : null);
		_openingError.Show(!string.IsNullOrWhiteSpace(_opening.Text) && !Parts.TryAmount(_opening.Text, out opening)
			? "Enter an amount, such as 1250.50."
			: null);

		if (_nameError.IsVisible || _openingError.IsVisible)
			return;

		var request = new AccountRequest
		{
			ClientId = _id == null ? Guid.NewGuid() : null,
			Name = name,
			Type = Types[Math.Max(0, _type.SelectedIndex)],
			Currency = Currencies[Math.Max(0, _currency.SelectedIndex)],
			OpeningBalance = opening,
			OpeningDate = DateOnly.FromDateTime(_openedOn.Date ?? DateTime.Today),
			Description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var saved = _id == null
				? await _api.CreateAccountAsync(request)
				: await _api.UpdateAccountAsync(_id.Value, request);

			await Shell.Current.GoToAsync(_id == null ? $"../{AppShell.Routes.Account}?id={saved.Id}" : "..");
		}
		catch (OfflineException)
		{
			_notice.Show("Adding and changing accounts needs a connection. Your entries stay here; try again when you're back online.");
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
