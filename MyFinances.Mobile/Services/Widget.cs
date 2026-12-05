using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.Mobile.Services;

/// <summary>
/// The home-screen widgets. The balance widget: total available, spent
/// this month, when that was, and a "+ Add" for quick add. The plan
/// widget: left to spend this cycle, the verdict and the days left. The
/// dashboard and the Plan page hand them the figures after each load
/// (which follows each sync); they are kept in Preferences, where the
/// widgets read them even with the app closed. Hidden amounts are hidden
/// there too. Nothing happens on phones without the widgets.
/// </summary>
public static class Widget
{
	public const string BalanceKey = "widget_balance";
	public const string SpentKey = "widget_spent";
	public const string UpdatedKey = "widget_updated";

	public const string PlanStateKey = "plan_widget_state";
	public const string PlanLeftKey = "plan_widget_left";
	public const string PlanVerdictKey = "plan_widget_verdict";
	public const string PlanEndKey = "plan_widget_end";

	/// <summary><see cref="PlanStateKey"/> when there is no plan; "plan" when there is one.</summary>
	public const string NoPlan = "none";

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

	/// <summary>
	/// The running cycle for the plan widget, from the dashboard or the
	/// Plan page; null when there is no plan. The amount is kept unmasked
	/// (the widget says "Hidden" itself while amounts are hidden).
	/// </summary>
	public static void UpdatePlan(PlanCycleSummary? cycle)
	{
		if (cycle == null)
		{
			Preferences.Set(PlanStateKey, NoPlan);
			Preferences.Remove(PlanLeftKey);
			Preferences.Remove(PlanVerdictKey);
			Preferences.Remove(PlanEndKey);
		}
		else
		{
			Preferences.Set(PlanStateKey, "plan");
			Preferences.Set(PlanLeftKey, MyFinances.Services.Money.Format(cycle.LeftToSpend, cycle.Currency));
			Preferences.Set(PlanVerdictKey, cycle.Verdict.ToString());
			Preferences.Set(PlanEndKey, cycle.CycleEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
		}

		Refresh();
	}

	/// <summary>Signing out: the widgets forget the figures and ask to open the app.</summary>
	public static void Clear()
	{
		Preferences.Remove(BalanceKey);
		Preferences.Remove(SpentKey);
		Preferences.Remove(UpdatedKey);
		Preferences.Remove(PlanStateKey);
		Preferences.Remove(PlanLeftKey);
		Preferences.Remove(PlanVerdictKey);
		Preferences.Remove(PlanEndKey);
		Refresh();
	}

	/// <summary>Draws every widget on the home screen again from what is kept.</summary>
	public static void Refresh()
	{
#if ANDROID
		try
		{
			BalanceWidget.RedrawAll();
			PlanWidget.RedrawAll();
		}
		catch (Exception)
		{
			// A widget that cannot be drawn is no reason to stop the app.
		}
#endif
	}
}
