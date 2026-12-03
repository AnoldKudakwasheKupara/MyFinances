using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The rates the person has recorded, newest first, with the website's
/// warnings about money and transactions that cannot be converted yet.
/// MyFinances never assumes two currencies are worth the same.
/// </summary>
public sealed class ExchangeRatesPage : ContentPage
{
	public const string Group = "rates";
	public const string CacheKey = "exchange-rates";

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _alerts = new() { Spacing = 10 };
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _rows = new();
	private readonly Label _count = new() { Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private bool _drawn;

	public ExchangeRatesPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Exchange rates";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, $"MyFinances never assumes two currencies are worth the same. Totals in {_session.Me?.ReportingCurrency.ToString() ?? "your main currency"} " +
			"use the rates you record here: each transaction is converted at the latest rate on or before its own date, and keeps that conversion.");

		var head = new Grid
		{
			Padding = new Thickness(16, 14, 16, 6),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 10,
			Children =
			{
				new Label { Text = HoldingsParts.Exchange, Style = Parts.Style("Icon"), VerticalOptions = LayoutOptions.Center },
				new Label { Text = "Recorded rates", Style = Parts.Style("PanelTitle"), VerticalOptions = LayoutOptions.Center }.Column(1),
				_count.Column(2)
			}
		};

		Content = Kit.WithFab(HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children =
			{
				_notice,
				_alerts,
				_pending,
				_busy,
				new Border
				{
					Style = Parts.Style("Card"),
					Padding = 0,
					Content = new VerticalStackLayout { Children = { head, _rows } }
				}
			}
		}, ReloadAsync), () => Shell.Current.GoToAsync(HoldingsRoutes.ExchangeRateForm), "Record a rate");

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, Group);

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<ExchangeRatesResponse>(CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_sync.Sent -= _onSent;
		_sync.Changed -= _onChanged;
	}

	private async Task ReloadAsync()
	{
		_sync.Kick();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(CacheKey, () => _api.GetAsync<ExchangeRatesResponse>("exchange-rates"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);
	}

	private void Draw(ExchangeRatesResponse r)
	{
		var reporting = r.ReportingCurrency;
		var format = _session.Me?.DateFormat;

		_drawn = true;
		_alerts.Children.Clear();

		if (r.MissingToday.Count > 0)
		{
			_alerts.Children.Add(HoldingsParts.Alert(
				$"You hold money in {string.Join(", ", r.MissingToday)} but there is no rate to {reporting} yet, " +
				"so those balances are left out of your totals."));
		}

		if (r.Unconverted > 0)
		{
			_alerts.Children.Add(HoldingsParts.Alert(
				$"{r.Unconverted} transaction(s) have no rate on their date and are left out of {reporting} totals. " +
				"Add a rate dated on or before them and they will be converted.", warning: false));
		}

		_count.Text = r.Rates.Count == 1 ? "1 rate" : $"{r.Rates.Count} rates";

		if (r.Rates.Count == 0)
		{
			_rows.Children.Clear();
			_rows.Children.Add(HoldingsParts.Empty(HoldingsParts.Exchange, "No rates yet",
				$"If all your accounts are in {reporting} you do not need any."));
			return;
		}

		HoldingsParts.AddRows(_rows, r.Rates.Select(rate =>
		{
			var pair = new HorizontalStackLayout
			{
				Spacing = 6,
				Children =
				{
					Parts.CurrencyTag(rate.FromCurrency),
					new Label { Text = Icons.ArrowRight, FontFamily = "FA", FontSize = 10, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center },
					Parts.CurrencyTag(rate.ToCurrency)
				}
			};

			var main = new VerticalStackLayout
			{
				Spacing = 4,
				VerticalOptions = LayoutOptions.Center,
				Children =
				{
					pair,
					new Label { Text = "From " + Display.Date(rate.EffectiveDate, format), Style = Parts.Style("Muted") }
				}
			};

			var end = new VerticalStackLayout
			{
				Spacing = 2,
				VerticalOptions = LayoutOptions.Center,
				Children =
				{
					new Label { Text = "1 = " + HoldingsParts.RateText(rate.Rate), Style = Parts.Style("Amount"), HorizontalOptions = LayoutOptions.End },
					new Label { Text = "inverse " + rate.Inverse.ToString("#,##0.######", System.Globalization.CultureInfo.InvariantCulture), Style = Parts.Style("Muted"), HorizontalOptions = LayoutOptions.End }
				}
			};

			var row = new Grid
			{
				Padding = new Thickness(16, 12),
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 12,
				Children = { main, end.Column(1) }
			};

			row.OnTap(() => Shell.Current.GoToAsync($"{HoldingsRoutes.ExchangeRateForm}?id={rate.Id}"));
			return (View)row;
		}));
	}
}
