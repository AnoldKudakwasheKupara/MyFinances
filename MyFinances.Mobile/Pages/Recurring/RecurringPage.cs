using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Regular entries: salary, rent, subscriptions, regular support. What
/// is due waits at the top to be confirmed (as it is or changed) or
/// skipped, with one tap each; nothing is ever recorded on its own. Then
/// what comes in the next week, then every entry.
/// </summary>
public sealed class RecurringPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly RefreshView _refresher;
	private bool _drawn;
	private RecurringPendingResponse? _pending;
	private List<RecurringEntryResponse>? _all;

	public RecurringPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;
		_changes = changes;

		Title = "Regular entries";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, Capture.PendingHelp + " Confirm records it as it is; Change lets you set the amount, date or account first; Skip moves on without recording anything.");

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = PlanParts.FabPadding,
					Spacing = 16,
					Children = { _notice, _busy, _body, _waiting }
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

		Content = Kit.WithFab(_refresher, () => Shell.Current.GoToAsync(RecurringRoutes.Form), "Add a regular entry");

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
		_sync.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await _changes.ShowWaitingAsync(_waiting, RecurringRoutes.Group));
		Amounts.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await DrawAsync());
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (!_drawn)
		{
			_pending = await _data.CachedAsync<RecurringPendingResponse>(RecurringRoutes.PendingKey);
			_all = await _data.CachedAsync<List<RecurringEntryResponse>>(RecurringRoutes.CacheKey);

			if (_all != null)
			{
				_busy.IsVisible = false;
				await DrawAsync();
			}
		}

		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var pending = await _data.LoadAsync(RecurringRoutes.PendingKey, _api.RecurringPendingAsync);
		var all = await _data.LoadAsync(RecurringRoutes.CacheKey, _api.RecurringAsync);

		_busy.IsVisible = false;
		_notice.Show(all.Problem ?? pending.Problem);

		_pending = pending.Value ?? _pending;
		_all = all.Value ?? _all;

		if (_all != null)
			await DrawAsync();

		await _changes.ShowWaitingAsync(_waiting, RecurringRoutes.Group);
	}

	/// <summary>Entries with a confirm or skip still waiting on the phone are not offered again.</summary>
	private async Task<HashSet<int>> HandledAsync()
	{
		var ids = new HashSet<int>();

		foreach (var op in await _changes.WaitingAsync(RecurringRoutes.Group))
		{
			var parts = (op.Path ?? "").Split('/');

			if (parts.Length == 3 && parts[0] == "recurring" && parts[2] is "confirm" or "skip" && int.TryParse(parts[1], out var id))
				ids.Add(id);
		}

		return ids;
	}

	private async Task DrawAsync()
	{
		_drawn = true;
		_body.Children.Clear();

		var all = _all ?? [];

		if (all.Count == 0)
		{
			_body.Children.Add(Empty());
			return;
		}

		var handled = await HandledAsync();
		var due = (_pending?.Due ?? all.Where(r => r.IsDue).ToList()).Where(r => !handled.Contains(r.Id)).ToList();
		var soon = _pending?.ComingUp ?? [];

		if (due.Count > 0)
		{
			_body.Children.Add(new Label { Text = due.Count == 1 ? "1 to confirm" : $"{due.Count} to confirm", Style = Parts.Style("PanelTitle") });

			foreach (var r in due)
				_body.Children.Add(DueCard(r));
		}
		else
		{
			_body.Children.Add(PlanParts.Muted("Nothing waiting to confirm. " + Capture.PendingHelp));
		}

		if (soon.Count > 0)
		{
			_body.Children.Add(new Label { Text = "Coming up this week", Style = Parts.Style("PanelTitle") });
			_body.Children.Add(Card(soon));
		}

		_body.Children.Add(new Label { Text = "All regular entries", Style = Parts.Style("PanelTitle") });
		_body.Children.Add(Card(all));
	}

	private Border DueCard(RecurringEntryResponse r)
	{
		var confirm = Parts.SmallButton("Confirm", () => ConfirmAsync(r));
		var change = Parts.SmallButton("Change", () => Shell.Current.GoToAsync($"{RecurringRoutes.Confirm}?id={r.Id}"));
		var skip = Parts.SmallButton("Skip", () => SkipAsync(r));
		change.Style = Parts.Style("LightButton");
		skip.Style = Parts.Style("LightButton");

		var sub = $"{RecurringParts.When(r, _session.Me?.DateFormat)} · {r.AccountName}";

		if (r.CounterpartyName != null)
			sub += $" · {(r.Type == TransactionType.Income ? "from" : "to")} {r.CounterpartyName}";

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout
			{
				Spacing = 10,
				Children =
				{
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
						ColumnSpacing = 12,
						Children =
						{
							Parts.IconTile(Icons.Repeat, RecurringParts.Ink(r.Type), 34),
							new VerticalStackLayout
							{
								Spacing = 2,
								Children =
								{
									new Label { Text = r.Name, Style = Parts.Style("RowTitle") },
									new Label { Text = sub, Style = Parts.Style("Muted") }
								}
							}.Column(1),
							new Label { Text = RecurringParts.Sign(r), Style = Parts.Style("Amount"), TextColor = RecurringParts.Ink(r.Type) }.Column(2)
						}
					},
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 8,
						Children = { confirm, change.Column(1), skip.Column(2) }
					}
				}
			}
		};
	}

	private Border Card(IEnumerable<RecurringEntryResponse> entries)
	{
		var rows = new VerticalStackLayout();

		foreach (var r in entries)
		{
			if (rows.Children.Count > 0)
				rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			var sub = r.IsActive ? $"{r.Schedule} · next {Display.Date(r.NextDate, _session.Me?.DateFormat)}" : $"{r.Schedule} · paused";
			var id = r.Id;

			rows.Children.Add(new Grid
			{
				Padding = new Thickness(16, 12),
				Opacity = r.IsActive ? 1 : 0.75,
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 12,
				Children =
				{
					Parts.IconTile(Icons.Repeat, RecurringParts.Ink(r.Type), 34),
					new VerticalStackLayout
					{
						Spacing = 2,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label { Text = r.Name, Style = Parts.Style("RowTitle") },
							new Label { Text = sub, Style = Parts.Style("Muted"), LineBreakMode = LineBreakMode.TailTruncation }
						}
					}.Column(1),
					new Label { Text = RecurringParts.Sign(r), Style = Parts.Style("Amount"), TextColor = RecurringParts.Ink(r.Type), VerticalOptions = LayoutOptions.Center }.Column(2)
				}
			}.OnTap(() => Shell.Current.GoToAsync($"{RecurringRoutes.Form}?id={id}")));
		}

		return new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows };
	}

	/// <summary>One tap: recorded as it is, for the date it was due. Waits on the phone without a connection.</summary>
	private async Task ConfirmAsync(RecurringEntryResponse r)
	{
		try
		{
			var result = await _changes.SendAsync<RecurringDone>(HttpMethod.Post, $"recurring/{r.Id}/confirm",
				new RecurringConfirmRequest { Date = r.NextDate, ClientId = Guid.NewGuid() },
				$"Confirm {r.Name} for {r.NextDate:d MMM}", RecurringRoutes.Group);

			if (result.Value is { } done)
			{
				Feedback.WithAction(Amounts.Text(done.Message), "Undo", () => Undo.RunAsync(done.TransactionId, null, r.Name, isNew: true), Capture.UndoSeconds);
				_sync.Kick();
			}
			else
			{
				Feedback.Done(PlanParts.SavedOffline);
			}

			await LoadAsync();
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			await LoadAsync();
		}
	}

	private async Task SkipAsync(RecurringEntryResponse r)
	{
		if (!await DisplayAlertAsync($"Skip {r.Name}?", $"Nothing is recorded for {Display.Date(r.NextDate, _session.Me?.DateFormat)}, and it moves on to the next date.", "Skip", "Keep"))
			return;

		try
		{
			var result = await _changes.SendAsync<RecurringDone>(HttpMethod.Post, $"recurring/{r.Id}/skip",
				new RecurringSkipRequest { Date = r.NextDate },
				$"Skip {r.Name} on {r.NextDate:d MMM}", RecurringRoutes.Group);

			PlanParts.Saved(result.Queued, result.Value?.Message ?? "Skipped");
			await LoadAsync();
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private static Border Empty()
	{
		var add = new Button { Text = "Add a regular entry", Margin = new Thickness(0, 6, 0, 0) };
		add.Clicked += async (_, _) => await Shell.Current.GoToAsync(RecurringRoutes.Form);

		return new Border
		{
			Style = Parts.Style("Card"),
			Padding = new Thickness(24, 28),
			Content = new VerticalStackLayout
			{
				Spacing = 10,
				Children =
				{
					new Label { Text = "No regular entries yet", Style = Parts.Style("PanelTitle"), FontSize = 17, HorizontalTextAlignment = TextAlignment.Center },
					new Label
					{
						Text = "Add your salary, rent, subscriptions or regular support. Each waits for you on its date, to confirm with one tap.",
						Style = Parts.Style("Secondary"),
						HorizontalTextAlignment = TextAlignment.Center
					},
					add
				}
			}
		};
	}
}
