using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One debt: what is outstanding, what has been repaid, its payment
/// history, and recording or removing a payment.
/// </summary>
public sealed class DebtPage : ContentPage, IQueryAttributable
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

	public DebtPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;
		_changes = changes;

		Title = "Debt";
		Kit.AddInfo(this, "What is still outstanding on this debt and what has been repaid. Each payment splits principal from interest: " +
			"principal reduces what is owed, and only interest counts as a cost or earnings.");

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
		_id == 0 ? Task.CompletedTask : _changes.ShowWaitingAsync(_waiting, DebtRoutes.GroupOf(_id));

	private async Task LoadAsync()
	{
		if (_id == 0)
			return;

		var loaded = await _data.LoadAsync(DebtRoutes.CacheKeyOf(_id), () => _api.GetAsync<DebtDetailsResponse>($"debts/{_id}"));
		var value = loaded.Value;

		if (value == null)
		{
			// Without a connection and no copy of this one, the list's copy will do.
			var list = await _data.CachedAsync<DebtsResponse>(DebtRoutes.CacheKey);
			var debt = list?.IOwe.Concat(list.OwedToMe).FirstOrDefault(d => d.Id == _id);

			if (debt != null)
				value = new DebtDetailsResponse(debt, [], [], 0);
		}

		_notice.Show(loaded.Problem);
		await ShowWaitingAsync();

		if (value == null)
			return;

		Title = value.Debt.Description;
		Draw(value);
	}

	private string Date(DateOnly date) => Display.Date(date, _session.Me?.DateFormat);

	private void Draw(DebtDetailsResponse details)
	{
		var d = details.Debt;
		var iOwe = d.Direction == DebtDirection.IOwe;

		_body.Children.Clear();

		// Heading: direction, who and what kind.
		var pills = new HorizontalStackLayout
		{
			Spacing = 6,
			Children = { Parts.Pill(DebtWords.Direction(d.Direction), DebtWords.Ink(d.Direction), iOwe ? ("#FDECEC", "#3A1E1E") : ("#E8F5EE", "#1B2E25")) }
		};

		if (d.IsOverdue)
			pills.Children.Add(Parts.Pill("Overdue", Palette.Expense, ("#FDECEC", "#3A1E1E")));
		else if (d.Status != DebtStatus.Active)
			pills.Children.Add(Parts.Pill(DebtWords.Status(d.Status), Palette.Muted, ("#F1F5F9", "#1E2427")));

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 14,
			Children =
			{
				Parts.IconTile(DebtWords.Icon(d.Direction), DebtWords.Ink(d.Direction), 56, 12),
				new VerticalStackLayout
				{
					Spacing = 4,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						// The description is the top bar's title; who and what kind come first here.
						new Label { Text = $"{d.Counterparty} · {DebtWords.Type(d.Type)}", Style = Parts.Style("RowTitle") },
						pills
					}
				}.Column(1)
			}
		});

		// Outstanding, as the website's green card.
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
					new Label { Text = "Outstanding", FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = Color.FromArgb("#D9FFFFFF") },
					new Label { Text = Amounts.Format(d.Outstanding, d.Currency), FontFamily = "MontserratBold", FontSize = 26, TextColor = Colors.White },
					new Label { Text = $"of {Amounts.Format(d.OriginalAmount, d.Currency)} · {d.Percent:0}% repaid", FontSize = 12, TextColor = Color.FromArgb("#D9FFFFFF") },
					new ProgressBar { Progress = (double)Math.Min(100, d.Percent) / 100, ProgressColor = Colors.White, Margin = new Thickness(0, 8, 0, 0) }
				}
			}
		});

		// Principal, interest and when it is due.
		View Tile(string label, string value, string note) => new Border
		{
			Style = Parts.Style("Card"),
			Padding = new Thickness(14, 12),
			Content = new VerticalStackLayout
			{
				Spacing = 2,
				Children =
				{
					new Label { Text = label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10 },
					new Label { Text = value, FontFamily = "MontserratBold", FontSize = 16 },
					new Label { Text = note, Style = Parts.Style("Secondary") }
				}
			}
		};

		var schedule = d.RepaymentFrequency == null
			? "No fixed schedule"
			: $"{d.RepaymentFrequency} · {(d.RepaymentAmount == null ? "amount not set" : Amounts.Format(d.RepaymentAmount.Value, d.Currency))}";

		var due = Tile("Due", d.DueDate is { } date ? Date(date) : "No date", schedule).Row(1);
		Grid.SetColumnSpan(due, 2);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
			ColumnSpacing = 10,
			RowSpacing = 10,
			Children =
			{
				Tile("Principal repaid", Amounts.Format(d.PrincipalPaid, d.Currency), "reduces what is owed"),
				Tile($"Interest {(iOwe ? "paid" : "received")}", Amounts.Format(d.InterestPaid, d.Currency),
					d.InterestRate == null ? "No rate recorded" : $"{d.InterestRate:0.##}% a year").Column(1),
				due
			}
		});

		// What can be done with it.
		var pay = new Button { Text = iOwe ? "Record a repayment" : "Record a payment received" };
		pay.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{DebtRoutes.Payment}?id={d.Id}");

		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{DebtRoutes.Form}?id={d.Id}");

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(d);

		_body.Children.Add(pay);
		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 8,
			Children = { edit, delete.Column(1) }
		});

		if (d.Status != DebtStatus.Active && d.Outstanding <= 0)
		{
			_body.Children.Add(new Label
			{
				Text = "This debt is settled. Interest-only payments can still be recorded if needed.",
				Style = Parts.Style("Secondary")
			});
		}

		_body.Children.Add(History(details));

		if (!string.IsNullOrWhiteSpace(d.Notes))
			_body.Children.Add(new Label { Text = d.Notes, Style = Parts.Style("Secondary") });
	}

	private Border History(DebtDetailsResponse details)
	{
		var d = details.Debt;
		var iOwe = d.Direction == DebtDirection.IOwe;

		var rows = new VerticalStackLayout
		{
			Children =
			{
				new Grid
				{
					Padding = new Thickness(16, 14, 16, 6),
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					Children =
					{
						new Label { Text = "Payment history", Style = Parts.Style("PanelTitle") },
						new Label { Text = $"Started {Date(d.StartDate)}", Style = Parts.Style("Muted"), VerticalOptions = LayoutOptions.Center }.Column(1)
					}
				}
			}
		};

		if (details.Payments.Count == 0 && details.Opening.Count == 0)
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
			var title = $"{Amounts.Format(p.Principal, d.Currency)} principal" +
				(p.Interest > 0 ? $" + {Amounts.Format(p.Interest, d.Currency)} interest" : "");

			var sub = $"{Date(p.Date)} · " +
				(p.AccountName == null ? "recorded on the debt only" : (iOwe ? "paid from " : "paid into ") + p.AccountName) +
				(p.Notes != null ? " · " + p.Notes : "");

			var remove = new Button
			{
				Text = DebtWords.Xmark,
				FontFamily = "FA",
				FontSize = 13,
				Style = Parts.Style("LightButton"),
				WidthRequest = 48,
				HeightRequest = 48,
				MinimumHeightRequest = 48,
				Padding = 0
			};
			SemanticProperties.SetDescription(remove, $"Remove the payment of {Date(p.Date)}");
			remove.Clicked += async (_, _) => await RemovePaymentAsync(d, p);

			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(new Grid
			{
				Padding = new Thickness(16, 12, 10, 12),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					Parts.IconTile(DebtWords.Repeat, size: 34),
					new VerticalStackLayout
					{
						Spacing = 2,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label { Text = title, Style = Parts.Style("RowTitle") },
							new Label { Text = sub, Style = Parts.Style("Muted") }
						}
					}.Column(1),
					new Label { Text = Amounts.Format(p.Total, d.Currency), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Center }.Column(2),
					remove.Column(3)
				}
			});
		}

		foreach (var t in details.Opening)
		{
			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(new Grid
			{
				Padding = new Thickness(16, 12),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					Parts.IconTile(DebtWords.Flag, Palette.Transfer, 34),
					new VerticalStackLayout
					{
						Spacing = 2,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label { Text = t.Description, Style = Parts.Style("RowTitle") },
							new Label { Text = $"{Date(t.Date)} · {(iOwe ? "arrived in " : "left from ")}{t.AccountName}", Style = Parts.Style("Muted") }
						}
					}.Column(1),
					new Label { Text = Amounts.Format(t.Amount, t.Currency), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Center }.Column(2)
				}
			});
		}

		return new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows };
	}

	private async Task RemovePaymentAsync(DebtResponse d, DebtPaymentResponse p)
	{
		if (!await DisplayAlertAsync("Remove this payment?",
				p.AccountName != null ? "Its ledger entries are removed with it." : "Only the debt changes; nothing was written to the ledger.",
				"Remove", "Keep"))
		{
			return;
		}

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"debts/{d.Id}/payments/{p.Id}", null,
				$"Removing a {Amounts.Format(p.Total, d.Currency)} payment on {d.Description}", DebtRoutes.GroupOf(d.Id));

			await LoadAsync();
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not removed", ex.Message, "OK");
		}
	}

	private async Task DeleteAsync(DebtResponse d)
	{
		if (!await DisplayAlertAsync($"Delete {d.Description}?",
				"Delete this debt, its payments and any ledger entries they made?", "Delete", "Cancel"))
		{
			return;
		}

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"debts/{d.Id}", null, $"Deleting {d.Description}", DebtRoutes.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not deleted", ex.Message, "OK");
		}
	}
}
