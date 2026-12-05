using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>One transaction, its details and its receipt.</summary>
public sealed class TransactionPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };

	private int _id;

	public TransactionPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_changes = changes;
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;

		Title = "Transaction";

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 16,
				Children = { _notice, _body }
			}
		};
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query) =>
		_id = int.Parse(query["id"].ToString()!);

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		TransactionResponse? t = null;

		try
		{
			t = await _api.TransactionAsync(_id);
			_notice.Hide();
		}
		catch (OfflineException ex)
		{
			// Without signal, the copy from a list will do.
			t = (await _data.CachedAsync<PageResponse<TransactionResponse>>("transactions"))?.Items.FirstOrDefault(x => x.Id == _id)
				?? (await _data.CachedAsync<DashboardResponse>("dashboard"))?.Recent.FirstOrDefault(x => x.Id == _id);
			_notice.Show(t == null ? ex.Message : "You're offline. Showing the copy saved on your phone.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}

		if (t != null)
			await DrawAsync(t);
	}

	private async Task DrawAsync(TransactionResponse t)
	{
		var format = _session.Me?.DateFormat;
		var (amount, color) = Display.Amount(t);

		_body.Children.Clear();

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 14,
			Children =
			{
				Parts.IconTile(t.Type.Icon(), color, 56, 12),
				new VerticalStackLayout
				{
					Spacing = 4,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = t.Description, Style = Parts.Style("Heading"), FontSize = 20 },
						Parts.Pill(t.Type.Text(), color, t.Type switch
						{
							TransactionType.Income or TransactionType.DebtIn => ("#E6F5E9", "#16291F"),
							TransactionType.Transfer => ("#E8F0FB", "#1A2638"),
							_ => ("#FFF5F5", "#321B1B")
						})
					}
				}.Column(1)
			}
		});

		_body.Children.Add(new Label { Text = amount, FontFamily = "MontserratBold", FontSize = 30, TextColor = color });

		var details = new VerticalStackLayout { Spacing = 0 };

		void Line(string label, string? value)
		{
			if (string.IsNullOrWhiteSpace(value))
				return;

			if (details.Children.Count > 0)
				details.Children.Add(new BoxView { Style = Parts.Style("Rule"), Margin = new Thickness(0, 10) });

			details.Children.Add(new VerticalStackLayout
			{
				Spacing = 3,
				Children =
				{
					new Label { Text = label.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10 },
					new Label { Text = value, FontSize = 15, FontFamily = "MontserratSemiBold" }
				}
			});
		}

		Line("Date", Display.Date(t.Date, format));
		Line(t.Type == TransactionType.Transfer ? "From account" : "Account", t.AccountName);
		Line("To account", t.ToAccountName);

		if (t.ToAmount != null && t.ToAccountId != null)
		{
			var toCurrency = (await _data.CachedAsync<List<AccountResponse>>("accounts"))?.FirstOrDefault(a => a.Id == t.ToAccountId)?.Currency;
			Line("Amount received", toCurrency == null ? Parts.AmountText(t.ToAmount.Value) : Amounts.Format(t.ToAmount.Value, toCurrency.Value));
		}

		Line("Category", t.CategoryName);
		Line(t.Type is TransactionType.Income or TransactionType.DebtIn ? "Received from" : "Paid to", t.CounterpartyName);

		if (t.Type == TransactionType.Expense)
			Line("Spent by", t.SpenderName ?? MyFinances.Contracts.Household.NotRecorded);

		if (t.ProjectName != null)
			Line("Project", t.ProjectName);

		if (t.ReportingCurrency != null && t.ReportingCurrency != t.Currency)
		{
			Line($"In {t.ReportingCurrency}", t.ReportingAmount == null
				? "No exchange rate recorded yet"
				: "≈ " + Amounts.Format(t.ReportingAmount.Value, t.ReportingCurrency.Value));
		}

		Line("Notes", t.Notes);

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Content = details });

		if (t.Type == TransactionType.Expense && await CoverAsync(t) is { } cover)
			_body.Children.Add(cover);

		if (t.HasReceipt)
			_body.Children.Add(await ReceiptAsync(t));

		if (t.IsLinked)
		{
			var linked = new Notice();
			linked.Show("This entry was made by a bill, debt or savings goal, so it is changed from there.", Icons.Warning);
			_body.Children.Add(linked);

			if (await HistoryAsync(t) is { } linkedHistory)
				_body.Children.Add(linkedHistory);

			return;
		}

		var edit = new Button { Text = "Edit" };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{AppShell.Routes.TransactionForm}?id={t.Id}");

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) =>
		{
			// Back to the list at once, with Undo there for a few seconds.
			await Shell.Current.GoToAsync("..");
			TransactionActions.DeleteWithUndo(_sync, t, restore: () => _sync.Kick());
		};

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 10,
			Children = { delete, edit.Column(1) }
		});

		if (await HistoryAsync(t) is { } history)
			_body.Children.Add(history);
	}

	/// <summary>
	/// "Edit history": how the entry was recorded, then each change (the
	/// field, before and after, how and when), newest first, with Undo
	/// while the last save can still be taken back. Needs a connection.
	/// </summary>
	private async Task<View?> HistoryAsync(TransactionResponse t)
	{
		TransactionHistoryResponse h;

		try
		{
			h = await _api.HistoryAsync(t.Id);
		}
		catch (Exception)
		{
			return null;
		}

		var format = _session.Me?.DateFormat;
		string When(DateTime utc)
		{
			var local = utc.ToLocalTime();
			return $"{Display.Date(DateOnly.FromDateTime(local), format)}, {local:HH:mm}";
		}

		var list = new VerticalStackLayout { Spacing = 0 };

		void Row(string title, string sub)
		{
			if (list.Children.Count > 0)
				list.Children.Add(new BoxView { Style = Parts.Style("Rule"), Margin = new Thickness(0, 8) });

			list.Children.Add(new VerticalStackLayout
			{
				Spacing = 2,
				Children =
				{
					new Label { Text = title, Style = Parts.Style("RowTitle") },
					new Label { Text = sub, Style = Parts.Style("Muted") }
				}
			});
		}

		foreach (var c in h.Changes)
		{
			var masked = c.Field is "Amount" or "ToAmount" && Amounts.Hidden;
			var before = masked ? Amounts.Mask : c.OldValue ?? "empty";
			var after = masked ? Amounts.Mask : c.NewValue ?? "empty";
			Row($"{c.Label}: {before} → {after}", $"{When(c.ChangedAt)} · {Capture.ByText(c.ChangedBy)}");
		}

		Row("Recorded", $"{When(h.CreatedAt)} · {Capture.ByText(h.CreatedBy)}");

		var panel = new VerticalStackLayout
		{
			Spacing = 10,
			Children =
			{
				new Label { Text = "Edit history", Style = Parts.Style("PanelTitle") },
				list
			}
		};

		if (h.CanUndo && !t.IsLinked)
		{
			if (h.UndoText != null)
				panel.Children.Add(new Label { Text = h.UndoText, Style = Parts.Style("Muted") });

			panel.Children.Add(Parts.SmallButton("Undo the last save", async () =>
			{
				try
				{
					var done = await _api.UndoAsync(t.Id);
					Feedback.Done(done.Message);
					_sync.Kick();

					if (done.Deleted)
						await Shell.Current.GoToAsync("..");
					else
						await LoadAsync();
				}
				catch (OfflineException)
				{
					_notice.Show("Undo needs a connection.");
				}
				catch (ApiException ex)
				{
					_notice.Show(ex.Message, Icons.Warning);
				}
			}).Let(b => b.HorizontalOptions = LayoutOptions.Start));
		}

		return new Border { Style = Parts.Style("Card"), Content = panel };
	}

	/// <summary>
	/// When the entry took its line past its limit: "Cover the extra from:"
	/// and what already covers it, with put back and undo. Needs a connection.
	/// </summary>
	private async Task<View?> CoverAsync(TransactionResponse t)
	{
		CoverOffer? offer;

		try
		{
			offer = await _api.GetAsync<CoverOffer>($"plans/cover?transactionId={t.Id}");
		}
		catch (Exception)
		{
			return null;
		}

		if (offer == null || (offer.Extra <= 0 && offer.Existing.Count == 0))
			return null;

		var stack = new VerticalStackLayout { Spacing = 12 };

		if (offer.Extra > 0)
		{
			stack.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Content = new VerticalStackLayout
				{
					Spacing = 8,
					Children =
					{
						new Label { Text = $"{offer.Line} is past its limit", Style = Parts.Style("RowTitle") },
						new Label { Text = $"{offer.Text.TrimEnd(':')} another line, a savings goal or next month's plan, or leave it over. Nothing is blocked either way.", Style = Parts.Style("Secondary") },
						Parts.SmallButton("Choose", async () =>
						{
							if (await CoverParts.ChooseAsync(this, offer, _changes, _notice))
								await LoadAsync();
						}).Let(b => b.HorizontalOptions = LayoutOptions.Start)
					}
				}
			});
		}

		if (CoverParts.Panel(this, offer.Existing, _changes, _notice, LoadAsync, "What covered this", showEntry: false) is { } panel)
			stack.Children.Add(panel);

		return stack;
	}

	/// <summary>A photo shows here; a PDF opens in the phone's own viewer.</summary>
	private async Task<View> ReceiptAsync(TransactionResponse t)
	{
		var panel = new VerticalStackLayout { Spacing = 10 };

		panel.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 10,
			Children =
			{
				new Label { Text = Icons.Paperclip, Style = Parts.Style("Icon") },
				new Label { Text = t.ReceiptFileName, Style = Parts.Style("RowTitle") }.Column(1)
			}
		});

		try
		{
			var receipt = await _api.ReceiptAsync(t.Id);

			if (receipt.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
			{
				panel.Children.Add(new Image
				{
					Source = ImageSource.FromStream(() => new MemoryStream(receipt.Bytes)),
					Aspect = Aspect.AspectFit,
					HeightRequest = 360
				});
			}
			else
			{
				var open = new Button { Text = "Open receipt", Style = Parts.Style("LightButton") };
				open.Clicked += async (_, _) =>
				{
					var path = Path.Combine(FileSystem.CacheDirectory, $"receipt-{t.Id}{Path.GetExtension(receipt.FileName)}");
					await File.WriteAllBytesAsync(path, receipt.Bytes);
					await Launcher.Default.OpenAsync(new OpenFileRequest(t.ReceiptFileName ?? "Receipt", new ReadOnlyFile(path, receipt.ContentType)));
				};
				panel.Children.Add(open);
			}
		}
		catch (Exception ex) when (ex is ApiException or OfflineException)
		{
			panel.Children.Add(new Label
			{
				Text = ex is OfflineException ? "The receipt shows once there's a connection." : ex.Message,
				Style = Parts.Style("Muted")
			});
		}

		return new Border { Style = Parts.Style("Card"), Content = panel };
	}
}
