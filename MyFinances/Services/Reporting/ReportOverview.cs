using MyFinances.Entities;

namespace MyFinances.Services.Reporting
{
    /// <summary>One plan line against what has been spent on it this cycle.</summary>
    public record PlanGap(string Name, decimal Planned, decimal Spent)
    {
        /// <summary>Above zero is over plan; below zero is money still left.</summary>
        public decimal Over => Spent - Planned;
    }

    /// <summary>What the top of the Reports page shows, before anyone opens a report.</summary>
    public class ReportOverview
    {
        public DateRange Range { get; init; } = default!;

        public Currency Currency { get; init; }

        public decimal Income { get; init; }

        public decimal Spent { get; init; }

        public decimal IncomeBefore { get; init; }

        public decimal SpentBefore { get; init; }

        public decimal Saved => Income - Spent;

        public decimal SavedBefore => IncomeBefore - SpentBefore;

        /// <summary>Null when nothing came in, so there is no share to speak of.</summary>
        public decimal? Rate => GoalMath.Rate(Saved, Income);

        public decimal? RateBefore => GoalMath.Rate(SavedBefore, IncomeBefore);

        /// <summary>Spending by category, biggest first, the small ones folded into "Other".</summary>
        public List<(string Name, decimal Amount)> Categories { get; init; } = new();

        /// <summary>Money in and out for the last six months.</summary>
        public ReportChart? Flows { get; init; }

        /// <summary>The current plan cycle's lines, furthest from plan first. Empty with no plan.</summary>
        public List<PlanGap> Plan { get; init; } = new();

        public Currency PlanCurrency { get; init; }

        public int Unconverted { get; init; }
    }
}
