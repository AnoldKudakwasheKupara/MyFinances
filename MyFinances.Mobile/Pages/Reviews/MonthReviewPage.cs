using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The monthly review, as the website's Plan, Reviews tab: plan against
/// what happened, the three biggest overruns with what each cost saving,
/// planned against unplanned and impulse spending, and a decision for
/// each overrun (raise, hold or cut) that changes the plan from the next
/// cycle. Figures come from the server.
/// </summary>
public sealed class MonthReviewPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly Dictionary<int, ReviewDecision> _decisions = [];
	private DateOnly? _date;
	private ReviewResponse? _review;
	private bool _working;

	public MonthReviewPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "Monthly review";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "How the cycle went against the plan. For each of the biggest overruns, choose: raise the plan to what it " +
			"really costs, hold it, or cut it. Your choices change the plan from the next cycle, never one already running.");

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body, _waiting }
		}, LoadAsync);
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("date", out var date)
			&& DateOnly.TryParseExact(date?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
			_date = d;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

	private async Task LoadAsync()
	{
		var path = _date is { } d ? $"reviews/month?date={Iso(d)}" : "reviews/month";
		var loaded = await _data.LoadAsync(ReviewRoutes.MonthKey(_date), () => _api.GetAsync<ReviewResponse>(path));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } review)
			Draw(review);

		await _changes.ShowWaitingAsync(_waiting, ReviewRoutes.Group);
	}

	private void Draw(ReviewResponse r)
	{
		if (_review?.CycleStart != r.CycleStart)
		{
			_decisions.Clear();

			foreach (var o in r.Overruns)
				_decisions[o.LineId] = o.Decided ?? ReviewDecision.Hold;
		}

		_review = r;
		_body.Children.Clear();
		var c = r.Currency;

		// Which cycle, and the ones either side.
		var previous = Parts.SmallButton("‹ Earlier", () => GoAsync(r.Previous));
		var next = Parts.SmallButton("Later ›", () => GoAsync(r.Next!.Value));
		next.IsVisible = r.Next != null;

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				previous,
				new Label
				{
					Text = PlanParts.Window(r.CycleStart, r.CycleEnd) + (r.IsCurrent ? " (running)" : ""),
					FontFamily = "MontserratBold",
					FontSize = 15,
					HorizontalTextAlignment = TextAlignment.Center,
					VerticalOptions = LayoutOptions.Center
				}.Column(1),
				next.Column(2)
			}
		});

		if (!r.HasPlan)
		{
			_body.Children.Add(PlanParts.Empty(Icons.ListCheck, "No plan for this cycle",
				"The review compares a cycle with its plan. Make a plan to review the next one.",
				new Button { Text = "Open the plan", Command = new Command(async () => await Shell.Current.GoToAsync(MonthPlanRoutes.Month)) }));
			return;
		}

		_body.Children.Add(PlanParts.Detail(Amounts.Text(r.Summary)));

		_body.Children.Add(PlanParts.Pair(
			PlanParts.Stat("Came in", Amounts.Format(r.Income, c), null),
			PlanParts.Stat("Spent", Amounts.Format(r.Spent, c), null)));
		_body.Children.Add(PlanParts.Stat("Saved", Amounts.Format(r.Saved, c),
			r.PlannedSaving is { } planned ? $"{Amounts.Format(planned, c)} planned" : null, r.Saved < 0 ? Palette.Expense : null));

		if (r.Overruns.Count > 0)
			_body.Children.Add(OverrunsCard(r));

		_body.Children.Add(IntentCard(r.Intent, c));
		_body.Children.Add(GroupsCard(r));
		_body.Children.Add(LinesCard(r));

		if (r.MissingRates.Count > 0)
			_body.Children.Add(PlanParts.Muted($"Left out, with no exchange rate: {string.Join(", ", r.MissingRates)}."));

		if (r.DoneAt is { } done)
			_body.Children.Add(PlanParts.Muted($"Reviewed on {done.ToLocalTime():d MMM yyyy}. You can change your choices and save again."));

		if (r.CanReview)
		{
			var save = new Button { Text = r.DoneAt == null ? "Mark reviewed" : "Save my choices" };
			save.Clicked += async (_, _) => await DoneAsync();
			_body.Children.Add(save);
			_body.Children.Add(PlanParts.Muted($"Changes to the plan apply from {r.AppliesFrom:d MMM yyyy}."));
		}
		else if (r.IsCurrent)
		{
			_body.Children.Add(PlanParts.Muted($"This cycle can be reviewed in its last {Reviews.ReviewDaysBeforeEnd} days."));
		}
	}

	private Task GoAsync(DateOnly date)
	{
		_date = date;
		_busy.IsVisible = true;
		_body.Children.Clear();
		return LoadAsync();
	}

	private Border OverrunsCard(ReviewResponse r)
	{
		var c = r.Currency;
		var stack = new VerticalStackLayout
		{
			Spacing = 10,
			Children = { new Label { Text = "The biggest overruns", Style = Parts.Style("PanelTitle") } }
		};

		foreach (var o in r.Overruns)
		{
			var choices = new HorizontalStackLayout { Spacing = 8 };

			void ShowChoices()
			{
				choices.Children.Clear();

				foreach (var (decision, label) in new[]
				{
					(ReviewDecision.Raise, $"Raise to {Amounts.Format(o.RaiseTo, c)}"),
					(ReviewDecision.Hold, "Hold"),
					(ReviewDecision.Cut, $"Cut to {Amounts.Format(o.CutTo, c)}")
				})
				{
					var d = decision;
					var on = _decisions.GetValueOrDefault(o.LineId) == d;

					choices.Children.Add(QuickAddParts.Chip(label, on, () =>
					{
						_decisions[o.LineId] = d;
						ShowChoices();
					}, description: on ? $"{Reviews.Text(d)}, chosen" : Reviews.Text(d)));
				}
			}

			ShowChoices();

			var block = new VerticalStackLayout
			{
				Spacing = 4,
				Children =
				{
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
						Children =
						{
							new Label { Text = o.Name, Style = Parts.Style("RowTitle") },
							new Label { Text = $"+{Amounts.Format(o.Over, c)}", FontFamily = "MontserratBold", FontSize = 14, TextColor = Palette.Expense }.Column(1)
						}
					},
					PlanParts.Muted($"{Amounts.Format(o.Spent, c)} spent of {Amounts.Format(o.Planned, c)} planned"),
					PlanParts.Detail(Amounts.Text(o.Text))
				}
			};

			if (r.CanReview)
				block.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = choices });
			else if (o.Decided is { } decided)
				block.Children.Add(PlanParts.Muted($"Chosen: {Reviews.Text(decided)}"));

			stack.Children.Add(block);
		}

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border IntentCard(IntentSplit split, Currency c)
	{
		var stack = new VerticalStackLayout
		{
			Spacing = 6,
			Children = { new Label { Text = "Planned, unplanned and impulse", Style = Parts.Style("PanelTitle") } }
		};

		foreach (var (label, value) in new[]
		{
			(Reviews.Text(TransactionIntent.Planned), split.Planned),
			(Reviews.Text(TransactionIntent.Unplanned), split.Unplanned),
			(Reviews.Text(TransactionIntent.Impulse), split.Impulse),
			(Reviews.Text(TransactionIntent.None), split.NotTagged)
		})
		{
			var percent = split.Total > 0 ? value / split.Total * 100 : 0;

			stack.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					PlanParts.Detail(label),
					new Label { Text = $"{Amounts.Format(value, c)} · {percent:0}%", FontFamily = "MontserratSemiBold", FontSize = 13 }.Column(1)
				}
			});
			stack.Children.Add(PlanParts.Meter(percent, Palette.Bright, 6));
		}

		stack.Children.Add(PlanParts.Muted(Amounts.Text(split.Text)));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static View Row(string name, decimal planned, decimal spent, decimal difference, Currency c) => new Grid
	{
		ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
		ColumnSpacing = 8,
		Padding = new Thickness(0, 4),
		Children =
		{
			new VerticalStackLayout
			{
				Children =
				{
					new Label { Text = name, FontFamily = "MontserratSemiBold", FontSize = 13 },
					PlanParts.Muted($"{Amounts.Format(spent, c)} of {Amounts.Format(planned, c)}")
				}
			},
			new Label
			{
				Text = difference > 0 ? $"{Amounts.Format(difference, c)} over" : difference < 0 ? $"{Amounts.Format(-difference, c)} under" : "On plan",
				FontFamily = "MontserratBold",
				FontSize = 13,
				TextColor = difference > 0 ? Palette.Expense : Palette.Income,
				VerticalOptions = LayoutOptions.Center
			}.Column(1)
		}
	};

	private static Border GroupsCard(ReviewResponse r)
	{
		var stack = new VerticalStackLayout { Spacing = 2, Children = { new Label { Text = "By group", Style = Parts.Style("PanelTitle") } } };

		foreach (var g in r.Groups)
			stack.Children.Add(Row(g.Name, g.Planned, g.Spent, g.Difference, r.Currency));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private static Border LinesCard(ReviewResponse r)
	{
		var stack = new VerticalStackLayout { Spacing = 2, Children = { new Label { Text = "Each line, biggest difference first", Style = Parts.Style("PanelTitle") } } };

		foreach (var l in r.Lines)
			stack.Children.Add(Row(l.Name, l.Planned, l.Spent, l.Difference, r.Currency));

		if (r.Lines.Count == 0)
			stack.Children.Add(PlanParts.Muted("No plan lines."));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private async Task DoneAsync()
	{
		if (_review == null || _working)
			return;

		_working = true;

		try
		{
			var request = new ReviewDoneRequest
			{
				CycleStart = _review.CycleStart,
				Decisions = _decisions.Select(d => new ReviewDecisionRequest { LineId = d.Key, Decision = d.Value }).ToList()
			};

			var result = await _changes.SendAsync<ReviewDone>(HttpMethod.Post, "reviews/month", request,
				$"Review of {PlanParts.Window(_review.CycleStart, _review.CycleEnd)}", ReviewRoutes.Group);

			PlanParts.Saved(result.Queued, result.Value?.Message ?? "Review saved");

			if (result.Value is { } done)
				Draw(done.Review);
			else
				await _changes.ShowWaitingAsync(_waiting, ReviewRoutes.Group);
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
}
