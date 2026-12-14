using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

public partial class AccountsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;

	private bool _showArchived;
	private List<AccountResponse> _accounts = [];
	private AccountTotalsResponse? _totals;

	public AccountsPage(ApiClient api, DataStore data, SyncService sync)
	{
		InitializeComponent();

		_api = api;
		_data = data;
		_sync = sync;

		Busy.Content = Kit.Skeleton(4, 110);

		// Adding an account: the round "+", as on every list.
		Content = Kit.WithFab((View)Content, () => Shell.Current.GoToAsync(AppShell.Routes.AccountForm), "Add an account");
		Kit.AddSyncSign(this, _sync);
		Kit.AddInfo(this, "Every place you keep money: bank accounts, mobile money and cash. " +
			"Balances are worked out from the opening balance and every transaction since.");

		_sync.Sent += () => _ = LoadAsync();
		Amounts.Changed += () => MainThread.BeginInvokeOnMainThread(Show);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async void OnRefreshing(object? sender, EventArgs e)
	{
		await LoadAsync();
		Refresher.IsRefreshing = false;
	}

	private async Task LoadAsync()
	{
		var accounts = await _data.LoadAsync("accounts", _api.AccountsAsync);
		var totals = await _data.LoadAsync("account-totals", _api.AccountTotalsAsync);

		Busy.IsVisible = false;
		NoticeBox.Show(accounts.Problem ?? totals.Problem);

		if (accounts.Value == null)
			return;

		_accounts = accounts.Value;
		_totals = totals.Value ?? _totals;
		Show();
	}

	private void Show()
	{
		var totals = _totals;
		// Accounts made for saving goals are shown on the goal, as on the website.
		var active = _accounts.Where(a => !a.IsArchived && !a.ForGoal).ToList();
		var archived = _accounts.Where(a => a.IsArchived).ToList();

		Empty.IsVisible = _accounts.Count(a => !a.ForGoal) == 0;
		TotalCard.IsVisible = active.Count > 0 && totals != null;

		if (totals != null)
		{
			Total.Text = Amounts.Format(totals.Total, totals.ReportingCurrency);
			TotalNote.Text = totals.Unconverted.Count == 0
				? $"Active accounts, in {totals.ReportingCurrency} at today's recorded rates"
				: $"Leaves out {string.Join(", ", totals.Unconverted.Select(u => Amounts.Format(u.Amount, u.Currency)))}: no exchange rate to {totals.ReportingCurrency} recorded yet.";

			ByCurrency.Children.Clear();

			if (totals.ByCurrency.Count > 1)
			{
				foreach (var c in totals.ByCurrency)
				{
					var cell = new Border
					{
						Style = Parts.Style("Card"),
						Padding = new Thickness(14, 10),
						Margin = new Thickness(0, 0, 0, 10),
						Content = new VerticalStackLayout
						{
							Spacing = 2,
							Children =
							{
								new Label { Text = $"HELD IN {c.Currency}", Style = Parts.Style("Eyebrow"), FontSize = 9 },
								new Label { Text = Amounts.Format(c.Amount, c.Currency), FontFamily = "MontserratBold", FontSize = 15 }
							}
						}
					};

					FlexLayout.SetBasis(cell, new Microsoft.Maui.Layouts.FlexBasis(0.485f, true));
					ByCurrency.Children.Add(cell);
				}
			}
		}

		Active.Children.Clear();
		foreach (var a in active)
			Active.Children.Add(Parts.AccountCard(a, () => OpenAsync(a)));

		ArchivedHead.IsVisible = archived.Count > 0;
		ArchivedTitle.Text = $"Archived ({archived.Count})";
		ArchivedToggle.Text = _showArchived ? "Hide" : "Show";

		Archived.Children.Clear();
		Archived.IsVisible = _showArchived && archived.Count > 0;

		if (_showArchived)
		{
			foreach (var a in archived)
				Archived.Children.Add(Parts.AccountCard(a, () => OpenAsync(a)));
		}
	}

	private void OnToggleArchived(object? sender, EventArgs e)
	{
		_showArchived = !_showArchived;
		Show();
	}

	private Task OpenAsync(AccountResponse a) =>
		Shell.Current.GoToAsync($"{AppShell.Routes.Account}?id={a.Id}");

	private async void OnAdd(object? sender, EventArgs e) =>
		await Shell.Current.GoToAsync(AppShell.Routes.AccountForm);
}
