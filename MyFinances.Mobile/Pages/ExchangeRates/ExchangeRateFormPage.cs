using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Records a rate, or changes or removes one. Saving converts the
/// transactions that had no rate on their date; conversions already
/// made are never rewritten.
/// </summary>
public sealed class ExchangeRateFormPage : ContentPage, IQueryAttributable
{
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Picker _from = new() { Title = "From" };
	private readonly Picker _to = new() { Title = "To" };
	private readonly Entry _rate = new() { Keyboard = Keyboard.Numeric, Placeholder = "e.g. 26.75" };
	private readonly DatePicker _effective = new() { Format = "dd MMM yyyy" };
	private readonly Label _pairError = Parts.ErrorLabel();
	private readonly Label _rateError = Parts.ErrorLabel();
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Save rate" };
	private readonly Button _delete = new() { Text = "Delete rate", IsVisible = false };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;

	public ExchangeRateFormPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "Record a rate";

		foreach (var c in Currencies)
		{
			_from.Items.Add(c.ToString());
			_to.Items.Add(c.ToString());
		}

		// As the website: from the main currency to the next most likely one.
		var reporting = _session.Me?.ReportingCurrency ?? Currency.USD;
		_from.SelectedIndex = Array.IndexOf(Currencies, reporting);
		_to.SelectedIndex = Array.IndexOf(Currencies, reporting == Currency.ZWG ? Currency.USD : Currency.ZWG);
		_effective.Date = DateTime.Today;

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
				Spacing = 14,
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
								HoldingsParts.Pair(Parts.Field("From", _from), Parts.Field("To", _to)),
								_pairError,
								Parts.Field("1 unit of “From” is worth", _rate,
									"For example 1 USD = 26.75 ZWG. The reverse direction is worked out for you.", _rateError),
								Parts.Field("Effective from", _effective)
							}
						}
					},
					new Grid
					{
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

		if (_query.TryGetValue("id", out var id))
			await LoadAsync(int.Parse(id.ToString()!));
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		Title = "Change rate";
		_delete.IsVisible = true;

		var loaded = await _data.LoadAsync($"exchange-rate-{id}", () => _api.GetAsync<ExchangeRateResponse>($"exchange-rates/{id}"));
		var rate = loaded.Value
			?? (await _data.CachedAsync<ExchangeRatesResponse>(ExchangeRatesPage.CacheKey))?.Rates.FirstOrDefault(r => r.Id == id);

		_notice.Show(loaded.Problem);

		if (rate == null)
		{
			_save.IsEnabled = _delete.IsEnabled = false;
			return;
		}

		_from.SelectedIndex = Array.IndexOf(Currencies, rate.FromCurrency);
		_to.SelectedIndex = Array.IndexOf(Currencies, rate.ToCurrency);
		_rate.Text = HoldingsParts.RateText(rate.Rate).Replace(",", string.Empty);
		_effective.Date = rate.EffectiveDate.ToDateTime(TimeOnly.MinValue);
	}

	private async Task SaveAsync()
	{
		var from = Currencies[Math.Max(0, _from.SelectedIndex)];
		var to = Currencies[Math.Max(0, _to.SelectedIndex)];

		_pairError.Show(from == to ? "Pick two different currencies." : null);
		_rateError.Show(!HoldingsParts.TryRate(_rate.Text, out var rate) || rate <= 0 ? "Enter a rate above zero." : null);

		if (_pairError.IsVisible || _rateError.IsVisible)
			return;

		var request = new ExchangeRateRequest
		{
			FromCurrency = from,
			ToCurrency = to,
			Rate = rate,
			EffectiveDate = DateOnly.FromDateTime(_effective.Date ?? DateTime.Today)
		};

		var summary = $"1 {from} = {HoldingsParts.RateText(rate)} {to} from {Display.Date(request.EffectiveDate, _session.Me?.DateFormat)}";

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = _id == null
				? await _changes.SendAsync<ExchangeRateSavedResponse>(HttpMethod.Post, "exchange-rates", request, summary, ExchangeRatesPage.Group)
				: await _changes.SendAsync<ExchangeRateSavedResponse>(HttpMethod.Put, $"exchange-rates/{_id}", request, $"Change to {summary}", ExchangeRatesPage.Group);

			// Say when the rate converted transactions that had none; otherwise the short sign will do.
			if (result.Value is { Converted: > 0 } saved)
				await DisplayAlertAsync("Rate saved", saved.Message, "OK");
			else
				PlanParts.Saved(result.Queued, "Rate saved");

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
		if (_id == null)
			return;

		if (!await DisplayAlertAsync("Remove this rate?",
				"Transactions already converted with it keep their conversion.", "Remove", "Cancel"))
		{
			return;
		}

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"exchange-rates/{_id}", null, "Removing a rate", ExchangeRatesPage.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
