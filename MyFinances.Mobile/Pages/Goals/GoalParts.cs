using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>How the savings-goal screens show a goal.</summary>
public static class GoalParts
{
	public const string Group = "goals";

	/// <summary>The outbox group of one goal's contributions and withdrawals.</summary>
	public static string GoalGroup(int id) => $"goal:{id}";

	public static string CacheKey(int id) => $"goal-{id}";

	/// <summary>The Save view's copy on the phone.</summary>
	public const string SavingsKey = "savings";

	/// <summary>A goal from the last copy of the Save view, or of the older goals list, for screens opened offline.</summary>
	public static async Task<GoalResponse?> CachedAsync(DataStore data, int id) =>
		(await data.CachedAsync<SavingsResponse>(SavingsKey))?.Goals.FirstOrDefault(g => g.Id == id)
		?? (await data.CachedAsync<List<GoalResponse>>(Group))?.FirstOrDefault(g => g.Id == id);

	/// <summary>
	/// The website names a goal's icon from Bootstrap Icons; these are
	/// the nearest Font Awesome solid glyphs.
	/// </summary>
	public static string Glyph(string? icon) => icon switch
	{
		"shield-check" => "",   // shield-halved
		"car-front" => "",      // car
		"house-heart" => "",    // house
		"shop" => "",           // shop
		"mortarboard" => "",    // graduation-cap
		"airplane" => "",       // plane
		"bag-heart" => "",      // bag-shopping
		"heart" => "",          // heart
		"gift" => "",           // gift
		"tools" => "",          // screwdriver-wrench
		"arrow-repeat" => "",   // rotate
		"receipt" => "",        // receipt
		_ => Icons.PiggyBank
	};

	/// <summary>"Emergency fund" or "Sinking fund" beside a goal's name; nothing for a plain goal.</summary>
	public static Border? KindPill(GoalKind kind) => kind switch
	{
		GoalKind.Emergency => Parts.Pill(Savings.Text(kind), Palette.Bright, ("#E3F1EF", "#15282A")),
		GoalKind.SinkingFund => Parts.Pill(Savings.Text(kind), Palette.Muted, ("#F1F5F9", "#1E2427")),
		_ => null
	};

	/// <summary>The plan and pace dates, labelled as estimates; a sinking fund's due date and monthly share.</summary>
	public static VerticalStackLayout Timeline(GoalResponse g, string? dateFormat)
	{
		var stack = new VerticalStackLayout { Spacing = 4 };

		if (g.Status is GoalStatus.Achieved or GoalStatus.Cancelled or GoalStatus.Paused)
			return stack;

		if (g.Kind == GoalKind.SinkingFund)
		{
			var due = g.DueDate is { } d ? "Due " + Display.Date(d, dateFormat) : "No due date";
			stack.Children.Add(PlanParts.Detail(g.MonthlySetAside is { } each && g.Remaining > 0
				? $"{due} · set aside {Amounts.Format(each, g.Currency)} a month"
				: due, g.PastDue ? Palette.Expense : null));

			if (g.PastDue)
				stack.Children.Add(PlanParts.Muted("Past its due date with money still to find."));

			return stack;
		}

		if (g.Timeline is not { } t)
			return stack;

		stack.Children.Add(PlanParts.Detail($"Estimate at the plan: {t.PlanText}", t.PlanReachable ? null : Palette.Expense));
		stack.Children.Add(PlanParts.Detail($"Estimate at your pace: {t.PaceText}", t.PaceReachable ? null : Palette.Expense));
		return stack;
	}

	public static Color Tone(GoalStatus status) =>
		status == GoalStatus.Achieved ? Palette.Income : Palette.Bright;

	public static Border StatusPill(GoalStatus status) => status switch
	{
		GoalStatus.Achieved => Parts.Pill("Achieved", Palette.Income, ("#E6F4EC", "#16291F")),
		GoalStatus.Active => Parts.Pill("Active", Palette.Bright, ("#E3F1EF", "#15282A")),
		_ => Parts.Pill(status.Text(), Palette.Muted, ("#F1F5F9", "#1E2427"))
	};

	/// <summary>Accounts the goal's money can come from or go back to: active, in its currency, not its own.</summary>
	public static List<AccountResponse> MoveChoices(GoalResponse goal, IEnumerable<AccountResponse> accounts) =>
		accounts
			.Where(a => !a.IsArchived && a.Currency == goal.Currency && a.Id != goal.AccountId)
			.OrderBy(a => a.Name)
			.ToList();
}
