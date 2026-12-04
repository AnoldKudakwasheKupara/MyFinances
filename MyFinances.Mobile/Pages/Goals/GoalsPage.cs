using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The Save view, as the website's Savings page: the saving rate, what
/// was saved this cycle, this year and in all, the goals in the order
/// planned saving reaches them (with plan and pace dates, both
/// estimates), payday transfers to confirm, extra income to place, the
/// emergency fund and the last twelve cycles. Opens offline from the
/// last copy.
/// </summary>
public sealed class GoalsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _list = new() { Spacing = 14 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private bool _drawn;
	private bool _working;

	public GoalsPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Savings";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "What you save, from the ledger: income received less spending, each pay cycle. " +
			"Planned saving reaches your goals in their order, the first unfunded, unpaused goal first. " +
			"Contributions are never counted as new income. " + Savings.GrowthRule);

		var content = new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children =
			{
				_notice,
				_waiting,
				_busy,
				_list
			}
		};

		Content = Kit.WithFab(PlanParts.Refresher(content, async () =>
		{
			_sync.Kick();
			await LoadAsync();
		}), () => Shell.Current.GoToAsync(PlanRoutes.GoalForm), "New goal");

		_onSent = PlanParts.OnMain(LoadAsync);
		_onChanged = PlanParts.OnMain(() => _changes.ShowWaitingAsync(_waiting, GoalParts.Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_waiting, GoalParts.Group);

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<SavingsResponse>(GoalParts.SavingsKey) is { } cached)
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

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(GoalParts.SavingsKey, () => _api.GetAsync<SavingsResponse>("savings"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } savings)
			Draw(savings);
	}

	private void Draw(SavingsResponse s)
	{
		_drawn = true;
		_list.Children.Clear();

		var format = _session.Me?.DateFormat;
		var c = s.Currency;

		// Sinking funds whose amount is a year old: worth a look.
		if (s.ToReview.Count > 0)
		{
			_list.Children.Add(Banner(Icons.Calendar,
				$"Time for a yearly check: {string.Join(", ", s.ToReview)}. Open each to confirm its amount still fits."));
		}

		// Payday transfers whose day has come wait for one tap; nothing is posted on its own.
		foreach (var t in s.Transfers.Where(t => t.IsDue))
			_list.Children.Add(DueTransfer(t, format));

		// The figures.
		var cycle = s.ThisCycle;
		_list.Children.Add(PlanParts.Hero("Saving rate this cycle",
			cycle.Rate is { } rate ? $"{rate:0.#}%" : "—",
			cycle.Income > 0
				? $"{Amounts.Format(cycle.Saved, c)} saved of {Amounts.Format(cycle.Income, c)} received"
				: "No income received yet this cycle"));

		_list.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Saved this cycle", Amounts.Format(cycle.Saved, c),
				$"{PlanParts.Window(cycle.Start, cycle.End)}", cycle.Saved < 0 ? Palette.Expense : null),
			PlanParts.Stat("Saved this year", Amounts.Format(s.SavedThisYear, c),
				s.RateThisYear is { } yearRate ? $"{yearRate:0.#}% of income" : "No income yet",
				s.SavedThisYear < 0 ? Palette.Expense : null)));

		_list.Children.Add(PlanParts.Stat("Saved so far", Amounts.Format(s.SavedSoFar.Total, c),
			"Goals, savings and investments, each counted once"));

		// How the rate compares with a starting point for the person's situation (4.20).
		if (s.Advice is { } advice)
			_list.Children.Add(SavingAdviceParts.AdviceCard(advice));

		_list.Children.Add(GoalsCard(s, format));

		if (s.PlannedSaving != null)
			_list.Children.Add(SavingAdviceParts.WhatIfCard(c, _api, ApplyWhatIfAsync));

		if (s.Extra is { } extra && (extra.Available > 0 || extra.Allocations.Count > 0))
			_list.Children.Add(ExtraCard(s, extra));

		_list.Children.Add(SavedSoFarCard(s.SavedSoFar));

		if (s.Earmarks is { Count: > 0 } earmarks)
			_list.Children.Add(EarmarksCard(earmarks));

		_list.Children.Add(StartCard(s.LedgerStart, format));
		_list.Children.Add(EmergencyCard(s.Emergency));
		_list.Children.Add(TemplatesCard());

		var upcoming = s.Transfers.Where(t => !t.IsDue).ToList();
		if (upcoming.Count > 0)
			_list.Children.Add(UpcomingCard(upcoming, format));

		_list.Children.Add(TrendCard(s, format));

		if (s.MissingRates.Count > 0)
			_list.Children.Add(PlanParts.Muted($"Left out, with no exchange rate: {string.Join(", ", s.MissingRates)}."));

	}

	// ---------- Pieces ----------

	private static Border Banner(string icon, string text) => new()
	{
		Style = Parts.Style("Card"),
		Padding = new Thickness(14, 12),
		Content = new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(icon, Palette.Bright, 32),
				new Label { Text = text, Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center }.Column(1)
			}
		}
	};

	private Border DueTransfer(PaydayTransfer t, string? format)
	{
		var where = t.FromAccount != null
			? $"from {t.FromAccount}" + (t.ToAccount != null ? $" to {t.ToAccount}" : "")
			: "earmarked, no money moved";

		var confirm = new Button { Text = $"Confirm {Amounts.Format(t.Amount, t.Currency)}" };
		confirm.Clicked += async (_, _) => await ConfirmAsync(t);

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout
			{
				Spacing = 8,
				Children =
				{
					new Label { Text = $"Payday transfer to {t.GoalName}", Style = Parts.Style("RowTitle") },
					PlanParts.Muted($"Due {Display.Date(t.DueDate, format)} · {where}. It waits for you: nothing is posted until you confirm."),
					confirm
				}
			}
		};
	}

	private Border GoalsCard(SavingsResponse s, string? format)
	{
		var c = s.Currency;
		var rows = new VerticalStackLayout { Spacing = 0 };

		rows.Children.Add(new VerticalStackLayout
		{
			Padding = new Thickness(16, 14, 16, 6),
			Spacing = 2,
			Children =
			{
				new Label { Text = "Goals, in order", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted(s.PlannedSaving is { } planned
					? $"Planned saving {Amounts.Format(planned, c)} a month" +
					  (s.SetAside > 0 ? $": {Amounts.Format(s.SetAside, c)} to sinking funds first, {Amounts.Format(s.ForGoals ?? 0, c)} for goals." : ", to the first goal not yet funded.")
					: "No plan this cycle: dates use your pace only.")
			}
		});

		var open = s.Goals.Where(g => g.Status is GoalStatus.Active or GoalStatus.Paused).ToList();
		var closed = s.Goals.Where(g => g.Status is GoalStatus.Achieved or GoalStatus.Cancelled).ToList();

		if (s.Goals.Count == 0)
		{
			var start = new Button { Text = "New goal" };
			start.Clicked += async (_, _) => await Shell.Current.GoToAsync(PlanRoutes.GoalForm);

			rows.Children.Add(new VerticalStackLayout
			{
				Padding = new Thickness(16, 4, 16, 16),
				Spacing = 8,
				Children = { PlanParts.Muted("What are you saving for? Start with an emergency fund, or one of the ideas below."), start }
			});
		}

		for (var i = 0; i < open.Count; i++)
		{
			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(GoalRow(open, i, format));
		}

		foreach (var g in closed)
		{
			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(GoalRow(closed, closed.IndexOf(g), format, movable: false));
		}

		if (open.Count > 0)
		{
			var pace = s.Pace is { } p
				? $"Your pace is {Amounts.Format(p, c)} a cycle, the average saved over the last {s.PaceCycles} cycle{(s.PaceCycles == 1 ? "" : "s")}."
				: "There is no pace yet: it needs a whole cycle saved.";

			rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });
			rows.Children.Add(new Label
			{
				Margin = new Thickness(16, 10, 16, 12),
				Text = $"Dates are estimates. {pace} {Savings.GrowthRule}",
				Style = Parts.Style("Muted")
			});
		}

		return new Border { Style = Parts.Style("Card"), Padding = new Thickness(0, 0, 0, 4), Content = rows };
	}

	private Grid GoalRow(List<GoalResponse> goals, int index, string? format, bool movable = true)
	{
		var g = goals[index];
		var tone = GoalParts.Tone(g.Status);

		var title = new HorizontalStackLayout { Spacing = 8, Children = { new Label { Text = g.Name, Style = Parts.Style("RowTitle"), VerticalOptions = LayoutOptions.Center } } };

		if (GoalParts.KindPill(g.Kind) is { } kind)
			title.Children.Add(kind);

		if (g.Status != GoalStatus.Active)
			title.Children.Add(GoalParts.StatusPill(g.Status));

		var middle = new VerticalStackLayout
		{
			Spacing = 4,
			VerticalOptions = LayoutOptions.Center,
			Children =
			{
				title,
				PlanParts.Detail($"{Amounts.Format(g.Saved, g.Currency)} of {Amounts.Format(g.TargetAmount, g.Currency)} · {g.Percent:0}%"),
				PlanParts.Meter(g.Percent, tone, 6),
				GoalParts.Timeline(g, format)
			}
		};

		var grid = new Grid
		{
			Padding = new Thickness(16, 10, 6, 10),
			Opacity = g.Status is GoalStatus.Cancelled or GoalStatus.Paused ? 0.75 : 1,
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 10,
			Children =
			{
				Parts.IconTile(GoalParts.Glyph(g.Icon), tone, 34).Let(t => t.VerticalOptions = LayoutOptions.Start),
				middle.Column(1)
			}
		};

		middle.OnTap(() => Shell.Current.GoToAsync($"{PlanRoutes.Goal}?id={g.Id}"));

		if (movable)
		{
			var tools = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };

			if (index > 0)
				tools.Children.Add(ToolButton(Icons.ArrowUp, $"Move {g.Name} up", () => MoveAsync(goals, index, -1)));

			if (index < goals.Count - 1)
				tools.Children.Add(ToolButton(Icons.ArrowDown, $"Move {g.Name} down", () => MoveAsync(goals, index, 1)));

			var paused = g.Status == GoalStatus.Paused;
			tools.Children.Add(new Button
			{
				Text = paused ? "Resume" : "Pause",
				Style = Parts.Style("LinkButton"),
				Padding = new Thickness(6, 0),
				MinimumHeightRequest = 40,
				FontSize = 12
			}.Let(b => b.Clicked += async (_, _) => await PauseAsync(g, !paused)));

			grid.Children.Add(tools.Column(2));
		}

		return grid;
	}

	private static Button ToolButton(string glyph, string description, Func<Task> action)
	{
		var button = new Button
		{
			Text = glyph,
			FontFamily = "FA",
			Style = Parts.Style("LinkButton"),
			Padding = 0,
			WidthRequest = 44,
			MinimumHeightRequest = 40
		};

		SemanticProperties.SetDescription(button, description);
		button.Clicked += async (_, _) => await action();
		return button;
	}

	private Border ExtraCard(SavingsResponse s, ExtraIncomeOffer extra)
	{
		var c = extra.Currency;
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "Extra income this cycle", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted($"{Amounts.Format(extra.Extra, c)} came in beyond the plan's income. " +
					(extra.Available > 0
						? $"{Amounts.Format(extra.Available, c)} is still to place: give it to a goal, or leave it as buffer."
						: "All of it has a home."))
			}
		};

		// Goals in the plan currency that are still open can take it.
		var choices = s.Goals.Where(g => g.Status == GoalStatus.Active && g.Currency == c && g.Remaining > 0).ToList();

		if (extra.Available > 0 && extra.Suggested is { Count: > 0 })
			stack.Children.Add(SavingAdviceParts.SplitSection(extra, SplitAsync));

		if (extra.Available > 0)
		{
			var where = new Picker { Title = "Where it goes" };
			foreach (var g in choices)
				where.Items.Add(g.Name);
			where.Items.Add("Leave it as buffer");
			where.SelectedIndex = 0;

			var amount = new Entry { Keyboard = Keyboard.Numeric, Text = Parts.AmountText(extra.Available) };
			var error = Parts.ErrorLabel();
			var place = new Button { Text = "Place it" };

			place.Clicked += async (_, _) =>
			{
				if (!Parts.TryAmount(amount.Text, out var value) || value <= 0 || value > extra.Available)
				{
					error.Show($"Enter up to {Amounts.Format(extra.Available, c)}.");
					return;
				}

				error.Show(null);
				var goal = where.SelectedIndex >= 0 && where.SelectedIndex < choices.Count ? choices[where.SelectedIndex] : null;
				await AllocateAsync(goal, value, c);
			};

			stack.Children.Add(Parts.Field("Where it goes", where));
			stack.Children.Add(Parts.Field("Amount", amount, error: error));
			stack.Children.Add(place);
		}

		foreach (var a in extra.Allocations)
		{
			stack.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					PlanParts.Detail($"{Amounts.Format(a.Amount, a.Currency)} to {a.Where}").Let(l => l.VerticalOptions = LayoutOptions.Center),
					Parts.SmallButton("Undo", () => UndoAllocationAsync(a)).Column(1)
				}
			});
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	/// <summary>Each account's money set aside per goal, what is not set aside, and any overrun.</summary>
	private static Border EarmarksCard(IReadOnlyList<AccountEarmarks> earmarks)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 10,
			Children =
			{
				new Label { Text = "Set aside in your accounts", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted("Money held for a goal stays in its account. Here is what each account holds for goals, and what is free.")
			}
		};

		foreach (var a in earmarks)
		{
			string M(decimal v) => Amounts.Format(v, a.Currency);

			var rows = new VerticalStackLayout { Spacing = 4 };
			rows.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					new Label { Text = a.Account, Style = Parts.Style("RowTitle") },
					new Label { Text = M(a.Balance), Style = Parts.Style("Amount") }.Column(1)
				}
			});

			foreach (var g in a.Goals)
				rows.Children.Add(Line($"For {g.Goal}", M(g.Amount), null));

			rows.Children.Add(Line("Not set aside", M(a.NotSetAside), null));

			if (a.OverBy > 0)
				rows.Children.Add(Line("Goals go past the balance by", M(a.OverBy), Palette.Warning));

			rows.Children.Add(PlanParts.Muted(Amounts.Text(a.Text)));
			stack.Children.Add(rows);
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };

		static Grid Line(string label, string amount, Color? colour)
		{
			var name = new Label { Text = label, Style = Parts.Style("Secondary") };
			var value = new Label { Text = amount, Style = Parts.Style("Secondary"), HorizontalTextAlignment = TextAlignment.End };

			if (colour != null)
			{
				name.TextColor = colour;
				value.TextColor = colour;
			}

			return new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children = { name, value.Column(1) }
			};
		}
	}

	/// <summary>The ledger start date, if set, and the way to the starting position.</summary>
	private static Border StartCard(DateOnly? ledgerStart, string? format)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "Starting position", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted(ledgerStart is { } start
					? $"Your records count from {Display.Date(start, format)}. {StartingPosition.LedgerStartHelp}"
					: "Where your money stood when you began: balances, what goals already had, investments and who owes whom."),
				Parts.SmallButton(ledgerStart == null ? "Set your starting position" : "Change your starting position",
					() => Shell.Current.GoToAsync(AppShell.Routes.Start))
			}
		};

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border SavedSoFarCard(SavedSoFar saved)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "Saved so far", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted("A goal whose money sits in a savings or investment account is inside that account's balance, so it is shown there and not added again.")
			}
		};

		foreach (var part in saved.Parts)
		{
			stack.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					new VerticalStackLayout
					{
						Spacing = 2,
						Children =
						{
							new Label { Text = part.Name, Style = Parts.Style("RowTitle") },
							PlanParts.Muted(part.Earmarked > 0
								? $"{part.Note} {Amounts.Format(part.Earmarked, saved.Currency)} of it is for goals."
								: part.Note)
						}
					},
					new Label { Text = Amounts.Format(part.Amount, saved.Currency), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Start }.Column(1)
				}
			});
		}

		stack.Children.Add(new BoxView { Style = Parts.Style("Rule") });
		stack.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				new Label { Text = "Total", Style = Parts.Style("RowTitle") },
				new Label { Text = Amounts.Format(saved.Total, saved.Currency), FontFamily = "MontserratBold", FontSize = 15 }.Column(1)
			}
		});

		if (saved.MissingRates.Count > 0)
			stack.Children.Add(PlanParts.Muted($"Left out, with no exchange rate: {string.Join(", ", saved.MissingRates)}."));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border EmergencyCard(EmergencyFund e)
	{
		var c = e.Currency;
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children = { new Label { Text = "Emergency fund", Style = Parts.Style("PanelTitle") } }
		};

		var basis = e.Essentials > 0
			? $"Your plan's essentials come to {Amounts.Format(e.Essentials, c)} a month, so {e.CoverMonths} months is {Amounts.Format(e.SuggestedTarget, c)}."
			: "Plan your needs, household and debt repayment lines to see a suggested target.";

		if (e.GoalId is { } id)
		{
			stack.Children.Add(PlanParts.Muted(e.MonthsOfCover is { } months
				? $"{e.Name} holds {Amounts.Format(e.Saved ?? 0, c)}: about {months:0.#} months of essentials. {basis}"
				: $"{e.Name} holds {Amounts.Format(e.Saved ?? 0, c)}. {basis}"));
			stack.Children.Add(Parts.SmallButton("Open it", () => Shell.Current.GoToAsync($"{PlanRoutes.Goal}?id={id}")));
		}
		else
		{
			stack.Children.Add(PlanParts.Muted($"Money for the unexpected, filled before other goals. {basis}"));

			var start = new Button { Text = "Start an emergency fund" };
			start.Clicked += async (_, _) => await Shell.Current.GoToAsync(
				$"{PlanRoutes.GoalForm}?kind={GoalKind.Emergency}&target={Parts.AmountText(e.SuggestedTarget)}");
			stack.Children.Add(start);
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border TemplatesCard()
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 6,
			Children =
			{
				new Label { Text = "Sinking funds", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted("For costs that come round: each cycle sets aside what remains ÷ the months left, before other goals.")
			}
		};

		foreach (var t in Savings.Templates)
		{
			stack.Children.Add(new Grid
			{
				Padding = new Thickness(0, 4),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
				ColumnSpacing = 12,
				Children =
				{
					Parts.IconTile(GoalParts.Glyph(t.Icon), size: 32),
					new VerticalStackLayout
					{
						Spacing = 0,
						VerticalOptions = LayoutOptions.Center,
						Children = { new Label { Text = t.Name, Style = Parts.Style("RowTitle") }, PlanParts.Muted(t.Hint) }
					}.Column(1)
				}
			}.OnTap(() => Shell.Current.GoToAsync($"{PlanRoutes.GoalForm}?template={t.Key}")));
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border UpcomingCard(List<PaydayTransfer> transfers, string? format)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 6,
			Children = { new Label { Text = "Payday transfers", Style = Parts.Style("PanelTitle") } }
		};

		foreach (var t in transfers)
		{
			stack.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					PlanParts.Detail($"{t.GoalName} · {Display.Date(t.DueDate, format)}"),
					PlanParts.Detail(Amounts.Format(t.Amount, t.Currency)).Column(1)
				}
			});
		}

		stack.Children.Add(PlanParts.Muted("Each waits for you to confirm it on the day."));
		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border TrendCard(SavingsResponse s, string? format)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "Saving by cycle", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted("Income received less spending, from the ledger. Transfers between your accounts are neither.")
			}
		};

		if (s.Trend.Count == 0)
			stack.Children.Add(PlanParts.Muted("Nothing recorded yet."));

		foreach (var cycle in s.Trend.Reverse())
		{
			var rate = cycle.Rate is { } r ? $"{r:0.#}%" : "—";

			stack.Children.Add(new VerticalStackLayout
			{
				Spacing = 3,
				Children =
				{
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
						Children =
						{
							PlanParts.Detail(PlanParts.Window(cycle.Start, cycle.End) + (cycle.IsRunning ? " · so far" : "")),
							PlanParts.Detail($"{Amounts.Format(cycle.Saved, s.Currency)} · {rate}", cycle.Saved < 0 ? Palette.Expense : null).Column(1)
						}
					},
					PlanParts.Meter(Math.Max(0, cycle.Rate ?? 0), cycle.Saved < 0 ? Palette.Expense : Palette.Income, 5)
				}
			});
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	// ---------- Changes ----------

	private async Task RunAsync(Func<Task<bool>> change)
	{
		if (_working)
			return;

		_working = true;

		try
		{
			// Sent: draw it as the website now has it. Queued: show it waiting.
			if (await change())
				await LoadAsync();
			else
				await _changes.ShowWaitingAsync(_waiting, GoalParts.Group);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_working = false;
		}
	}

	private Task MoveAsync(List<GoalResponse> goals, int index, int step) => RunAsync(async () =>
	{
		var ids = goals.Select(g => g.Id).ToList();
		(ids[index], ids[index + step]) = (ids[index + step], ids[index]);

		var moved = goals[index];
		var result = await _changes.SendAsync<List<GoalResponse>>(HttpMethod.Put, "goals/order", new GoalOrderRequest { Ids = ids },
			$"Moving {moved.Name} {(step < 0 ? "up" : "down")}", GoalParts.Group);

		return !result.Queued;
	});

	private Task PauseAsync(GoalResponse g, bool pause) => RunAsync(async () =>
	{
		var result = await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Post, $"goals/{g.Id}/{(pause ? "pause" : "resume")}", null,
			$"{(pause ? "Pausing" : "Resuming")} {g.Name}", GoalParts.Group);

		PlanParts.Saved(result.Queued, result.Value?.Message ?? (pause ? $"{g.Name} paused" : $"{g.Name} resumed"));
		return !result.Queued;
	});

	private Task ConfirmAsync(PaydayTransfer t) => RunAsync(async () =>
	{
		var request = new BillPaymentRequest { DueDate = t.DueDate, PaidDate = PlanParts.Today, Amount = t.Amount };
		var sent = await _changes.SendAsync(HttpMethod.Post, $"bills/{t.BillId}/pay", request,
			$"Payday transfer of {Amounts.Format(t.Amount, t.Currency)} to {t.GoalName}", GoalParts.Group);

		PlanParts.Saved(!sent, $"{Amounts.Format(t.Amount, t.Currency)} put towards {t.GoalName}");
		return sent;
	});

	private Task AllocateAsync(GoalResponse? goal, decimal amount, Currency currency) => RunAsync(async () =>
	{
		var where = goal?.Name ?? "buffer";
		var result = await _changes.SendAsync<SavingsResponse>(HttpMethod.Post, "savings/allocations",
			new IncomeAllocationRequest { GoalId = goal?.Id, Amount = amount },
			$"Extra income of {Amounts.Format(amount, currency)} to {where}", GoalParts.Group);

		PlanParts.Saved(result.Queued, goal != null ? $"{Amounts.Format(amount, currency)} put towards {goal.Name}" : "Left as buffer");
		return !result.Queued;
	});

	private Task SplitAsync(SplitRequest request) => RunAsync(async () =>
	{
		var result = await _changes.SendAsync<SavingsChanged>(HttpMethod.Post, "savings/split", request,
			"Splitting extra income", GoalParts.Group);

		PlanParts.Saved(result.Queued, result.Value?.Message ?? "Extra income placed");
		return !result.Queued;
	});

	private Task ApplyWhatIfAsync(decimal extra) => RunAsync(async () =>
	{
		var result = await _changes.SendAsync<SavingsChanged>(HttpMethod.Post, "savings/what-if", new WhatIfRequest { Extra = extra },
			"Saving more from next cycle", GoalParts.Group);

		PlanParts.Saved(result.Queued, result.Value?.Message ?? "Plan changed from next cycle");
		return !result.Queued;
	});

	private Task UndoAllocationAsync(IncomeAllocationResponse a) => RunAsync(async () =>
	{
		return await _changes.SendAsync(HttpMethod.Delete, $"savings/allocations/{a.Id}", null,
			$"Undoing {Amounts.Format(a.Amount, a.Currency)} to {a.Where}", GoalParts.Group);
	});
}
