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
			Draw(loaded.Value);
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
		var verdict = new VerticalStackLayout { Spacing = 6, Children = { MonthPlanParts.Status(Plans.Text(m.Verdict), m.Verdict) } };

		foreach (var reason in m.Reasons)
			verdict.Children.Add(new Label { Text = reason, Style = Parts.Style("Secondary") });

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Content = verdict });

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

		_body.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Planned saving", saving.Planned is { } planned ? M(planned) : "Not known yet", savingNote,
				saving.Planned < 0 ? Palette.Expense : null),
			PlanParts.Stat("Income", M(m.Income.Received), $"{M(m.Income.StillExpected)} still expected")));

		// The lines.
		var rows = m.Lines.Select(l => (View)LineRow(l, c)).ToList();

		if (m.NotInPlan is { } notIn && notIn.Spent > 0)
			rows.Add(LineRow(notIn, c));

		var lines = new VerticalStackLayout();
		HoldingsParts.AddRows(lines, rows);
		_body.Children.Add(HoldingsParts.Panel(Icons.ListCheck, "Lines", $"{M(m.Spent)} spent", lines));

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

	private static VerticalStackLayout LineRow(PlanMonthLine l, Currency c)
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
					Text = isNotIn ? M(l.Spent) : l.Over > 0 ? $"{M(l.Over)} over" : $"{M(l.Left)} left",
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

		SemanticProperties.SetDescription(stack, $"{l.Name}: {M(l.Spent)} of {M(l.Amount)}. {Plans.Badge(l.Status, l.ProjectedStatus)}. {l.Hint}");

		return stack;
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
