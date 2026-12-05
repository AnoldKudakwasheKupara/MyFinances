using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Spending insights, as the website's Activity › Insights: each group's
/// share of spending over the last whole periods and how it drifted, the
/// biggest changes since the period before, and costs that come at the
/// same time each year. All worked out on the server; read-only here.
/// </summary>
public sealed class InsightsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };

	public InsightsPage(ApiClient api, DataStore data)
	{
		_api = api;
		_data = data;

		Title = "Insights";
		Kit.AddInfo(this, "How your spending has moved over whole months or pay cycles; the running one is left out. " +
			"Patterns across the year are estimates from the entries you have.");
		Kit.RedrawOnAmounts(this, LoadAsync);

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body }
		}, LoadAsync);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(SharingRoutes.InsightsKey, () => _api.GetAsync<InsightsResponse>("insights"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } insights)
			Draw(insights);
	}

	private void Draw(InsightsResponse m)
	{
		_body.Children.Clear();
		var cycles = m.Basis.StartsWith("Pay", StringComparison.Ordinal);
		string M(decimal v) => PlanParts.Format(v, m.Currency);

		if (m.Periods.Count == 0)
		{
			_body.Children.Add(PlanParts.Empty(Icons.Lightbulb, $"Insights show after a whole {(cycles ? "pay cycle" : "month")}",
				"They compare whole periods of your spending, so they start once one has ended with entries in it."));
			return;
		}

		// Group shares: the drift sentence, then first and last period side by side.
		var groups = new List<View>();

		if (m.Drift.Count > 0)
			groups.AddRange(m.Drift.Select(d => (View)PlanParts.Detail(d)));
		else if (m.Periods.Count < Insights.DriftPeriods)
			groups.Add(PlanParts.Muted($"Drift is described once there are {Insights.DriftPeriods} whole periods ({m.Periods.Count} so far)."));
		else
			groups.Add(PlanParts.Muted($"No group's share moved by {Insights.DriftPoints:0} points or more between the first three and the last three periods."));

		var first = m.Periods[0];
		var last = m.Periods[^1];

		foreach (var g in m.Groups)
			groups.Add(SharingRoutes.Row(g.Name,
				m.Periods.Count > 1 ? $"{first.Label} {g.Shares[0]:0}% → {last.Label} {g.Shares[^1]:0}%" : $"{last.Label}: {M(g.Amounts[^1])}",
				$"{g.Shares[^1]:0}%"));

		groups.Add(PlanParts.Muted($"Spent in {last.Label}: {M(last.Spent)}"));
		_body.Children.Add(SharingRoutes.Card("Share of spending by group", groups, $"{m.Basis} · the running one left out"));

		// Biggest changes.
		var changes = m.Changes.Count == 0
			? [PlanParts.Muted(m.Periods.Count < 2 ? "Changes show once there are two whole periods." : "Nothing changed between the last two periods.")]
			: m.Changes.Select(c => (View)SharingRoutes.Row(c.Name, c.Text, (c.Change > 0 ? "+" : "−") + M(Math.Abs(c.Change)), c.Change > 0 ? Palette.Expense : null)).ToList();

		_body.Children.Add(SharingRoutes.Card("Biggest changes", changes, m.ChangesBetween));

		// The same time each year (estimates).
		var patterns = m.Patterns.Select(p => (View)SharingRoutes.Row($"{p.Name} in {Insights.MonthName(p.Month)}", p.Text)).ToList();
		patterns.Add(PlanParts.Muted(m.PatternsNote));
		_body.Children.Add(SharingRoutes.Card("The same time each year · estimates", patterns));

		if (m.Unconverted > 0)
			_body.Children.Add(PlanParts.Muted($"{m.Unconverted} {(m.Unconverted == 1 ? "entry has" : "entries have")} no exchange rate to {m.Currency} and {(m.Unconverted == 1 ? "is" : "are")} left out."));
	}
}
