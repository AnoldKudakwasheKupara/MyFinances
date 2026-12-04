using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Where the monthly plan's screens live. (PlanRoutes is the budgets' and goals'.)</summary>
public static class MonthPlanRoutes
{
	public const string Month = "plan-month";
	public const string Form = "plan-form";
}

/// <summary>Pieces the plan's screens, More and the dashboard share.</summary>
public static class MonthPlanParts
{
	/// <summary>The outbox group for changes to the plan.</summary>
	public const string Group = "plans";

	/// <summary>This cycle's month view, kept for offline use; other cycles are kept by date.</summary>
	public const string CacheKey = "plan-month";

	/// <summary>The plan and its versions, for the editor.</summary>
	public const string OverviewKey = "plans";

	public const string CircleCheck = "";
	public const string Triangle = "";
	public const string ChevronLeft = "";

	public static Color Ink(PlanVerdict verdict) => verdict switch
	{
		PlanVerdict.OnTrack => Palette.Income,
		PlanVerdict.AtRisk => Palette.Warning,
		_ => Palette.Expense
	};

	public static string Glyph(PlanVerdict verdict) => verdict switch
	{
		PlanVerdict.OnTrack => CircleCheck,
		PlanVerdict.AtRisk => Icons.Warning,
		_ => Triangle
	};

	/// <summary>A line's badge as a verdict: on track, heading over or stretch (amber), over (red).</summary>
	public static PlanVerdict Tone(PlanMonthLine line) =>
		line.Status == PlanLineStatus.Over ? PlanVerdict.OffPlan
		: line.Status == PlanLineStatus.Stretch || line.ProjectedStatus is PlanLineStatus.Over or PlanLineStatus.Stretch ? PlanVerdict.AtRisk
		: PlanVerdict.OnTrack;

	/// <summary>The status in words after its icon, so it never rests on colour alone.</summary>
	public static HorizontalStackLayout Status(string text, PlanVerdict tone) => new()
	{
		Spacing = 6,
		Children =
		{
			new Label { Text = Glyph(tone), FontFamily = "FA", FontSize = 13, TextColor = Ink(tone), VerticalOptions = LayoutOptions.Center },
			new Label { Text = text, FontFamily = "MontserratSemiBold", FontSize = 13, TextColor = Ink(tone), VerticalOptions = LayoutOptions.Center }
		}
	};

	public static string Days(int days) => days == 1 ? "1 day left" : $"{days} days left";
}

/// <summary>
/// The monthly plan for one cycle, as the website's month view: the
/// verdict and why, what is left to spend, saving and income, then
/// every line with its bar and status. Opens offline from the last copy.
/// </summary>
public sealed class MonthPlanPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly Label _cycle = new() { FontFamily = "MontserratBold", FontSize = 15, VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center };
	private readonly Button _previous;
	private readonly Button _next;
	private readonly Button _thisCycle;
	private readonly Grid _controls;
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private readonly Action _onAmounts;
	private readonly ToolbarItem _eye = new() { Order = ToolbarItemOrder.Primary };

	private DateOnly? _shown;
	private PlanMonthResponse? _month;
	private bool _drawn;

	public MonthPlanPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Monthly plan";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Your plan for each cycle, from payday to the day before the next. " +
			"Planned saving is the income you can count on less your lines; it is worked out, never typed. " +
			"Projections are estimates at the pace so far. Spending in other currencies is converted at the rate of its own date.");

		_previous = new Button { Text = MonthPlanParts.ChevronLeft, FontFamily = "FA", Style = Parts.Style("LightButton"), WidthRequest = 48, Padding = 0 };
		_previous.Clicked += async (_, _) => { if (_month != null) { _shown = _month.Previous; await LoadAsync(); } };
		SemanticProperties.SetDescription(_previous, "Previous cycle");

		_next = new Button { Text = Icons.ChevronRight, FontFamily = "FA", Style = Parts.Style("LightButton"), WidthRequest = 48, Padding = 0 };
		_next.Clicked += async (_, _) => { if (_month?.Next is { } next) { _shown = next; await LoadAsync(); } };
		SemanticProperties.SetDescription(_next, "Next cycle");

		_thisCycle = Parts.SmallButton("This cycle", async () => { _shown = null; await LoadAsync(); });
		_thisCycle.HorizontalOptions = LayoutOptions.Center;

		_controls = new Grid
		{
			IsVisible = false,
			RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			Children = { _previous, _cycle.Column(1), _next.Column(2), _thisCycle.Row(1).SpanColumns(3) }
		};

		_eye.Clicked += (_, _) => Amounts.Toggle();
		ShowEye();
		ToolbarItems.Add(_eye);

		ToolbarItems.Add(new ToolbarItem { Text = "Edit plan", Order = ToolbarItemOrder.Primary }.Let(t =>
			t.Clicked += async (_, _) => await Shell.Current.GoToAsync(MonthPlanRoutes.Form)));

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _waiting, _controls, _busy, _body }
		}, async () =>
		{
			_sync.Kick();
			await LoadAsync();
		});

		_onSent = PlanParts.OnMain(LoadAsync);
		_onChanged = PlanParts.OnMain(() => _changes.ShowWaitingAsync(_waiting, MonthPlanParts.Group));
		_onAmounts = () => MainThread.BeginInvokeOnMainThread(() =>
		{
			ShowEye();

			if (_month != null)
				Draw(_month);
		});
	}

	/// <summary>An open eye while amounts show; a crossed one while they're hidden (on this phone).</summary>
	private void ShowEye()
	{
		_eye.Text = Amounts.Hidden ? "Show amounts" : "Hide amounts";
		_eye.IconImageSource = new FontImageSource
		{
			FontFamily = "FA",
			Glyph = Amounts.Hidden ? Icons.EyeSlash : Icons.Eye,
			Size = 18,
			Color = Palette.Muted
		};
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("date", out var date) && DateOnly.TryParseExact(date?.ToString(), "yyyy-MM-dd", out var day))
			_shown = day;

		query.Clear();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;
		Amounts.Changed += _onAmounts;
		ShowEye();

		await _changes.ShowWaitingAsync(_waiting, MonthPlanParts.Group);

		if (!_drawn && await _data.CachedAsync<PlanMonthResponse>(CacheKey) is { } cached)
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
		Amounts.Changed -= _onAmounts;
	}

	private string CacheKey => _shown is { } day ? $"{MonthPlanParts.CacheKey}-{day:yyyy-MM-dd}" : MonthPlanParts.CacheKey;

	private async Task LoadAsync()
	{
		var shown = _shown;
		var path = "plans/month" + (shown is { } day ? $"?date={day:yyyy-MM-dd}" : "");

		var loaded = await _data.LoadAsync(CacheKey, () => _api.GetAsync<PlanMonthResponse>(path));

		if (shown != _shown)
			return;

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
		{
			// The running cycle also feeds the plan widget.
			if (shown == null && !loaded.FromCache)
				Widget.UpdatePlan(loaded.Value is { HasPlan: true, IsCurrent: true } m
					? new PlanCycleSummary(m.CycleStart, m.CycleEnd, m.DaysLeft, m.Currency, m.LeftToSpend, m.Verdict, null)
					: null);

			Draw(loaded.Value);
		}
	}

	private void Draw(PlanMonthResponse m)
	{
		_drawn = true;
		_month = m;
		_body.Children.Clear();
		_controls.IsVisible = m.AnyPlan;

		if (!m.AnyPlan)
		{
			_body.Children.Add(Welcome());
			return;
		}

		_cycle.Text = PlanParts.Window(m.CycleStart, m.CycleEnd);
		_next.IsEnabled = m.Next != null;
		_thisCycle.IsVisible = !m.IsCurrent;

		if (!m.HasPlan)
		{
			_body.Children.Add(PlanParts.Empty(Icons.ListCheck, "No plan for this cycle",
				"Your plan starts in a later cycle. Spending before it is in your history and reports."));
			return;
		}

		var c = m.Currency;
		string M(decimal v) => PlanParts.Format(v, c);

		// The verdict, with its reasons in words.
		var verdict = new VerticalStackLayout { Spacing = 6, Children = { MonthPlanParts.Status(Amounts.TextOrNull(m.VerdictText) ?? Plans.Text(m.Verdict), m.Verdict) } };

		foreach (var reason in m.Reasons)
			verdict.Children.Add(new Label { Text = Amounts.Text(reason), Style = Parts.Style("Secondary") });

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Content = verdict });

		// Days with nothing recorded, which may be spending not written down yet.
		if (m.Unrecorded is { Count: > 0 } gaps)
		{
			_body.Children.Add(HoldingsParts.Alert(gaps.Text,
				action: () => Shell.Current.GoToAsync(AppShell.Routes.QuickAdd), actionText: "Add spending"));
		}

		// Left to spend.
		var note = m.IsCurrent
			? MonthPlanParts.Days(m.DaysLeft) + (m.PerDay is { } perDay ? $" · about {M(perDay)} a day" : "")
			: m.CycleEnd < PlanParts.Today ? "This cycle has ended" : "This cycle has not started";

		_body.Children.Add(PlanParts.Hero("Left to spend", M(m.LeftToSpend), note));

		// Saving and income.
		var saving = m.Saving;
		var savingNote = saving.Projected is { } projected
			? $"Heading for {M(projected)} (an estimate)"
			: "Add income you can count on to see this";

		if (saving.Moved != 0 && saving.Planned is { } plannedNow)
			savingNote = $"{M(plannedNow + saving.Moved)} for this cycle after moves · " + savingNote;

		_body.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Planned saving", saving.Planned is { } planned ? M(planned) : "Not known yet", savingNote,
				saving.Planned < 0 ? Palette.Expense : null),
			PlanParts.Stat("Income", M(m.Income.Received), $"{M(m.Income.StillExpected)} still expected")));

		// Sinking funds take their share of planned saving first; the rest goes to the goals in order.
		if (m.SetAside is { Items.Count: > 0 } aside)
		{
			var funds = aside.Items.Select(i => (View)new Grid
			{
				Padding = new Thickness(16, 10),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					Parts.IconTile(GoalParts.Glyph(i.Icon), size: 32),
					new VerticalStackLayout
					{
						Spacing = 2,
						VerticalOptions = LayoutOptions.Center,
						Children =
						{
							new Label { Text = i.Name, Style = Parts.Style("RowTitle") },
							PlanParts.Muted(i.DueDate is { } due
								? (i.PastDue ? "Past due " : "Due ") + due.ToString("d MMM yyyy")
								: "No due date", i.PastDue ? Palette.Expense : null)
						}
					}.Column(1),
					new Label { Text = M(i.Amount), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Center }.Column(2)
				}
			}.OnTap(() => Shell.Current.GoToAsync($"{PlanRoutes.Goal}?id={i.GoalId}"))).ToList();

			funds.Add(new Label { Text = aside.Text, Style = Parts.Style("Muted"), Margin = new Thickness(16, 8, 16, 12) });

			var asideList = new VerticalStackLayout();
			HoldingsParts.AddRows(asideList, funds);
			_body.Children.Add(HoldingsParts.Panel(Icons.PiggyBank, "Set aside this cycle", M(aside.Total), asideList));
		}

		// The lines, each with its sub-lines and the arrangements it holds.
		var placed = (m.Arrangements ?? []).ToLookup(a => a.LineId);
		var rows = m.Lines.Select(l => (View)LineRow(l, c, placed[l.LineId])).ToList();

		if (m.NotInPlan is { } notIn && notIn.Spent > 0)
			rows.Add(LineRow(notIn, c, []));

		var lines = new VerticalStackLayout();
		HoldingsParts.AddRows(lines, rows);
		_body.Children.Add(HoldingsParts.Panel(Icons.ListCheck, "Lines", $"{M(m.Spent)} spent", lines));

		// What covered spending beyond a line this cycle, with put back and undo.
		if (CoverParts.Panel(this, m.Covers, _changes, _notice, LoadAsync) is { } covers)
			_body.Children.Add(covers);

		// Moving money between lines, this cycle only.
		if (m.IsCurrent || m.Moves is { Count: > 0 })
			_body.Children.Add(MovesPanel(m));

		var unplaced = placed[null].ToList();
		if (unplaced.Count > 0)
		{
			var list = new VerticalStackLayout();
			HoldingsParts.AddRows(list, unplaced.Select(a => (View)HoldingsParts.Row(
				Parts.IconTile(Icons.Handshake, Palette.Bright, 34), a.Name, a.Text, null)));
			_body.Children.Add(HoldingsParts.Panel(Icons.Handshake, "Standing arrangements", "On no line yet", list));
		}

		// Income by source, and extra.
		var incomes = new VerticalStackLayout();
		var incomeRows = m.Income.Sources.Select(s => (View)HoldingsParts.Row(
			Parts.IconTile(Icons.HandCoins, s.IsGuaranteed ? Palette.Income : Palette.Muted, 34),
			s.Source,
			(s.IsGuaranteed ? "Counted on" : "Extra") + $" · {M(s.Received)} of {M(s.Expected)}",
			s.StillExpected > 0 ? PlanParts.Detail($"{M(s.StillExpected)} to come") : null)).ToList();

		if (m.Income.Extra > 0)
		{
			incomeRows.Add(HoldingsParts.Row(Parts.IconTile(Icons.Plus, Palette.Income, 34), "Extra income received",
				"Not counted in planned saving", PlanParts.Detail(M(m.Income.Extra), Palette.Income)));
		}

		if (incomeRows.Count > 0)
		{
			HoldingsParts.AddRows(incomes, incomeRows);
			_body.Children.Add(HoldingsParts.Panel(Icons.ArrowDown, "Income", $"{M(m.Income.Expected)} expected", incomes));
		}

		// Saving so far, from the ledger.
		_body.Children.Add(PlanParts.Detail($"Saved so far this cycle: {M(saving.SoFar)}, income received less spending.")
			.Let(l => l.Margin = new Thickness(4, 0)));

		if (m.MissingRates.Count > 0)
		{
			var names = string.Join(", ", m.MissingRates.Take(3).Select(r => $"{r.Description} ({Amounts.Format(r.Amount, r.Currency)}, {r.Date:d MMM})"));
			var more = m.MissingRates.Count > 3 ? $" and {m.MissingRates.Count - 3} more" : "";

			_body.Children.Add(HoldingsParts.Alert(
				$"Left out until there's a rate to {c} for their date: {names}{more}.",
				action: () => Shell.Current.GoToAsync(AppShell.Routes.ExchangeRates), actionText: "Add a rate"));
		}
	}

	private static VerticalStackLayout LineRow(PlanMonthLine l, Currency c, IEnumerable<PlanMonthArrangement> arrangements)
	{
		string M(decimal v) => PlanParts.Format(v, c);

		var isNotIn = l.LineId == null;
		var tone = isNotIn ? PlanVerdict.AtRisk : MonthPlanParts.Tone(l);

		var head = new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(isNotIn ? Icons.Warning : CategoryIcons.Glyph(l.Icon), isNotIn ? Palette.Warning : Palette.Bright, 34),
				new VerticalStackLayout
				{
					Spacing = 2,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = l.Name, Style = Parts.Style("RowTitle"), LineBreakMode = LineBreakMode.TailTruncation },
						PlanParts.Muted(isNotIn ? "Spending no line takes" : $"{M(l.Spent)} of {M(l.Amount)}")
					}
				}.Column(1),
				new Label
				{
					Text = isNotIn ? M(l.Spent)
						: l.Status == PlanLineStatus.Stretch ? $"{M(l.Over)} stretch"
						: l.Over > 0 ? $"{M(l.Over)} over" : $"{M(l.Left)} left",
					FontFamily = "MontserratBold",
					FontSize = 14,
					TextColor = l.Over > 0 && !isNotIn ? MonthPlanParts.Ink(tone) : Palette.Head,
					VerticalOptions = LayoutOptions.Center
				}.Column(2)
			}
		};

		var stack = new VerticalStackLayout { Padding = new Thickness(16, 12), Spacing = 8, Children = { head } };

		if (isNotIn)
			return stack;

		stack.Children.Add(PlanParts.Meter(l.Percent, MonthPlanParts.Ink(tone)));
		stack.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			Children =
			{
				PlanParts.Muted(l.Hint),
				MonthPlanParts.Status(Plans.Badge(l.Status, l.ProjectedStatus), tone).Column(1)
			}
		});

		if (l.Carried != 0)
			stack.Children.Add(PlanParts.Muted($"Includes {M(l.Carried)} carried from last cycle"));

		if (l.MovedNote != null)
			stack.Children.Add(PlanParts.Muted($"{M(l.Planned)} planned ({l.MovedNote})"));

		if (l.Ceiling is { } ceiling && ceiling > l.Amount)
			stack.Children.Add(PlanParts.Muted($"Allowance: may stretch to {M(ceiling)}"));

		if (l.Cost is { } cost)
			stack.Children.Add(PlanParts.Muted(cost.Text));

		if (l.CoverNote != null)
			stack.Children.Add(PlanParts.Muted(l.CoverNote));

		foreach (var sub in l.SubLines ?? [])
		{
			var share = (sub.Planned > 0 ? $"{M(sub.Spent)} of {M(sub.Planned)}" : M(sub.Spent))
				+ (sub.Over > 0 ? $" · {M(sub.Over)} above its share" : "");

			stack.Children.Add(new Grid
			{
				Padding = new Thickness(12, 0, 0, 0),
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 8,
				Children = { PlanParts.Muted(sub.Name), PlanParts.Muted(share).Column(1) }
			});
		}

		foreach (var a in arrangements)
			stack.Children.Add(PlanParts.Muted($"{a.Name}: {a.Text}"));

		SemanticProperties.SetDescription(stack, $"{l.Name}: {M(l.Spent)} of {M(l.Amount)}. {Plans.Badge(l.Status, l.ProjectedStatus)}. {l.Hint}");

		return stack;
	}

	/// <summary>Suggested moves, this cycle's moves with undo, and a move of the person's own.</summary>
	private Border MovesPanel(PlanMonthResponse m)
	{
		string M(decimal v) => PlanParts.Format(v, m.Currency);
		var body = new VerticalStackLayout();
		var rows = new List<View>();

		foreach (var s in m.Suggestions ?? [])
		{
			var move = new PlanMoveRequest { FromLineId = s.FromLineId, ToLineId = s.ToLineId, Amount = s.Amount };
			rows.Add(HoldingsParts.Row(Parts.IconTile(Icons.ArrowsLeftRight, Palette.Bright, 34), $"Move {M(s.Amount)}", s.Text,
				Parts.SmallButton("Move", () => MoveAsync(move, s.LowersSaving ? s.Text : null))));
		}

		foreach (var mv in m.Moves ?? [])
		{
			rows.Add(HoldingsParts.Row(Parts.IconTile(Icons.ArrowsLeftRight, Palette.Muted, 34), M(mv.Amount),
				$"From {mv.From} to {mv.To}" + (mv.Notes != null ? " · " + mv.Notes : ""),
				mv.CanUndo ? Parts.SmallButton("Undo", () => UndoAsync(mv, M)) : null));
		}

		if (m.IsCurrent && m.Lines.Any(l => l.LineId != null))
		{
			rows.Add(new VerticalStackLayout
			{
				Padding = new Thickness(16, 12),
				Children = { Parts.SmallButton("Move money between lines", () => ChooseMoveAsync(m)) }
			});
		}

		if (rows.Count == 0)
			rows.Add(new VerticalStackLayout { Padding = new Thickness(16, 12), Children = { PlanParts.Muted("Nothing to move this cycle.") } });

		HoldingsParts.AddRows(body, rows);
		return HoldingsParts.Panel(Icons.ArrowsLeftRight, "Move between lines", "This cycle only", body);
	}

	/// <summary>From, to and how much, asked in turn; the plan itself stays as it is.</summary>
	private async Task ChooseMoveAsync(PlanMonthResponse m)
	{
		string M(decimal v) => PlanParts.Format(v, m.Currency);
		const string saving = Plans.Saving;

		var donors = m.Lines.Where(l => l.LineId != null && l.Left > 0).ToList();
		var from = await DisplayActionSheetAsync("Move from", "Cancel", null,
			donors.Select(l => $"{l.Name} ({M(l.Left)} left)").Append(saving).ToArray());

		if (from == null || from == "Cancel")
			return;

		var fromLine = from == saving ? null : donors.FirstOrDefault(l => from.StartsWith(l.Name + " ("));
		var targets = m.Lines.Where(l => l.LineId != null && l.LineId != fromLine?.LineId).OrderByDescending(l => l.Over)
			.Select(l => l.Name).ToList();

		if (fromLine != null)
			targets.Add(saving);

		var to = await DisplayActionSheetAsync("Move to", "Cancel", null, targets.ToArray());

		if (to == null || to == "Cancel")
			return;

		var toLine = to == saving ? null : m.Lines.FirstOrDefault(l => l.LineId != null && l.Name == to);
		var typed = await DisplayPromptAsync("How much?", $"From {from} to {to}.", "Next", "Cancel", keyboard: Keyboard.Numeric);

		if (typed == null)
			return;

		if (!Parts.TryAmount(typed, out var amount) || amount <= 0)
		{
			_notice.Show("Enter an amount above zero.", Icons.Warning);
			return;
		}

		string? impact = null;

		if (fromLine == null)
		{
			var planned = m.Saving.Planned is { } p ? p + m.Saving.Moved : (decimal?)null;
			impact = planned is { } now
				? $"Move {M(amount)} from saving to {to}? This cycle's planned saving would go from {M(now)} to {M(now - amount)}."
				: $"Move {M(amount)} from saving to {to}? This lowers this cycle's planned saving.";
		}

		await MoveAsync(new PlanMoveRequest { FromLineId = fromLine?.LineId, ToLineId = toLine?.LineId, Amount = amount }, impact);
	}

	/// <summary>Sends a move. A move from saving is confirmed first, with what it does to saving.</summary>
	private async Task MoveAsync(PlanMoveRequest move, string? savingImpact)
	{
		if (savingImpact != null)
		{
			if (!await DisplayAlertAsync("Lower this cycle's saving?", savingImpact, "Move it", "Keep saving"))
				return;

			move.ConfirmLowerSaving = true;
		}

		try
		{
			var result = await _changes.SendAsync<PlanMonthResponse>(HttpMethod.Post, "plans/moves", move,
				$"Move {Parts.AmountText(move.Amount)} in the plan", MonthPlanParts.Group);

			PlanParts.Saved(result.Queued, "Moved for this cycle. Your plan itself is unchanged.");

			if (result.Value != null)
				Draw(result.Value);
			else
				await _changes.ShowWaitingAsync(_waiting, MonthPlanParts.Group);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task UndoAsync(PlanMonthMove move, Func<decimal, string> money)
	{
		if (!await DisplayAlertAsync("Undo this move?", $"{money(move.Amount)} goes back from {move.To} to {move.From}.", "Undo", "Keep"))
			return;

		try
		{
			var queued = await _changes.SendAsync(HttpMethod.Delete, $"plans/moves/{move.Id}", null,
				$"Undo a move of {money(move.Amount)}", MonthPlanParts.Group);

			PlanParts.Saved(queued, "Move undone");

			if (queued)
				await _changes.ShowWaitingAsync(_waiting, MonthPlanParts.Group);
			else
				await LoadAsync();
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private Border Welcome()
	{
		var start = new Button { Text = "Start my plan" };
		start.Clicked += async (_, _) => await Shell.Current.GoToAsync(MonthPlanRoutes.Form);

		var fromBudgets = new Button { Text = "Start from my budgets" };
		fromBudgets.Clicked += async (_, _) => await FromBudgetsAsync(fromBudgets);

		var actions = new VerticalStackLayout { Spacing = 8, Children = { start } };

		// Budgets start the plan when there are any; from scratch stays as a link.
		_ = Task.Run(async () =>
		{
			var overview = await _data.CachedAsync<PlansResponse>(MonthPlanParts.OverviewKey);

			try
			{
				overview = await _api.GetAsync<PlansResponse>("plans");
			}
			catch
			{
				// Offline: the copy, if any, decides.
			}

			if (overview?.HasBudgets == true)
			{
				MainThread.BeginInvokeOnMainThread(() =>
				{
					actions.Children.Clear();
					actions.Children.Add(fromBudgets);
					actions.Children.Add(Parts.SmallButton("Or start from scratch", () => Shell.Current.GoToAsync(MonthPlanRoutes.Form))
						.Let(b => b.HorizontalOptions = LayoutOptions.Center));
				});
			}
		});

		return PlanParts.Empty(Icons.ListCheck, "Make your monthly plan",
			"Say what comes in and where it goes each cycle. The app works out what you can save and keeps you on track.", actions);
	}

	private async Task FromBudgetsAsync(Button button)
	{
		button.IsEnabled = false;

		try
		{
			var result = await _changes.SendAsync<PlanResponse>(HttpMethod.Post, "plans/from-budgets", null, "Plan from your budgets", MonthPlanParts.Group);

			PlanParts.Saved(result.Queued, "Your plan was made from your budgets");

			if (result.Queued)
				await _changes.ShowWaitingAsync(_waiting, MonthPlanParts.Group);
			else
				await Shell.Current.GoToAsync(MonthPlanRoutes.Form);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			button.IsEnabled = true;
		}
	}
}
