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
		if (detail == null && (await _data.CachedAsync<List<GoalResponse>>(GoalParts.Group))?.FirstOrDefault(g => g.Id == _id) is { } goal)
			detail = new GoalDetailResponse(goal, []);

		_notice.Show(loaded.Problem);

		if (detail != null)
			Draw(detail);
	}

	private void Draw(GoalDetailResponse detail)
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

		_body.Children.Add(g.MonthlyNeeded is { } monthly
			? (View)PlanParts.Pair(still, PlanParts.Stat("Needed each month", Amounts.Format(monthly, g.Currency), "to reach it on time"))
			: still);

		// What can be done with it.
		var contribute = new Button { Text = "Add or withdraw" };
		contribute.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{PlanRoutes.GoalContribution}?id={g.Id}");

		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{PlanRoutes.GoalForm}?id={g.Id}");

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(g);

		_body.Children.Add(contribute);
		_body.Children.Add(PlanParts.Pair(edit, delete));

		_body.Children.Add(History(detail, format));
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
			var where = c.MovedMoney ? $"transfer {c.FromAccountName} → {c.ToAccountName}" : "earmarked, no money moved";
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
							new Label { Text = inflow ? "Contribution" : "Withdrawal", Style = Parts.Style("RowTitle") },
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
				Draw(detail);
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
