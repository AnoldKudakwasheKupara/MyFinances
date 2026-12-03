using MyFinances.Entities;

namespace MyFinances.Mobile.Services;

/// <summary>
/// Every amount the app shows goes through here, so the eye button on
/// the dashboard can hide them all at once, for checking the app on a
/// bus or in a queue. Typing amounts in forms is not affected.
/// </summary>
public static class Amounts
{
	private const string HiddenKey = "hide_amounts";
	public const string Mask = "••••••";

	public static bool Hidden { get; private set; } = Preferences.Get(HiddenKey, false);

	/// <summary>Raised when amounts are hidden or shown, so open screens draw again.</summary>
	public static event Action? Changed;

	public static void Toggle()
	{
		Hidden = !Hidden;
		Preferences.Set(HiddenKey, Hidden);
		Changed?.Invoke();
	}

	/// <summary>"$1,250.00", or dots while hidden.</summary>
	public static string Format(decimal amount, Currency currency) =>
		Hidden ? Mask : MyFinances.Services.Money.Format(amount, currency);

	/// <summary>"+$1,250.00" or "−$40.00", or dots while hidden.</summary>
	public static string Signed(decimal amount, Currency currency) =>
		Hidden ? Mask : MyFinances.Services.Money.Signed(amount, currency);

	/// <summary>"$12.5k" for chart axes, or dots while hidden.</summary>
	public static string Compact(decimal amount, Currency currency) =>
		Hidden ? "•••" : MyFinances.Services.Money.Compact(amount, currency);
}
