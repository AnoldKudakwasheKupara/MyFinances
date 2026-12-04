using System.Text.RegularExpressions;
using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Payers and payees ----------

    /// <summary>
    /// Someone money comes from or goes to: an employer, a relative, a
    /// church, a shop. Received and Paid are in the reporting currency,
    /// from each entry's own rate; entries with no rate are left out.
    /// Arrangement is their standing arrangement, if there is one.
    /// </summary>
    public record CounterpartyResponse(
        int Id,
        string Name,
        CounterpartyKind Kind,
        string? Relationship,
        string? Notes,
        bool IsActive,
        int IncomeCount,
        int ExpenseCount,
        int DebtCount,
        decimal Received,
        decimal Paid,
        Currency ReportingCurrency,
        DateOnly? LastUsed,
        ArrangementResponse? Arrangement = null)
    {
        public int UseCount => IncomeCount + ExpenseCount + DebtCount;
    }

    /// <summary>A new payer or payee, or the new state of one.</summary>
    public class CounterpartyRequest
    {
        public string Name { get; set; } = string.Empty;

        public CounterpartyKind Kind { get; set; } = CounterpartyKind.Person;

        /// <summary>A short word such as family, friend, church or work.</summary>
        public string? Relationship { get; set; }

        public string? Notes { get; set; }

        public bool IsActive { get; set; } = true;
    }

    /// <summary>Moves every entry and debt of one payer or payee onto another, then removes the first.</summary>
    public class CounterpartyMergeRequest
    {
        public int IntoId { get; set; }
    }

    /// <summary>
    /// How names are compared, the same on the phone and the website:
    /// spaces tidied, case ignored. "  mai  Tendai" and "Mai Tendai"
    /// are one person.
    /// </summary>
    public static partial class Counterparties
    {
        public const int MaxName = 100;

        public static string Clean(string? name) =>
            Spaces().Replace(name ?? string.Empty, " ").Trim();

        public static string Normalize(string? name) =>
            Clean(name).ToUpperInvariant();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();
    }

    /// <summary>
    /// The group a spending category falls in when the person has not
    /// chosen one: guessed from its name, the same way everywhere.
    /// Income categories have no group.
    /// </summary>
    public static class CategoryGroups
    {
        // First match wins, so the narrower words come first.
        private static readonly (CategoryGroup Group, string[] Words)[] Rules =
        [
            (CategoryGroup.FamilySupport, ["family support", "black tax", "relative", "family", "parents", "remittance"]),
            (CategoryGroup.Giving, ["church", "tithe", "donation", "charity", "offering", "giving", "gifts given", "gift"]),
            (CategoryGroup.DebtRepayment, ["loan", "debt", "repayment", "credit card", "interest", "mortgage", "hire purchase"]),
            (CategoryGroup.SavingsInvesting, ["saving", "invest", "pension", "shares", "retirement"]),
            (CategoryGroup.Household, ["child", "kids", "baby", "school", "education", "tuition", "household", "domestic", "maid", "nanny"]),
            (CategoryGroup.Needs, ["food", "grocer", "rent", "accommodation", "housing", "utilit", "electric", "water", "transport", "fuel",
                "health", "medical", "pharmacy", "insurance", "internet", "data", "airtime", "phone", "funeral", "tax", "licence", "license"]),
            (CategoryGroup.Wants, ["entertainment", "shopping", "eating out", "restaurant", "takeaway", "take-away", "subscription", "leisure",
                "holiday", "travel", "clothing", "clothes", "alcohol", "beer", "betting", "tobacco", "hobby", "snack", "personal care", "beauty"])
        ];

        public static CategoryGroup Guess(string? name)
        {
            var text = (name ?? string.Empty).ToLowerInvariant();

            foreach (var (group, words) in Rules)
            {
                if (words.Any(text.Contains))
                    return group;
            }

            return CategoryGroup.Other;
        }

        /// <summary>The group a category counts in: the one chosen, else the guess. Null for income.</summary>
        public static CategoryGroup? Of(CategoryKind kind, CategoryGroup? chosen, string? name) =>
            kind == CategoryKind.Income ? null : chosen ?? Guess(name);

        public static string Text(CategoryGroup group) => group switch
        {
            CategoryGroup.Household => "Household and children",
            CategoryGroup.FamilySupport => "Family support",
            CategoryGroup.SavingsInvesting => "Savings and investing",
            CategoryGroup.DebtRepayment => "Debt repayment",
            _ => group.ToString()
        };

        public static readonly IReadOnlyList<CategoryGroup> All = Enum.GetValues<CategoryGroup>();
    }
}
