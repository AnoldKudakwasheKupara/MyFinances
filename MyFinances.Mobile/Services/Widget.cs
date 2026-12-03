using MyFinances.Entities;

namespace MyFinances.Mobile.Services;

/// <summary>
/// The home-screen widget: total available, spent this month, when that
/// was, and a "+ Add" for quick add. The dashboard hands it the figures
/// after each load; they are kept in Preferences, where the widget reads
/// them even with the app closed. Hidden amounts are hidden there too.
/// Nothing happens on phones without the widget.
/// </summary>
public static class Widget
{
	public const string BalanceKey = "widget_balance";
	public const string SpentKey = "widget_spent";
	public const string UpdatedKey = "widget_updated";

	static Widget()
	{
		// The eye on the dashboard hides or shows the widget's amounts too.
		Amounts.Changed += Refresh;
	}

	/// <summary>
	/// The figures as text, such as "$1,250.00". Pass them unmasked
	/// (the widget hides them itself while amounts are hidden); dots
	/// passed in are ignored so they never stick after showing again.
	/// </summary>
	public static void Update(string balance, string spent)
	{
		if (balance != Amounts.Mask && spent != Amounts.Mask)
		{
			Preferences.Set(BalanceKey, balance);
			Preferences.Set(SpentKey, spent);
			Preferences.Set(UpdatedKey, DateTimeOffset.Now.ToUnixTimeMilliseconds());
		}

		Refresh();
	}

	/// <summary>The same from the numbers, formatted in the currency.</summary>
	public static void Update(decimal balance, decimal spent, Currency currency) =>
		Update(MyFinances.Services.Money.Format(balance, currency), MyFinances.Services.Money.Format(spent, currency));

	/// <summary>Signing out: the widget forgets the figures and asks to open the app.</summary>
	public static void Clear()
	{
		Preferences.Remove(BalanceKey);
		Preferences.Remove(SpentKey);
		Preferences.Remove(UpdatedKey);
		Refresh();
	}

	/// <summary>Draws every widget on the home screen again from what is kept.</summary>
	public static void Refresh()
	{
#if ANDROID
		try
		{
			BalanceWidget.RedrawAll();
		}
		catch (Exception)
		{
			// A widget that cannot be drawn is no reason to stop the app.
		}
#endif
	}
}
