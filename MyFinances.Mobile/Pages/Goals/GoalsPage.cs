using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Every savings goal with how far it has come, as the website's goals
/// page. Opens offline from the last copy.
/// </summary>
public sealed class GoalsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _list = new() { Spacing = 12 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private bool _drawn;

	public GoalsPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Savings goals";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Money you are putting aside for something. Contributions are never counted as new income.");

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
		if (!_drawn && await _data.CachedAsync<List<GoalResponse>>(GoalParts.Group) is { } cached)
		{
			_busy.IsVisible = false;
			await DrawAsync(cached);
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
		var loaded = await _data.LoadAsync(GoalParts.Group, () => _api.GetAsync<List<GoalResponse>>("goals"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } goals)
			await DrawAsync(goals);
	}

	private async Task DrawAsync(List<GoalResponse> goals)
	{
		_drawn = true;
		_list.Children.Clear();

		if (goals.Count == 0)
		{
			await DrawEmptyAsync();
			return;
		}

		foreach (var g in goals)
			_list.Children.Add(Card(g, _session.Me?.DateFormat));
	}

	/// <summary>"What are you saving for?" with the website's ideas to start from.</summary>
	private async Task DrawEmptyAsync()
	{
		var ideas = (await _data.LoadAsync("goal-ideas", () => _api.GetAsync<List<GoalIdea>>("goals/ideas"))).Value ?? [];
		var choices = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };

		foreach (var idea in ideas)
		{
			choices.Children.Add(new Border
			{
				Style = Parts.Style("Field"),
				Padding = new Thickness(12, 8),
				Content = new HorizontalStackLayout
				{
					Spacing = 12,
					Children =
					{
						Parts.IconTile(GoalParts.Glyph(idea.Icon), size: 32),
						new Label { Text = idea.Example, Style = Parts.Style("RowTitle"), VerticalOptions = LayoutOptions.Center }
					}
				}
			}.OnTap(() => Shell.Current.GoToAsync($"{PlanRoutes.GoalForm}?idea={Uri.EscapeDataString(idea.Example)}&icon={idea.Icon}")));
		}

		if (ideas.Count == 0)
		{
			var create = new Button { Text = "New goal" };
			create.Clicked += async (_, _) => await Shell.Current.GoToAsync(PlanRoutes.GoalForm);
			choices.Children.Add(create);
		}

		_list.Children.Add(PlanParts.Empty(Icons.PiggyBank, "What are you saving for?", "Pick one to start, or make your own.", choices));
	}

	private static Border Card(GoalResponse g, string? dateFormat)
	{
		var done = g.Status == GoalStatus.Achieved;
		var tone = GoalParts.Tone(g.Status);

		var head = new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(GoalParts.Glyph(g.Icon), tone),
				new VerticalStackLayout
				{
					Spacing = 2,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = g.Name, Style = Parts.Style("RowTitle") },
						PlanParts.Muted(g.TargetDate is { } by ? "By " + Display.Date(by, dateFormat) : "No target date")
					}
				}.Column(1)
			}
		};

		if (g.Status != GoalStatus.Active)
			head.Children.Add(GoalParts.StatusPill(g.Status).Column(2));

		var body = new VerticalStackLayout
		{
			Spacing = 10,
			Children =
			{
				head,
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					Children =
					{
						new Label { Text = Amounts.Format(g.Saved, g.Currency), FontFamily = "MontserratBold", FontSize = 20 },
						new Label { Text = $"{g.Percent:0}%", FontFamily = "MontserratBold", FontSize = 15, VerticalOptions = LayoutOptions.End }.Column(1)
					}
				},
				PlanParts.Meter(g.Percent, tone),
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					Children =
					{
						PlanParts.Detail($"of {Amounts.Format(g.TargetAmount, g.Currency)}"),
						PlanParts.Detail(g.Remaining > 0 ? $"{Amounts.Format(g.Remaining, g.Currency)} to go" : "Reached",
							done ? ViewModels.Palette.Income : null).Column(1)
					}
				}
			}
		};

		return new Border
		{
			Style = Parts.Style("Card"),
			Opacity = g.Status is GoalStatus.Cancelled or GoalStatus.Paused ? 0.7 : 1,
			Content = body
		}.OnTap(() => Shell.Current.GoToAsync($"{PlanRoutes.Goal}?id={g.Id}"));
	}
}
