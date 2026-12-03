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
		_ => Icons.PiggyBank
	};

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
