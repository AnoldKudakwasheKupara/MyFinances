using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>When a budget warns and when it is over, how early bills remind, archived accounts in lists.</summary>
public sealed class BudgetsSettingsPage : SettingsFormPage
{
	private readonly SettingRow _warning;
	private readonly SettingRow _limit;
	private readonly SettingRow _billDays;
	private readonly SwitchRow _archived = new("Show archived accounts", "In account lists and pickers");

	public BudgetsSettingsPage(ApiClient api, DataStore data, Session session, Changes changes, SyncService sync, Cache cache)
		: base(api, data, session, changes, sync, cache, "Budgets & bills")
	{
		_warning = new SettingRow("Warn when a budget reaches", EditWarningAsync);
		_limit = new SettingRow("Treat a budget as over at", EditLimitAsync);
		_billDays = new SettingRow("Remind me about bills", EditBillDaysAsync);

		Kit.AddInfo(this, "A budget turns amber at the warning and red once it is over. " +
			"Bills show up in Reminders (and on your phone, if notifications are on) this many days before they are due.");

		Build(
			SettingsParts.Group("Budgets", _warning, _limit),
			SettingsParts.Group("Bills", _billDays),
			SettingsParts.Group("Accounts", _archived));
	}

	protected override void Fill(SettingsResponse s)
	{
		_warning.Value = $"{s.BudgetWarningPercent}%";
		_limit.Value = $"{s.BudgetLimitPercent}%";
		_billDays.Value = s.BillReminderDays switch
		{
			0 => "On the day",
			1 => "1 day ahead",
			var n => $"{n} days ahead"
		};
		_archived.Set(s.ShowArchivedAccounts, OnArchivedToggled);
	}

	private async void OnArchivedToggled(object? sender, ToggledEventArgs e) =>
		await SaveAsync(r => r.ShowArchivedAccounts = e.Value);

	private async Task EditWarningAsync()
	{
		if (Current == null || await AskNumberAsync("Warn at (%)", "Between 1 and 99, below the point a budget is over.", Current.BudgetWarningPercent) is not { } warning)
			return;

		if (warning is < 1 or > 99)
			await RefuseAsync("Pick a warning between 1% and 99%.");
		else if (warning >= Current.BudgetLimitPercent)
			await RefuseAsync($"The warning must come before the limit ({Current.BudgetLimitPercent}%).");
		else if (warning != Current.BudgetWarningPercent)
			await SaveAsync(r => r.BudgetWarningPercent = warning);
	}

	private async Task EditLimitAsync()
	{
		if (Current == null || await AskNumberAsync("Over at (%)", "Between 50 and 200. 100% means over once the whole budget is spent.", Current.BudgetLimitPercent) is not { } limit)
			return;

		if (limit is < 50 or > 200)
			await RefuseAsync("Pick a limit between 50% and 200%.");
		else if (Current.BudgetWarningPercent >= limit)
			await RefuseAsync($"The limit must come after the warning ({Current.BudgetWarningPercent}%).");
		else if (limit != Current.BudgetLimitPercent)
			await SaveAsync(r => r.BudgetLimitPercent = limit);
	}

	private async Task EditBillDaysAsync()
	{
		if (Current == null || await AskNumberAsync("Days ahead", "How many days before a bill is due to remind you, 0 to 60.", Current.BillReminderDays, 2) is not { } days)
			return;

		if (days is < 0 or > 60)
			await RefuseAsync("Bill reminders can be 0 to 60 days ahead.");
		else if (days != Current.BillReminderDays)
			await SaveAsync(r => r.BillReminderDays = days);
	}
}
