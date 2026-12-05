using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One account: what it holds, how it started, what can be done with
/// it, and its latest activity.
/// </summary>
public sealed class AccountPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };
	private readonly VerticalStackLayout _activity = new();
	private readonly RefreshView _refresher;

	private int _id;
	private AccountResponse? _account;

	public AccountPage(ApiClient api, DataStore data, Session session, SyncService sync)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;

		Title = "Account";
		Kit.RedrawOnAmounts(this, LoadAsync);

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = new Thickness(16, 16, 16, 32),
					Spacing = 16,
					Children = { _notice, _body }
				}
			}
		};
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			await LoadAsync();
			_refresher.IsRefreshing = false;
		};

		Content = _refresher;

		_sync.Sent += () => _ = LoadAsync();
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_id = int.Parse(query["id"].ToString()!);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var account = await _data.LoadAsync($"account-{_id}", () => _api.AccountAsync(_id));

		// Without a connection and no copy of this one, the list's copy will do.
		var value = account.Value ?? (await _data.CachedAsync<List<AccountResponse>>("accounts"))?.FirstOrDefault(a => a.Id == _id);

		_notice.Show(account.Problem);

		if (value == null)
			return;

		_account = value;
		Title = value.Name;
		Draw(value);

		var activity = await _data.LoadAsync($"account-{_id}-activity",
			() => _api.TransactionsAsync(new TransactionQuery { AccountId = _id }));

		DrawActivity(activity.Value);
	}

	private void Draw(AccountResponse a)
	{
		_body.Children.Clear();

		// Heading: the account's own tile, name and kind.
		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 14,
			Children =
			{
				Parts.IconTile(a.Type.Icon(), size: 56, radius: 12),
				new VerticalStackLayout
				{
					Spacing = 4,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = a.Name, Style = Parts.Style("Heading") },
						new HorizontalStackLayout
						{
							Spacing = 8,
							Children =
							{
								new Label { Text = a.Type.Text(), Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center },
								Parts.CurrencyTag(a.Currency)
							}
						}
					}
				}.Column(1)
			}
		});

		if (a.IsArchived)
			_body.Children.Add(Parts.Pill("Archived", ViewModels.Palette.Muted, ("#F1F5F9", "#1E2427")));

		// Balance, as the website's green card.
		var balance = new Border
		{
			StrokeThickness = 0,
			StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
			Padding = new Thickness(18),
			Background = new LinearGradientBrush(new GradientStopCollection
			{
				new GradientStop(Color.FromArgb("#0C5047"), 0),
				new GradientStop(Color.FromArgb("#10675D"), 0.55f),
				new GradientStop(Color.FromArgb("#0A443D"), 1)
			}, new Point(0, 0), new Point(1, 1)),
			Content = new VerticalStackLayout
			{
				Spacing = 2,
				Children =
				{
					new Label { Text = "Balance", FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = Color.FromArgb("#D9FFFFFF") },
					new Label { Text = Amounts.Format(a.Balance, a.Currency), FontFamily = "MontserratBold", FontSize = 26, TextColor = Colors.White },
					new Label
					{
						Text = $"Opened {Display.Date(a.OpeningDate, _session.Me?.DateFormat)} with {Amounts.Format(a.OpeningBalance, a.Currency)}",
						FontSize = 12,
						TextColor = Color.FromArgb("#D9FFFFFF")
					}
				}
			}
		};
		_body.Children.Add(balance);

		if (!string.IsNullOrWhiteSpace(a.Description))
			_body.Children.Add(new Label { Text = a.Description, Style = Parts.Style("Secondary") });

		// What can be done with it.
		var add = new Button { Text = "Add transaction" };
		add.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{AppShell.Routes.TransactionForm}?accountId={a.Id}");

		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{AppShell.Routes.AccountForm}?id={a.Id}");

		var archive = new Button { Text = a.IsArchived ? "Make active" : "Archive", Style = Parts.Style("LightButton") };
		archive.Clicked += async (_, _) => await ArchiveAsync(a);

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = ViewModels.Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(a);

		_body.Children.Add(add);
		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 8,
			Children = { edit, archive.Column(1), delete.Column(2) }
		});

		// Latest activity.
		var seeAll = Parts.SmallButton("See all", () =>
			Shell.Current.GoToAsync($"//transactions?accountId={a.Id}"));

		_body.Children.Add(new Border
		{
			Style = Parts.Style("Card"),
			Padding = 0,
			Content = new VerticalStackLayout
			{
				Children =
				{
					new Grid
					{
						Padding = new Thickness(16, 14, 8, 4),
						ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
						ColumnSpacing = 10,
						Children =
						{
							new Label { Text = Icons.Transactions, Style = Parts.Style("Icon") },
							new Label { Text = "Latest activity", Style = Parts.Style("PanelTitle") }.Column(1),
							seeAll.Column(2)
						}
					},
					_activity
				}
			}
		});
	}

	private void DrawActivity(PageResponse<TransactionResponse>? page)
	{
		_activity.Children.Clear();

		if (page == null || page.Items.Count == 0)
		{
			_activity.Children.Add(new Label
			{
				Text = page == null ? "Activity shows once there's a connection." : "Nothing recorded on this account yet.",
				Style = Parts.Style("Secondary"),
				Margin = new Thickness(16, 4, 16, 16)
			});
			return;
		}

		foreach (var t in page.Items.Take(10))
		{
			_activity.Children.Add(Parts.TransactionRow(t, _session.Me?.DateFormat,
				() => Shell.Current.GoToAsync($"{AppShell.Routes.Transaction}?id={t.Id}"), fromAccount: _id));
		}
	}

	private async Task ArchiveAsync(AccountResponse a)
	{
		try
		{
			_account = await _api.ArchiveAccountAsync(a.Id, !a.IsArchived);
			Draw(_account);
		}
		catch (Exception ex) when (ex is ApiException or OfflineException)
		{
			await DisplayAlertAsync("Not changed", Reason(ex), "OK");
		}
	}

	private async Task DeleteAsync(AccountResponse a)
	{
		if (!await DisplayAlertAsync($"Delete {a.Name}?",
				"Only an account with no history can be deleted. One with transactions can be archived instead.",
				"Delete", "Cancel"))
		{
			return;
		}

		try
		{
			await _api.DeleteAccountAsync(a.Id);
			await Shell.Current.GoToAsync("..");
		}
		catch (Exception ex) when (ex is ApiException or OfflineException)
		{
			await DisplayAlertAsync("Not deleted", Reason(ex), "OK");
		}
	}

	/// <summary>Accounts change on the server only, so these need a connection.</summary>
	private static string Reason(Exception ex) =>
		ex is OfflineException
			? "Changes to accounts need a connection. Try again when you're back online."
			: ex.Message;
}
