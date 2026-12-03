using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Contracts
{
    // ---------- Budgets ----------

    /// <summary>A budget as it was set up.</summary>
    public record BudgetResponse(
        int Id,
        string Name,
        int CategoryId,
        string? CategoryName,
        string? CategoryIcon,
        BudgetPeriod Period,
        decimal Amount,
        Currency Currency,
        DateOnly StartDate,
        DateOnly? EndDate,
        string? Notes);

    /// <summary>
    /// One period of a budget: what was spent in the budget's currency,
    /// what is left (negative when over), the share used and how that
    /// rates. Unconverted counts spending in another currency with no
    /// rate recorded, which is left out rather than guessed.
    /// </summary>
    public record BudgetPeriodResponse(
        DateOnly From,
        DateOnly To,
        decimal Spent,
        decimal Remaining,
        decimal Percent,
        BudgetState State,
        int Unconverted);

    /// <summary>A budget and the period that holds the day asked about. Running is false for one that had ended or not yet started.</summary>
    public record BudgetStatusResponse(BudgetResponse Budget, BudgetPeriodResponse Period, bool Running);

    /// <summary>
    /// The website's budgets page: the budgets of a month, the
    /// percentages at which they turn amber and red, and whether any
    /// budget exists at all (for the first-budget welcome).
    /// </summary>
    public record BudgetListResponse(
        DateOnly Month,
        int WarningPercent,
        int LimitPercent,
        bool AnyBudgets,
        IReadOnlyList<BudgetStatusResponse> Items);

    /// <summary>A budget with its latest periods, newest first; the first is the current one.</summary>
    public record BudgetDetailResponse(BudgetResponse Budget, IReadOnlyList<BudgetPeriodResponse> History);

    /// <summary>A new budget or a change to one. An empty name takes the category's.</summary>
    public class BudgetRequest
    {
        public string? Name { get; set; }

        /// <summary>An expense category.</summary>
        public int CategoryId { get; set; }

        public BudgetPeriod Period { get; set; } = BudgetPeriod.Monthly;

        public decimal Amount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        /// <summary>Periods run from the first of this date's month. Left empty, this month.</summary>
        public DateOnly StartDate { get; set; }

        public DateOnly? EndDate { get; set; }

        public string? Notes { get; set; }
    }
}
