using System.Text.RegularExpressions;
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

	// A money figure as the server writes one into a sentence: "$1,250.00", "-R 40.00", "ZWG 300.00", "USD 12".
	private static readonly Regex Figure = new(
		@"[-−+]?(?:\$|R|£|€|(?:USD|ZWG|ZAR|GBP|EUR)\s?)\d[\d,]*(?:\.\d+)?k?|\d[\d,]*\.\d{2}\s?(?:USD|ZWG|ZAR|GBP|EUR)",
		RegexOptions.Compiled);

	/// <summary>
	/// A sentence written on the server ("Left in groceries: $22.00"), with
	/// its money figures turned to dots while amounts are hidden.
	/// </summary>
	public static string Text(string? text) =>
		text == null ? string.Empty : Hidden ? Figure.Replace(text, Mask) : text;

	/// <summary>The same, keeping an empty text empty.</summary>
	public static string? TextOrNull(string? text) => text == null ? null : Text(text);
}
