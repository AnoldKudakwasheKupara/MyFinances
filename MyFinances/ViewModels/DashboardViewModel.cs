using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.ViewModels
{
    public class DashboardViewModel
    {
        public DashboardPeriod Period { get; init; }

        public DateRange Range { get; init; } = default!;

        public SeriesGrain Grain { get; init; }

        public Currency Currency { get; init; }

        /// <summary>Real accounts only: the automatic one is not counted.</summary>
        public bool HasAccounts { get; init; }

        /// <summary>Accounts are optional, so the dashboard shows once there is an account or an entry.</summary>
        public bool HasStarted => HasAccounts || HasTransactions;

        public bool HasTransactions { get; init; }

        public ConvertedTotal Available { get; set; } = new();

        public decimal? AvailableBefore { get; set; }

        public FlowSet Flows { get; set; } = new();

        public FlowSet? FlowsBefore { get; set; }

        public NetWorthStatement NetWorth { get; set; } = new();

        public decimal? NetWorthBefore { get; set; }

        public List<CategoryTotal> Spending { get; set; } = new();

        public List<SeriesPoint> Series { get; set; } = new();

        public List<AccountBalance> Accounts { get; set; } = new();

        public List<Transaction> Recent { get; set; } = new();

        public List<BudgetStatus> Budgets { get; set; } = new();

        public List<GoalProgress> Goals { get; set; } = new();

        public List<BillStatus> Bills { get; set; } = new();

        public Flow? LargestExpense { get; set; }

        public decimal DailySpending { get; set; }

        public int TransactionCount { get; set; }

        /// <summary>Habit categories this calendar month, whatever the period shown.</summary>
        public List<MyFinances.Contracts.HabitResponse> Habits { get; set; } = new();

        /// <summary>The plan's cycle running today, for the "This cycle" card; null with no plan.</summary>
        public MyFinances.Contracts.PlanCycleSummary? Cycle { get; set; }

        /// <summary>The same cycle in full (income, saving, every line), for Home's hero, plan and attention cards.</summary>
        public MyFinances.Contracts.PlanMonthResponse? Month { get; set; }

        /// <summary>What needs attention (at most five), from the watch list. Filled by Home only.</summary>
        public MyFinances.Contracts.WatchListResponse? Watch { get; set; }

        /// <summary>This week's tip, if any. Filled by Home only.</summary>
        public MyFinances.Contracts.TipResponse? Tip { get; set; }

        /// <summary>Share of income kept, when there was income.</summary>
        public decimal? SavingsRate =>
            Flows.Income > 0 ? Math.Round(Flows.Net / Flows.Income * 100, 1) : null;

        /// <summary>
        /// Percentage change from an earlier figure, or null when there
        /// is nothing sensible to compare with.
        /// </summary>
        public static decimal? Change(decimal now, decimal? before) =>
            before is null or 0 ? null : Math.Round((now - before.Value) / Math.Abs(before.Value) * 100, 1);
    }

    /// <summary>Every watch-list item, and the rules with their thresholds.</summary>
    public class WatchPageViewModel
    {
        public List<MyFinances.Contracts.WatchItemResponse> Items { get; init; } = new();

        public List<MyFinances.Contracts.WatchRuleResponse> Rules { get; init; } = new();
    }
}
