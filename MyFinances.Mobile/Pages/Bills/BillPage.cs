using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One bill: when it is next due, paying or skipping that occurrence,
/// and its payment history with undoing the latest.
/// </summary>
public sealed class BillPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly RefreshView _refresher;

	private int _id;

	public BillPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;
		_changes = changes;

		Title = "Bill";
		Kit.AddInfo(this, "When this bill is next due, paying or skipping that one, and what has been paid before. " +
			"Paying records an expense from the account you choose; undo takes back the latest payment.");

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = new Thickness(16, 16, 16, 32),
					Spacing = 16,
					Children = { _notice, _waiting, _body }
				}
			}
		};
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			_sync.Kick();
			await LoadAsync();
			_refresher.IsRefreshing = false;
		};

		Content = _refresher;

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
		_sync.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await ShowWaitingAsync());
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private Task ShowWaitingAsync() =>
		_id == 0 ? Task.CompletedTask : _changes.ShowWaitingAsync(_waiting, BillRoutes.GroupOf(_id));

	private async Task LoadAsync()
	{
		if (_id == 0)
			return;

		var loaded = await _data.LoadAsync(BillRoutes.CacheKeyOf(_id), () => _api.GetAsync<BillDetailsResponse>($"bills/{_id}"));
		var value = loaded.Value;

		if (value == null)
		{
			// Without a connection and no copy of this one, the list's copy will do.
			var bill = (await _data.CachedAsync<List<BillResponse>>(BillRoutes.CacheKey))?.FirstOrDefault(b => b.Id == _id);

			if (bill != null)
				value = new BillDetailsResponse(bill, []);
		}

		_notice.Show(loaded.Problem);
		await ShowWaitingAsync();

		if (value == null)
			return;

		Title = value.Bill.Name;
		Draw(value);
	}

	private string Date(DateOnly date) => Display.Date(date, _session.Me?.DateFormat);

	private void Draw(BillDetailsResponse details)
	{
		var b = details.Bill;

		_body.Children.Clear();

		var line = $"{Amounts.Format(b.Amount, b.Currency)} · {b.Frequency.ToString().ToLowerInvariant()}" +
			(b.CategoryName != null ? $" · {b.CategoryName}" : "");

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 14,
			Children =
			{
				Parts.IconTile(BillWords.Icon(b.Type), size: 56, radius: 12),
				new VerticalStackLayout
				{
					Spacing = 4,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						// The name is the top bar's title; the amount and how often come first here.
						new Label { Text = line, Style = Parts.Style("RowTitle") },
						BillWords.State(b)
					}
				}.Column(1)
			}
		});

		// The occurrence waiting to be paid, as the website's green card.
		_body.Children.Add(new Border
		{
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 10 },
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
					new Label { Text = "Next due", FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = Color.FromArgb("#D9FFFFFF") },
					new Label { Text = Date(b.NextDueDate), FontFamily = "MontserratBold", FontSize = 24, TextColor = Colors.White },
					new Label
					{
						Text = $"{BillWords.Type(b.Type)} · paid from {b.AccountName ?? "no account set"}" +
							(b.ReminderDays > 0 ? $" · reminder {b.ReminderDays} day{(b.ReminderDays == 1 ? "" : "s")} before" : ""),
						FontSize = 12,
						TextColor = Color.FromArgb("#D9FFFFFF")
					}
				}
			}
		});

		// What can be done with it.
		if (b.IsActive)
		{
			var pay = new Button { Text = "Mark as paid" };
			pay.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{BillRoutes.Payment}?id={b.Id}");

			var skip = new Button { Text = "Skip this one", Style = Parts.Style("LightButton") };
			skip.Clicked += async (_, _) => await SkipAsync(b);

			_body.Children.Add(pay);
			_body.Children.Add(skip);
		}
		else
		{
			_body.Children.Add(new Label { Text = "This bill is paused. Edit it and turn it on to record payments.", Style = Parts.Style("Secondary") });
		}

		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{BillRoutes.Form}?id={b.Id}");

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(b);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 8,
			Children = { edit, delete.Column(1) }
		});

		_body.Children.Add(History(details));

		if (!string.IsNullOrWhiteSpace(b.Notes))
			_body.Children.Add(new Label { Text = b.Notes, Style = Parts.Style("Secondary") });
	}

	private Border History(BillDetailsResponse details)
	{
		var b = details.Bill;

		var head = new Grid
		{
			Padding = new Thickness(16, 14, 8, 6),
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children = { new Label { Text = "Payment history", Style = Parts.Style("PanelTitle") } }
		};

		if (details.Payments.Count > 0)
			head.Children.Add(Parts.SmallButton("Undo latest", () => UndoAsync(b)).Let(u => u.MinimumHeightRequest = 48).Column(1));

		var rows = new VerticalStackLayout { Children = { head } };

		if (details.Payments.Count == 0)
		{
			rows.Children.Add(new Label
			{
				Text = "No payments yet",
				Style = Parts.Style("Secondary"),
				Margin = new Thickness(16, 4, 16, 16)
			});
		}

		foreach (var p in details.Payments)
		{
			var late = p.PaidDate.DayNumber - p.DueDate.DayNumber;
			var sub = $"Paid {Date(p.PaidDate)}" +
				(late > 0 ? $" · {late} day(s) late" : "") +
				" · " + (p.TransactionId == null ? "not in the ledger" : $"expense from {p.AccountName}") +
				(p.Notes != null ? " · " + p.Notes : "");

			var amount = new Label { Text = Amounts.Format(p.Amount, b.Currency), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Center };

			var row = new Grid
			{
				Padding = new Thickness(16, 12),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					Parts.IconTile(BillWords.Check, Palette.Income, 34),
					new VerticalStackLayout
					{
						Spacing = 2,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label { Text = $"Due {Date(p.DueDate)}", Style = Parts.Style("RowTitle") },
							new Label { Text = sub, Style = Parts.Style("Muted") }
						}
					}.Column(1),
					amount.Column(2)
				}
			};

			// The expense it recorded shows as money out and opens as any other transaction.
			if (p.TransactionId is { } transaction)
			{
				amount.TextColor = Palette.Expense;
				row.OnTap(() => Shell.Current.GoToAsync($"{AppShell.Routes.Transaction}?id={transaction}"));
			}

			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(row);
		}

		return new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows };
	}

	private async Task SkipAsync(BillResponse b)
	{
		if (!await DisplayAlertAsync("Skip this one?", $"Skip the {Date(b.NextDueDate)} occurrence without paying it?", "Skip", "Cancel"))
			return;

		await DoAsync("Not skipped", "Skipped", () => _changes.SendAsync<BillDetailsResponse>(HttpMethod.Post, $"bills/{b.Id}/skip",
			new BillSkipRequest { DueDate = b.NextDueDate },
			$"Skipping {b.Name} due {Date(b.NextDueDate)}", BillRoutes.GroupOf(b.Id)));
	}

	private async Task UndoAsync(BillResponse b)
	{
		if (!await DisplayAlertAsync("Undo the latest payment?",
				"Its expense is removed and the bill becomes due again.", "Undo", "Cancel"))
		{
			return;
		}

		await DoAsync("Not undone", "Payment undone", () => _changes.SendAsync<BillDetailsResponse>(HttpMethod.Post, $"bills/{b.Id}/undo", new { },
			$"Undoing the latest {b.Name} payment", BillRoutes.GroupOf(b.Id)));
	}

	private async Task DoAsync(string failed, string done, Func<Task<ChangeResult<BillDetailsResponse>>> send)
	{
		try
		{
			var result = await send();

			PlanParts.Saved(result.Queued, done);

			if (result.Value != null)
			{
				await _data.LoadAsync(BillRoutes.CacheKeyOf(_id), () => Task.FromResult(result.Value));
				Draw(result.Value);
			}
			else
			{
				await ShowWaitingAsync();
			}
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync(failed, ex.Message, "OK");
		}
	}

	private async Task DeleteAsync(BillResponse b)
	{
		if (!await DisplayAlertAsync($"Delete {b.Name}?", $"Delete the {b.Name} bill?", "Delete", "Cancel"))
			return;

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"bills/{b.Id}", null, $"Deleting {b.Name}", BillRoutes.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			// Paid into the ledger: the website suggests pausing instead.
			await DisplayAlertAsync("Not deleted", ex.Message, "OK");
		}
	}
}
