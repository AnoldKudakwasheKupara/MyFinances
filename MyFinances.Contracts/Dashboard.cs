using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.Contracts
{
    public record MoneyAmount(Currency Currency, decimal Amount);

    /// <summary>
    /// A headline figure in the reporting currency and how it moved on
    /// the period before, in percent (null when there is nothing to
    /// compare with).
    /// </summary>
    public record Figure(decimal Amount, decimal? ChangePercent);

    public record SeriesPointResponse(string Label, DateOnly From, DateOnly To, decimal Income, decimal Expenses);

    public record SpendingShare(int? CategoryId, string Name, string Icon, decimal Amount, decimal Share);

    public record AccountBalanceResponse(int Id, string Name, AccountType Type, Currency Currency, decimal Balance);

    public record BudgetSummary(int Id, string Name, decimal Amount, decimal Spent, Currency Currency, decimal Percent, BudgetState State);

    public record GoalSummary(int Id, string Name, string Icon, decimal Saved, decimal Target, Currency Currency, decimal Percent);

    public record BillSummary(int Id, string Name, DateOnly NextDueDate, decimal Amount, Currency Currency, BillState State);

    /// <summary>
    /// Everything the website's dashboard shows, worked out the same way.
    /// Habits are this calendar month's, whatever the period chosen.
    /// Cycle is the plan's cycle running today (left to spend and the
    /// verdict), null with no plan.
    /// </summary>
    public record DashboardResponse(
        DashboardPeriod Period,
        DateOnly From,
        DateOnly To,
        SeriesGrain Grain,
        Currency Currency,
        bool HasAccounts,
        bool HasTransactions,
        Figure Available,
        IReadOnlyList<MoneyAmount> AvailableUnconverted,
        Figure Income,
        Figure Expenses,
        Figure NetWorth,
        int UnconvertedTransactions,
        IReadOnlyList<SeriesPointResponse> Series,
        IReadOnlyList<SpendingShare> Spending,
        IReadOnlyList<AccountBalanceResponse> Accounts,
        IReadOnlyList<TransactionResponse> Recent,
        IReadOnlyList<BudgetSummary> Budgets,
        IReadOnlyList<GoalSummary> Goals,
        IReadOnlyList<BillSummary> Bills,
        decimal NetCashFlow,
        decimal? SavingsRate,
        decimal DailySpending,
        decimal? LargestExpense,
        string? LargestExpenseDescription,
        decimal DebtIn,
        decimal DebtOut,
        int TransactionCount,
        IReadOnlyList<HabitResponse>? Habits = null,
        PlanCycleSummary? Cycle = null,
        WatchListResponse? Watch = null,
        TipResponse? Tip = null,
        int PendingCount = 0);
}
