using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/dashboard")]
    public class DashboardApiController : ApiControllerBase
    {
        private readonly DashboardService _dashboard;
        private readonly WatchService _watch;
        private readonly TipService _tips;

        private readonly RecurringService _recurring;

        public DashboardApiController(DashboardService dashboard, WatchService watch, TipService tips, RecurringService recurring)
        {
            _recurring = recurring;
            _dashboard = dashboard;
            _watch = watch;
            _tips = tips;
        }

        /// <summary>
        /// The dashboard for a period (the person's default when left
        /// out), built by the same service as the website's.
        /// </summary>
        [HttpGet]
        public async Task<DashboardResponse> Get([FromQuery] DashboardPeriod? period, [FromQuery] SeriesGrain grain = SeriesGrain.Monthly)
        {
            var d = await _dashboard.BuildAsync(period, grain);

            Figure Of(decimal now, decimal? before) => new(now, DashboardViewModel.Change(now, before));

            return new DashboardResponse(
                d.Period,
                d.Range.Start,
                d.Range.End,
                d.Grain,
                d.Currency,
                d.HasAccounts,
                d.HasTransactions,
                Of(d.Available.Amount, d.AvailableBefore),
                d.Available.Unconverted.Select(u => new MoneyAmount(u.Key, u.Value)).ToList(),
                Of(d.Flows.Income, d.FlowsBefore?.Income),
                Of(d.Flows.Expenses, d.FlowsBefore?.Expenses),
                Of(d.NetWorth.NetWorth, d.NetWorthBefore),
                d.Flows.Unconverted,
                d.Series.Select(p => new SeriesPointResponse(p.Label, p.Range.Start, p.Range.End, p.Income, p.Expenses)).ToList(),
                d.Spending.Select(s => new SpendingShare(s.CategoryId, s.Name, s.Icon, s.Amount, s.Share)).ToList(),
                d.Accounts.Select(a => new AccountBalanceResponse(a.Account.Id, a.Account.Name, a.Account.Type, a.Currency, a.Balance)).ToList(),
                d.Recent.Select(ApiMap.Transaction).ToList(),
                d.Budgets.Select(b => new BudgetSummary(b.Budget.Id, b.Budget.Name, b.Budget.Amount, b.Spent, b.Budget.Currency, b.Percent, b.State)).ToList(),
                d.Goals.Select(g => new GoalSummary(g.Goal.Id, g.Goal.Name, g.Goal.Icon, g.Saved, g.Goal.TargetAmount, g.Goal.Currency, g.Percent)).ToList(),
                d.Bills.Select(b => new BillSummary(b.Bill.Id, b.Bill.Name, b.Bill.NextDueDate, b.Bill.Amount, b.Bill.Currency, b.State)).ToList(),
                d.Flows.Net,
                d.SavingsRate,
                d.DailySpending,
                d.LargestExpense?.Amount,
                d.LargestExpense?.Description,
                d.Flows.DebtIn,
                d.Flows.DebtOut,
                d.TransactionCount,
                d.Habits,
                d.Cycle,
                await _watch.ListAsync(UserPreferences.Today),
                await _tips.CurrentAsync(UserPreferences.Today),
                await _recurring.CountDueAsync(UserPreferences.Today));
        }
    }
}
