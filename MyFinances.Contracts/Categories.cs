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
        int TransactionCount);

    /// <summary>
    /// A new category or a change to one. Icon is one of the website's
    /// icon names, such as "cart"; empty means "tag".
    /// </summary>
    public class CategoryRequest
    {
        public string Name { get; set; } = string.Empty;

        public CategoryKind Kind { get; set; } = CategoryKind.Expense;

        public string? Icon { get; set; } = "tag";
    }
}
