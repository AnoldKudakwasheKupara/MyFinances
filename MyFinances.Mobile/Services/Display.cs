using System.Globalization;
using MyFinances.Entities;

namespace MyFinances.Mobile.Services;

/// <summary>Words and icons as the website shows them.</summary>
public static class Display
{
	/// <summary>A date in the person's own format, chosen in Settings.</summary>
	public static string Date(DateOnly date, string? format) =>
		date.ToString(string.IsNullOrWhiteSpace(format) ? "dd MMM yyyy" : format, CultureInfo.InvariantCulture);

	public static string Text(this AccountType type) => type switch
	{
		AccountType.Bank => "Bank account",
		AccountType.MobileMoney => "Mobile money",
		AccountType.Cash => "Cash wallet",
		AccountType.Savings => "Savings account",
		AccountType.Investment => "Investment account",
		_ => "Other"
	};

	public static string Text(this DashboardPeriod period) => period switch
	{
		DashboardPeriod.ThisMonth => "This month",
		DashboardPeriod.LastMonth => "Last month",
		DashboardPeriod.ThisQuarter => "This quarter",
		DashboardPeriod.ThisYear => "This year",
		_ => SplitWords(period.ToString())
	};

	public static string Text(this TransactionType type) => type switch
	{
		TransactionType.DebtIn => "Debt received",
		TransactionType.DebtOut => "Debt paid",
		_ => type.ToString()
	};

	public static string Icon(this TransactionType type) => type switch
	{
		TransactionType.Income or TransactionType.DebtIn => Icons.ArrowDown,
		TransactionType.Transfer => Icons.Transactions,
		_ => Icons.ArrowUp
	};

	/// <summary>
	/// The amount as the website's lists show it: signed and green for
	/// money in, red for money out, blue and unsigned for a transfer.
	/// Seen from one account, a transfer into it is money in.
	/// </summary>
	public static (string Text, Color Color) Amount(MyFinances.Contracts.TransactionResponse t, int? fromAccount = null)
	{
		if (t.Type == TransactionType.Transfer)
		{
			if (fromAccount != null && t.ToAccountId == fromAccount && t.AccountId != fromAccount)
				return (Amounts.Signed(t.ToAmount ?? t.Amount, t.Currency), ViewModels.Palette.Income);

			if (fromAccount != null)
				return (Amounts.Signed(-t.Amount, t.Currency), ViewModels.Palette.Expense);

			return (Amounts.Format(t.Amount, t.Currency), ViewModels.Palette.Transfer);
		}

		return t.Type is TransactionType.Income or TransactionType.DebtIn
			? (Amounts.Signed(t.Amount, t.Currency), ViewModels.Palette.Income)
			: (Amounts.Signed(-t.Amount, t.Currency), ViewModels.Palette.Expense);
	}

	/// <summary>The line under a transaction in a list: when, and where the money went.</summary>
	public static string Where(MyFinances.Contracts.TransactionResponse t, string? dateFormat) =>
		$"{Date(t.Date, dateFormat)} · " + (t.Type == TransactionType.Transfer
			? $"{t.AccountName} → {t.ToAccountName}"
			: (t.CategoryName ?? t.AccountName ?? string.Empty) + (t.CounterpartyName is { } who
				? (t.Type is TransactionType.Income or TransactionType.DebtIn ? " · from " : " · to ") + who
				: string.Empty)
			+ (t.SpenderName is { } spender ? " · by " + spender : string.Empty));

	public static string Icon(this AccountType type) => type switch
	{
		AccountType.Bank => Icons.Bank,
		AccountType.MobileMoney => Icons.Phone,
		AccountType.Cash => Icons.Cash,
		AccountType.Savings => Icons.PiggyBank,
		AccountType.Investment => Icons.TrendUp,
		_ => Icons.Wallet
	};

	/// <summary>"FinancialYear" as "Financial year".</summary>
	private static string SplitWords(string name)
	{
		var words = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])([A-Z])", " $1").ToLowerInvariant();
		return char.ToUpperInvariant(words[0]) + words[1..];
	}
}

/// <summary>Font Awesome Free solid glyphs, the set the website uses.</summary>
public static class Icons
{
	public const string Dashboard = "";
	public const string Transactions = "";
	public const string Bank = "";
	public const string Budgets = "";
	public const string PiggyBank = "";
	public const string Debts = "";
	public const string Bills = "";
	public const string Vault = "";
	public const string Reports = "";
	public const string Settings = "";
	public const string Wallet = "";
	public const string SignOut = "";
	public const string ArrowDown = "";
	public const string ArrowUp = "";
	public const string ArrowRight = "";
	public const string TrendUp = "";
	public const string Eye = "";
	public const string EyeSlash = "";
	public const string Envelope = "";
	public const string Lock = "";
	public const string Key = "";
	public const string Server = "";
	public const string Refresh = "";
	public const string Wifi = "";
	public const string Warning = "";
	public const string Calendar = "";
	public const string Sliders = "";
	public const string ListCheck = "";
	public const string Cash = "";
	public const string Phone = "";
	public const string Globe = "";
	public const string ChevronRight = "";
	public const string Plus = "+";
	public const string Pen = "";
	public const string Trash = "";
	public const string Camera = "";
	public const string Paperclip = "";
	public const string Search = "";
	public const string Filter = "";
	public const string Archive = "";
	public const string Unarchive = "";
	public const string Clock = "";
	public const string Close = "";
	public const string File = "";
	public const string Retry = "";
	public const string Bars = "\uf0c9";
	public const string Users = "\uf0c0";
	public const string UserCheck = "\uf4fc";
	public const string HouseUser = "\ue1b0";
	public const string MugHot = "\uf7b6";
	public const string Briefcase = "\uf0b1";
	public const string Building = "\uf1ad";
	public const string Store = "\uf54e";
	public const string Layers = "\uf5fd";
	public const string HandCoins = "\uf4c0";
	public const string Cart = "\uf07a";
	public const string Gift = "\uf06b";
	public const string Handshake = "\uf2b5";
	public const string ArrowsLeftRight = "\uf07e";
	public const string Undo = "\uf0e2";
	public const string Bolt = "\uf0e7";
	public const string Fingerprint = "\uf577";
	public const string Bell = "";
	public const string Tags = "";
	public const string Exchange = "";
	public const string Download = "";
	public const string UserXmark = "";
	public const string User = "";
	public const string ExternalLink = "";
	public const string Flag = "";
	public const string Shield = "";
	public const string Image = "";
	public const string Lightbulb = "\uf0eb";
	public const string ClipboardCheck = "\uf46c";
	public const string CalendarCheck = "\uf274";
	public const string SignsPost = "\uf277";
	public const string Binoculars = "\uf1e5";
	public const string Repeat = "\uf363";
	public const string Forward = "\uf051";
	public const string FileImport = "\uf56f";
	public const string Paste = "\uf0ea";
	public const string History = "\uf1da";
}
