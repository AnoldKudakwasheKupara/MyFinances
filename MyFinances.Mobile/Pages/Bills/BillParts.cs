using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes, outbox groups and words for the Bills &amp; recurring screens.</summary>
public static class BillRoutes
{
	/// <summary>The list, as the menu's route.</summary>
	public const string List = "bills";
	public const string Bill = "bill";
	public const string Form = "bill-form";
	public const string Payment = "bill-payment";

	/// <summary>Where new bills and deletions wait to be sent.</summary>
	public const string Group = "bills";

	/// <summary>Where changes to one bill (edits, payments, skips, undos) wait.</summary>
	public static string GroupOf(int id) => $"bill:{id}";

	public const string CacheKey = "bills";

	public static string CacheKeyOf(int id) => $"bill-{id}";
}

/// <summary>Words, icons and state pills as the website's Bills pages show them.</summary>
public static class BillWords
{
	// Font Awesome solid glyphs not in Icons.
	public const string House = "";
	public const string Bolt = "";
	public const string Shield = "";
	public const string Laptop = "";
	public const string Receipt = "";
	public const string Check = "";
	public const string Bell = "";

	public static string Type(BillType t) => t switch
	{
		BillType.Software => "Software subscription",
		BillType.LoanRepayment => "Loan repayment",
		_ => t.ToString()
	};

	public static string Icon(BillType t) => t switch
	{
		BillType.Rent => House,
		BillType.Utilities => Bolt,
		BillType.Internet => Icons.Wifi,
		BillType.Insurance => Shield,
		BillType.Software => Laptop,
		BillType.LoanRepayment => Icons.Bank,
		_ => Receipt
	};

	/// <summary>The website's _BillState partial: overdue, due soon, paused or in so many days.</summary>
	public static Border State(BillResponse b)
	{
		var days = b.DaysUntilDue;

		return b.State switch
		{
			BillState.Overdue => Parts.Pill($"Overdue {-days} day{(days == -1 ? "" : "s")}", Palette.Expense, ("#FDECEC", "#3A1E1E")),
			BillState.DueSoon => Parts.Pill(days == 0 ? "Due today" : days == 1 ? "Due tomorrow" : $"Due in {days} days", Palette.Warning, ("#FFF5E6", "#2E2414")),
			BillState.Inactive => Parts.Pill("Paused", Palette.Muted, ("#F1F5F9", "#1E2427")),
			_ => Parts.Pill($"In {days} days", Palette.Bright, ("#E8F3F1", "#1F3A36"))
		};
	}
}
