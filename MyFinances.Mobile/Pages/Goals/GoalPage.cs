using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One savings goal: what is saved, what is left, what each month
/// needs, and every contribution and withdrawal, as the website's goal
/// page. Adding or withdrawing opens its own form.
/// </summary>
public sealed class GoalPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly Action _onSent;
	private readonly Action _onChanged;

	private int _id;

	public GoalPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Savings goal";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddInfo(this, "What is saved towards this goal, what is left, and what each month needs to reach it on time. " +
			"A contribution can move money between accounts or just earmark money already in the goal's account.");

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _waiting, _body }
		}, async () =>
		{
			_sync.Kick();
			await LoadAsync();
		});

		_onSent = PlanParts.OnMain(LoadAsync);
		_onChanged = PlanParts.OnMain(() => _changes.ShowWaitingAsync(_waiting, GoalParts.GoalGroup(_id)));
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_waiting, GoalParts.GoalGroup(_id));
		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_sync.Sent -= _onSent;
		_sync.Changed -= _onChanged;
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(GoalParts.CacheKey(_id), () => _api.GetAsync<GoalDetailResponse>($"goals/{_id}"));
		var detail = loaded.Value;

		// Without a connection and no copy of this one, the list's copy shows the progress.
		if (detail == null && (await GoalParts.CachedAsync(_data, _id)) is { } goal)
			detail = new GoalDetailResponse(goal, []);

		_notice.Show(loaded.Problem);

		if (detail != null)
			await DrawAsync(detail);
	}

	private async Task DrawAsync(GoalDetailResponse detail)
	{
		var g = detail.Goal;
		var format = _session.Me?.DateFormat;

		Title = g.Name;
		_body.Children.Clear();

		// The name is the top bar's; beside the icon go its status and where the money is kept.
		var heading = new VerticalStackLayout
		{
			Spacing = 6,
			VerticalOptions = LayoutOptions.Center
		};

		var status = new HorizontalStackLayout { Spacing = 8, Children = { GoalParts.StatusPill(g.Status) } };

		if (GoalParts.KindPill(g.Kind) is { } kind)
			status.Children.Add(kind);

		if (g.AccountName != null)
			status.Children.Add(new Label { Text = $"Kept in {g.AccountName}", Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center });

		heading.Children.Add(status);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 14,
			Children = { Parts.IconTile(GoalParts.Glyph(g.Icon), size: 56, radius: 12), heading.Column(1) }
		});

		if (!string.IsNullOrWhiteSpace(g.Description))
			_body.Children.Add(new Label { Text = g.Description, Style = Parts.Style("Secondary") });

		// Figures, as the website's stat cards.
		_body.Children.Add(PlanParts.Hero("Saved", Amounts.Format(g.Saved, g.Currency),
			$"{g.Percent:0.#}% of {Amounts.Format(g.TargetAmount, g.Currency)}"));

		_body.Children.Add(PlanParts.Meter(g.Percent, GoalParts.Tone(g.Status)));

		var still = PlanParts.Stat("Still to save", Amounts.Format(g.Remaining, g.Currency),
			g.TargetDate is { } by ? "Target " + Display.Date(by, format) : "No target date");

		if (g.Kind == GoalKind.SinkingFund)
		{
			_body.Children.Add(PlanParts.Pair(still, PlanParts.Stat("Set aside each month",
				g.MonthlySetAside is { } each ? Amounts.Format(each, g.Currency) : "—",
				g.DueDate is { } due ? (g.PastDue ? "Past due " : "Due ") + Display.Date(due, format) : "No due date",
				g.PastDue ? Palette.Expense : null)));
		}
		else
		{
			_body.Children.Add(g.MonthlyNeeded is { } monthly
				? (View)PlanParts.Pair(still, PlanParts.Stat("Needed each month", Amounts.Format(monthly, g.Currency), "to reach it on time"))
				: still);
		}

		// When it is reached, two ways, both estimates.
		if (g.Kind != GoalKind.SinkingFund && g.Timeline is { } t && g.Status is GoalStatus.Active or GoalStatus.Paused)
		{
			_body.Children.Add(PlanParts.Pair(
				PlanParts.Stat("At the plan", t.PlanDate is { } plan ? Display.Date(plan, format) : "—", t.PlanText, t.PlanReachable ? null : Palette.Expense),
				PlanParts.Stat("At your pace", t.PaceDate is { } pace ? Display.Date(pace, format) : "—", t.PaceText, t.PaceReachable ? null : Palette.Expense)));
			_body.Children.Add(PlanParts.Muted(Amounts.Text(t.Assumption)));
		}

		// The emergency fund in months of essential spending; it falls visibly when it is used.
		if (g.Kind == GoalKind.Emergency && g.MonthsOfCover is { } cover)
		{
			_body.Children.Add(PlanParts.Stat("Months of cover", $"{cover:0.#}",
				$"Of planned essentials{(g.CoverMonths is { } aim ? $", aiming for {aim}" : "")}",
				g.CoverMonths is { } target && cover < target ? Palette.Warning : null));
		}

		if (g.Drawn > 0)
		{
			_body.Children.Add(PlanParts.Muted($"{Amounts.Format(g.Drawn, g.Currency)} was taken from this goal to cover spending and not yet put back.",
				Palette.Warning));
		}

		_body.Children.Add(PlanParts.Muted(Savings.GrowthRule));

		// A sinking fund's yearly check.
		if (g.NeedsReview)
		{
			_body.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Content = new VerticalStackLayout
				{
					Spacing = 8,
					Children =
					{
						new Label { Text = "Does this amount still fit?", Style = Parts.Style("RowTitle") },
						PlanParts.Muted("It has been a year since it was set. Edit the target if prices have moved, or confirm it still fits."),
						Parts.SmallButton("It still fits", () => ReviewedAsync(g))
					}
				}
			});
		}

		// What can be done with it.
		var contribute = new Button { Text = "Add or withdraw" };
		contribute.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{PlanRoutes.GoalContribution}?id={g.Id}");

		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{PlanRoutes.GoalForm}?id={g.Id}");

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(g);

		_body.Children.Add(contribute);

		if (g.Status is GoalStatus.Active or GoalStatus.Paused)
		{
			var paused = g.Status == GoalStatus.Paused;
			var pause = new Button { Text = paused ? "Resume" : "Pause", Style = Parts.Style("LightButton") };
			pause.Clicked += async (_, _) => await PauseAsync(g, !paused);
			_body.Children.Add(pause);
		}

		_body.Children.Add(PlanParts.Pair(edit, delete));

		if (g.Status is GoalStatus.Active or GoalStatus.Paused)
			_body.Children.Add(await PaydayAsync(g, format));

		// Spending this goal paid for: date, entry and reason, with put back and undo.
		if (CoverParts.Panel(this, detail.Drawdowns, _changes, _notice, LoadAsync, "Used to cover spending") is { } covers)
			_body.Children.Add(covers);

		_body.Children.Add(History(detail, format));

		if (detail.TargetChanges is { Count: > 0 } changes)
			_body.Children.Add(TargetChanges(g, changes, format));
	}

	private Border History(GoalDetailResponse detail, string? format)
	{
		var g = detail.Goal;
		var count = detail.Contributions.Count;
		var rows = new VerticalStackLayout();

		rows.Children.Add(new Grid
		{
			Padding = new Thickness(16, 14, 16, 6),
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				new Label { Text = "History", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted($"{count} entr{(count == 1 ? "y" : "ies")}").Column(1)
			}
		});

		if (count == 0)
		{
			rows.Children.Add(new VerticalStackLayout
			{
				Padding = new Thickness(16, 4, 16, 16),
				Spacing = 2,
				Children =
				{
					new Label { Text = "Nothing put aside yet", Style = Parts.Style("RowTitle") },
					PlanParts.Muted("Add your first contribution with Add or withdraw.")
				}
			});
		}

		foreach (var c in detail.Contributions)
		{
			var inflow = c.Amount >= 0;
			var color = inflow ? Palette.Income : Palette.Expense;
			var where = c.IsOpening ? "before your records began"
				: c.MovedMoney ? $"transfer {c.FromAccountName} → {c.ToAccountName}" : "earmarked, no money moved";
			var sub = $"{Display.Date(c.Date, format)} · {where}" + (c.Notes != null ? $" · {c.Notes}" : "");

			var remove = new Button
			{
				Text = Icons.Close,
				FontFamily = "FA",
				Style = Parts.Style("LinkButton"),
				Padding = 0,
				WidthRequest = 48,
				MinimumHeightRequest = 48,
				VerticalOptions = LayoutOptions.Center
			};
			SemanticProperties.SetDescription(remove, inflow ? "Remove this contribution" : "Remove this withdrawal");
			remove.Clicked += async (_, _) => await RemoveAsync(g, c);

			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(new Grid
			{
				Padding = new Thickness(16, 10, 6, 10),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					Parts.IconTile(inflow ? PlanParts.PlusGlyph : PlanParts.Minus, color, 34),
					new VerticalStackLayout
					{
						Spacing = 2,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label
							{
								Text = c.IsOpening ? "Already saved" : c.DrawdownId != null ? "Covered spending" : inflow ? "Contribution" : "Withdrawal",
								Style = Parts.Style("RowTitle")
							},
							new Label { Text = sub, Style = Parts.Style("Muted"), LineBreakMode = LineBreakMode.WordWrap }
						}
					}.Column(1),
					new Label { Text = Amounts.Signed(c.Amount, g.Currency), Style = Parts.Style("Amount"), TextColor = color }.Column(2),
					remove.Column(3)
				}
			});
		}

		return new Border { Style = Parts.Style("Card"), Padding = new Thickness(0, 0, 0, 4), Content = rows };
	}

	/// <summary>
	/// Pay yourself first: a transfer to this goal on payday, set up like
	/// a bill. It waits to be confirmed each time and is never posted on
	/// its own.
	/// </summary>
	private async Task<Border> PaydayAsync(GoalResponse g, string? format)
	{
		var accounts = (await _data.LoadAsync("accounts", () => _api.GetAsync<List<AccountResponse>>("accounts"))).Value ?? [];
		// Money can only move into the goal's own account; without one the transfer earmarks.
		var from = g.AccountId != null ? GoalParts.MoveChoices(g, accounts) : [];

		var amount = new Entry { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
		var account = new Picker { Title = "From" };
		account.Items.Add("No money moves (earmark only)");
		foreach (var a in from)
			account.Items.Add(a.Name);
		account.SelectedIndex = 0;

		var date = new DatePicker { Format = "dd MMM yyyy", Date = DateTime.Today };
		var frequencies = new[] { Frequency.Monthly, Frequency.Weekly };
		var often = new Picker { Title = "How often" };
		foreach (var f in frequencies)
			often.Items.Add(f.ToString());
		often.SelectedIndex = 0;

		var error = Parts.ErrorLabel();
		var save = new Button { Text = g.PaydayBillId == null ? "Set it up" : "Save changes" };

		save.Clicked += async (_, _) =>
		{
			if (!Parts.TryAmount(amount.Text, out var value) || value < 0.01m)
			{
				error.Show("Enter an amount above zero.");
				return;
			}

			error.Show(null);
			await SetUpPaydayAsync(g, new PaydayTransferRequest
			{
				Amount = value,
				FromAccountId = account.SelectedIndex > 0 ? from[account.SelectedIndex - 1].Id : null,
				NextDueDate = DateOnly.FromDateTime(date.Date ?? DateTime.Today),
				Frequency = frequencies[Math.Max(0, often.SelectedIndex)]
			});
		};

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout
			{
				Spacing = 6,
				Children =
				{
					new Label { Text = "Pay yourself first", Style = Parts.Style("PanelTitle") },
					PlanParts.Muted(g.PaydayBillId == null
						? "A transfer to this goal on payday. It waits on the Savings screen and in your bills for you to confirm with one tap; nothing is posted on its own."
						: "This goal has a payday transfer. Change it here; confirm each one on the Savings screen, or remove it from your bills."),
					Parts.Field("Amount", amount, error: error),
					Parts.Field("From", account, g.AccountId == null ? "This goal has no account of its own, so nothing moves: the transfer earmarks money already held." : null),
					Parts.Field("Next payday", new Border { Style = Parts.Style("Field"), Content = date }),
					Parts.Field("How often", often),
					save
				}
			}
		};
	}

	private static Border TargetChanges(GoalResponse g, IReadOnlyList<GoalTargetChangeResponse> changes, string? format)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 6,
			Children = { new Label { Text = "Earlier targets", Style = Parts.Style("PanelTitle") } }
		};

		foreach (var c in changes)
		{
			var dates = c.OldDate != c.NewDate
				? $" · date {(c.OldDate is { } o ? Display.Date(o, format) : "none")} → {(c.NewDate is { } n ? Display.Date(n, format) : "none")}"
				: "";

			stack.Children.Add(PlanParts.Detail(
				$"{Display.Date(c.ChangedOn, format)}: {Amounts.Format(c.OldTarget, g.Currency)} → {Amounts.Format(c.NewTarget, g.Currency)}{dates}"));
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private async Task SendAsync(string path, object? body, string summary, string done)
	{
		try
		{
			var result = await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Post, path, body, summary, GoalParts.Group);
			PlanParts.Saved(result.Queued, result.Value?.Message ?? done);

			if (result.Value is { } detail)
				await DrawAsync(detail);
			else
				await _changes.ShowWaitingAsync(_waiting, GoalParts.GoalGroup(_id));
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private Task PauseAsync(GoalResponse g, bool pause) =>
		SendAsync($"goals/{g.Id}/{(pause ? "pause" : "resume")}", null, $"{(pause ? "Pausing" : "Resuming")} {g.Name}",
			pause ? $"{g.Name} paused" : $"{g.Name} resumed");

	private Task ReviewedAsync(GoalResponse g) =>
		SendAsync($"goals/{g.Id}/reviewed", null, $"{g.Name} still fits", "Checked for another year");

	private async Task SetUpPaydayAsync(GoalResponse g, PaydayTransferRequest request)
	{
		try
		{
			var result = await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Put, $"goals/{g.Id}/payday", request,
				$"Payday transfer to {g.Name}", GoalParts.Group);
			PlanParts.Saved(result.Queued, result.Value?.Message ?? "Payday transfer set up");

			if (result.Value is { } detail)
				await DrawAsync(detail);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task RemoveAsync(GoalResponse g, GoalContributionResponse c)
	{
		if (!await DisplayAlertAsync("Remove this entry?",
				c.MovedMoney ? "The transfer it recorded is removed too." : "Nothing else changes.",
				"Remove", "Cancel"))
		{
			return;
		}

		try
		{
			var what = c.Amount >= 0 ? "contribution" : "withdrawal";
			var result = await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Delete, $"goals/{g.Id}/contributions/{c.Id}", null,
				$"Removing a {what} of {Amounts.Format(Math.Abs(c.Amount), g.Currency)} from {g.Name}", GoalParts.GoalGroup(g.Id));

			if (result.Value is { } detail)
				await DrawAsync(detail);
			else
				await _changes.ShowWaitingAsync(_waiting, GoalParts.GoalGroup(g.Id));
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task DeleteAsync(GoalResponse g)
	{
		if (!await DisplayAlertAsync($"Delete the {g.Name} goal and its history?",
				"A goal whose money moved between accounts can't be deleted until those entries are removed; mark it cancelled to keep the history.",
				"Delete", "Cancel"))
		{
			return;
		}

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"goals/{g.Id}", null, $"Deleting the {g.Name} goal", GoalParts.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
