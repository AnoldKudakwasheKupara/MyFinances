using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes, outbox groups and words for the Debts &amp; loans screens.</summary>
public static class DebtRoutes
{
	/// <summary>The list, as the menu's route.</summary>
	public const string List = "debts";
	public const string Debt = "debt";
	public const string Form = "debt-form";
	public const string Payment = "debt-payment";

	/// <summary>Where new debts and deletions wait to be sent.</summary>
	public const string Group = "debts";

	/// <summary>Where changes to one debt (edits, payments) wait.</summary>
	public static string GroupOf(int id) => $"debt:{id}";

	public const string CacheKey = "debts";

	public static string CacheKeyOf(int id) => $"debt-{id}";
}

/// <summary>Words and icons as the website's Debts &amp; loans pages show them.</summary>
public static class DebtWords
{
	// Font Awesome solid glyphs not in Icons.
	public const string PersonIn = "";   // hand-holding-dollar
	public const string Flag = "";
	public const string Repeat = "";     // repeat
	public const string Xmark = "";

	public static string Direction(DebtDirection d) =>
		d == DebtDirection.IOwe ? "Money I owe" : "Money owed to me";

	public static string Type(DebtType t) => t switch
	{
		DebtType.BankLoan => "Bank loan",
		DebtType.PersonalLoan => "Personal loan",
		DebtType.CreditCard => "Credit card",
		DebtType.HirePurchase => "Hire purchase",
		DebtType.Informal => "Family or friend",
		_ => t.ToString()
	};

	public static string Status(DebtStatus s) => s == DebtStatus.WrittenOff ? "Written off" : s.ToString();

	public static string Icon(DebtDirection d) => d == DebtDirection.IOwe ? Icons.Bank : PersonIn;

	public static Color Ink(DebtDirection d) => d == DebtDirection.IOwe ? Palette.Expense : Palette.Income;

	/// <summary>Overdue in red, settled or written off in green, otherwise how much is repaid.</summary>
	public static View State(DebtResponse d, LayoutOptions align)
	{
		View state = d.IsOverdue
			? Parts.Pill("Overdue", Palette.Expense, ("#FDECEC", "#3A1E1E"))
			: d.Status != DebtStatus.Active
				? Parts.Pill(Status(d.Status), Palette.Income, ("#E8F5EE", "#1B2E25"))
				: new Label { Text = $"{d.Percent:0}% repaid", Style = Parts.Style("Muted") };

		state.HorizontalOptions = align;
		return state;
	}

	/// <summary>The website's meter: green when done, red when overdue.</summary>
	public static ProgressBar Meter(DebtResponse d) => new()
	{
		Progress = (double)Math.Min(100, d.Percent) / 100,
		ProgressColor = d.Status == DebtStatus.Settled ? Palette.Income : d.IsOverdue ? Palette.Expense : Palette.Bright,
		Margin = new Thickness(0, 6, 0, 0)
	};
}
