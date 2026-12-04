using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Categories (managing them) ----------

    /// <summary>A category as the Categories screen lists it, with how many transactions use it.</summary>
    public record CategoryRowResponse(
        int Id,
        string Name,
        CategoryKind Kind,
        string Icon,
        bool IsActive,
        int TransactionCount,
        CategoryGroup? Group = null,
        bool GroupChosen = false,
        bool IsHabit = false,
        decimal? MonthlyLimit = null);

    /// <summary>
    /// A new category or a change to one. Icon is one of the website's
    /// icon names, such as "cart"; empty means "tag".
    /// </summary>
    public class CategoryRequest
    {
        public string Name { get; set; } = string.Empty;

        public CategoryKind Kind { get; set; } = CategoryKind.Expense;

        public string? Icon { get; set; } = "tag";

        /// <summary>For an expense category. Left empty on a change, the group stays as it was.</summary>
        public CategoryGroup? Group { get; set; }

        /// <summary>
        /// For an expense category: shown in its own card with a monthly
        /// limit. Left empty (an older app), the habit and its limit stay
        /// as they were.
        /// </summary>
        public bool? IsHabit { get; set; }

        /// <summary>In the reporting currency; empty for no limit. Read only when IsHabit is given.</summary>
        public decimal? MonthlyLimit { get; set; }
    }
}
