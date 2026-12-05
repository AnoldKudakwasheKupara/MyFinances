using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Projects ----------

    /// <summary>
    /// A project with its figures, in its own currency, from the entries
    /// tagged to it. Spent is its spending (a business project's costs);
    /// SalesIn and Result are for a business project only (sales less
    /// costs; what the owner takes out is a transfer and counts as
    /// neither). Left is the budget less what was spent, below zero when
    /// over. Unconverted counts entries with no rate to the project's
    /// currency, which are left out of the figures.
    /// </summary>
    public record ProjectResponse(
        int Id,
        string Name,
        ProjectKind Kind,
        ProjectStatus Status,
        Currency Currency,
        decimal Budget,
        decimal Spent,
        decimal Left,
        decimal? Percent,
        decimal? SalesIn,
        decimal? Result,
        int? HoldingId,
        string? HoldingName,
        string? Notes,
        int ItemCount,
        int ItemsDone,
        decimal StillToBuy,
        int EntryCount,
        int Unconverted);

    /// <summary>
    /// One thing a project needs. StillNeeded is the quantity still to buy;
    /// StillToBuy is its share of the planned amount (an estimate).
    /// </summary>
    public record ProjectItemResponse(
        int Id,
        string Description,
        decimal PlannedAmount,
        decimal Quantity,
        decimal QuantityOnHand,
        bool? Done,
        bool IsDone,
        decimal StillNeeded,
        decimal StillToBuy);

    /// <summary>Spending (or, for a business, sales) by category, in the project's currency.</summary>
    public record ProjectCategoryResponse(int? CategoryId, string Name, string? Icon, decimal Amount);

    /// <summary>
    /// The project screen: figures, items needed against bought, spending
    /// by category, sales by category for a business, and every entry
    /// tagged to it, newest first.
    /// </summary>
    public record ProjectDetailResponse(
        ProjectResponse Project,
        IReadOnlyList<ProjectItemResponse> Items,
        IReadOnlyList<ProjectCategoryResponse> SpendingByCategory,
        IReadOnlyList<ProjectCategoryResponse> SalesByCategory,
        IReadOnlyList<TransactionResponse> Entries);

    /// <summary>A new project or a change to one. Projects are made online.</summary>
    public class ProjectRequest
    {
        public string Name { get; set; } = string.Empty;

        public ProjectKind Kind { get; set; } = ProjectKind.Personal;

        public ProjectStatus Status { get; set; } = ProjectStatus.Active;

        /// <summary>What it should cost in all. Zero: no budget.</summary>
        public decimal Budget { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        /// <summary>The asset it builds, if any: its spending is added to that asset's cost.</summary>
        public int? HoldingId { get; set; }

        public string? Notes { get; set; }
    }

    public class ProjectStatusRequest
    {
        public ProjectStatus Status { get; set; }
    }

    /// <summary>
    /// One thing a project needs. PlannedAmount is the planned cost of the
    /// whole quantity. Done ticks it off by hand; empty works it out from
    /// the quantities.
    /// </summary>
    public class ProjectItemRequest
    {
        public string Description { get; set; } = string.Empty;

        public decimal PlannedAmount { get; set; }

        public decimal Quantity { get; set; } = 1;

        public decimal QuantityOnHand { get; set; }

        public bool? Done { get; set; }
    }

    /// <summary>The limits the website and the app both check.</summary>
    public static class Projects
    {
        public const int MaxName = 100;

        public const int MaxItem = 200;

        /// <summary>Income can only go to a business project.</summary>
        public static bool Takes(ProjectKind kind, TransactionType type) =>
            type == TransactionType.Expense || (type == TransactionType.Income && kind == ProjectKind.Business);
    }
}
