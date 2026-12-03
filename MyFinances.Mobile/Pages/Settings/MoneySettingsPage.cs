using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>Main currency, how dates look, when the year starts, what Home shows, the usual account.</summary>
public sealed class MoneySettingsPage : SettingsFormPage
{
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();
	private static readonly DashboardPeriod[] Periods = Enum.GetValues<DashboardPeriod>();
	private static readonly string[] Months = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray();

	private readonly SettingRow _currency;
	private readonly SettingRow _dateFormat;
	private readonly SettingRow _yearStart;
	private readonly SettingRow _period;
	private readonly SettingRow _account;

	protected override bool NeedsAccounts => true;

	public MoneySettingsPage(ApiClient api, DataStore data, Session session, Changes changes, SyncService sync, Cache cache)
		: base(api, data, session, changes, sync, cache, "Money & dates")
	{
		_currency = new SettingRow("Main currency", PickCurrencyAsync, detail: "Totals, budgets and reports are shown in it");
		_dateFormat = new SettingRow("Date format", PickDateFormatAsync);
		_yearStart = new SettingRow("Financial year starts", PickYearStartAsync);
		_period = new SettingRow("Home opens on", PickPeriodAsync);
		_account = new SettingRow("Default account", PickAccountAsync, detail: "Picked first for new transactions");

		Kit.AddInfo(this, "How money and dates are shown everywhere, here and on the website. " +
			"Changing the main currency converts every transaction again, each at the rate recorded for its own date.");

		Build(
			SettingsParts.Group("Money", _currency, _account),
			SettingsParts.Group("Dates", _dateFormat, _yearStart, _period));
	}

	/// <summary>A date the way a format shows it, for the list of formats.</summary>
	public static string Sample(string format) =>
		new DateOnly(DateTime.Today.Year, 3, 14).ToString(format, CultureInfo.InvariantCulture);

	protected override void Fill(SettingsResponse s)
	{
		_currency.Value = s.ReportingCurrency.ToString();
		_dateFormat.Value = Sample(s.DateFormat);
		_yearStart.Value = Months[Math.Clamp(s.FinancialYearStartMonth - 1, 0, 11)];
		_period.Value = s.DefaultDashboardPeriod.Text();
		_account.Value = s.DefaultAccountId is { } id && Accounts.FirstOrDefault(a => a.Id == id) is { } a ? a.Name : "None";
	}

	private async Task PickCurrencyAsync()
	{
		if (Current == null)
			return;

		var i = await SettingsParts.ChooseAsync(this, "Main currency", Currencies.Select(c => c.ToString()).ToList(), Array.IndexOf(Currencies, Current.ReportingCurrency));

		if (i < 0 || Currencies[i] == Current.ReportingCurrency)
			return;

		var currency = Currencies[i];

		if (!await DisplayAlertAsync($"Show everything in {currency}?",
				$"Every transaction is converted again to {currency}, each at the rate recorded for its own date. Budgets and reports follow.",
				"Change it", "Cancel"))
			return;

		await SaveAsync(r => r.ReportingCurrency = currency);
	}

	private async Task PickDateFormatAsync()
	{
		if (Current == null)
			return;

		IReadOnlyList<string> formats = Current.DateFormats.Count == 0 ? [Current.DateFormat] : Current.DateFormats;
		var i = await SettingsParts.ChooseAsync(this, "Date format", formats.Select(f => $"{Sample(f)}   ({f})").ToList(), formats.ToList().IndexOf(Current.DateFormat));

		if (i >= 0 && formats[i] != Current.DateFormat)
			await SaveAsync(r => r.DateFormat = formats[i]);
	}

	private async Task PickYearStartAsync()
	{
		if (Current == null)
			return;

		var i = await SettingsParts.ChooseAsync(this, "Financial year starts in", Months, Current.FinancialYearStartMonth - 1);

		if (i >= 0 && i + 1 != Current.FinancialYearStartMonth)
			await SaveAsync(r => r.FinancialYearStartMonth = i + 1);
	}

	private async Task PickPeriodAsync()
	{
		if (Current == null)
			return;

		var i = await SettingsParts.ChooseAsync(this, "Home opens on", Periods.Select(p => p.Text()).ToList(), Array.IndexOf(Periods, Current.DefaultDashboardPeriod));

		if (i >= 0 && Periods[i] != Current.DefaultDashboardPeriod)
			await SaveAsync(r => r.DefaultDashboardPeriod = Periods[i]);
	}

	private async Task PickAccountAsync()
	{
		if (Current == null)
			return;

		var options = new List<string> { "None" };
		options.AddRange(Accounts.Select(a => $"{a.Name} ({a.Currency})"));

		var current = Current.DefaultAccountId is { } id ? Accounts.FindIndex(a => a.Id == id) + 1 : 0;
		var i = await SettingsParts.ChooseAsync(this, "Default account", options, current);

		if (i < 0 || i == current)
			return;

		int? picked = i == 0 ? null : Accounts[i - 1].Id;
		await SaveAsync(r => r.DefaultAccountId = picked);
	}
}
