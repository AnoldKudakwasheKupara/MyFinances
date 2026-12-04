using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Household members ----------

    /// <summary>
    /// Someone in the household whose spending is recorded, the account
    /// holder included. Spent is their expenses in the reporting
    /// currency, from each entry's own rate; entries with no rate are
    /// left out.
    /// </summary>
    public record MemberResponse(
        int Id,
        string Name,
        HouseholdRole Role,
        bool IsActive,
        int ExpenseCount,
        decimal Spent,
        Currency ReportingCurrency,
        DateOnly? LastUsed)
    {
        public bool IsAccountHolder => Role == HouseholdRole.AccountHolder;
    }

    /// <summary>A new household member, or the new state of one.</summary>
    public class MemberRequest
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Partner, child or other. The account holder keeps that role and no one else can take it.</summary>
        public HouseholdRole Role { get; set; } = HouseholdRole.Other;

        public bool IsActive { get; set; } = true;
    }

    /// <summary>Names and wording for household members, the same on the phone and the website.</summary>
    public static class Household
    {
        public const int MaxName = 100;

        /// <summary>What an expense with no spender shows as.</summary>
        public const string NotRecorded = "Not recorded";

        public static string Text(HouseholdRole role) => role switch
        {
            HouseholdRole.AccountHolder => "Account holder",
            _ => role.ToString()
        };

        /// <summary>The roles a member other than the account holder may have.</summary>
        public static readonly IReadOnlyList<HouseholdRole> OtherRoles =
            [HouseholdRole.Partner, HouseholdRole.Child, HouseholdRole.Other];
    }

    // ---------- Habit spending ----------

    /// <summary>One member's part of a habit this month; MemberId null is spending with no spender recorded.</summary>
    public record HabitMemberAmount(int? MemberId, string Name, decimal Amount);

    /// <summary>
    /// A habit category this month: what it came to, against its limit
    /// (if one is set), and the total so far this year. All in the
    /// reporting currency. Sentence says it in words, as the app shows it.
    /// </summary>
    public record HabitResponse(
        int CategoryId,
        string Name,
        string Icon,
        decimal? MonthlyLimit,
        decimal ThisMonth,
        decimal YearToDate,
        Currency Currency,
        string Sentence,
        IReadOnlyList<HabitMemberAmount> ByMember)
    {
        /// <summary>How far above its limit this month; zero when within it or with no limit.</summary>
        public decimal Over => MonthlyLimit is { } limit && ThisMonth > limit ? ThisMonth - limit : 0;

        /// <summary>Share of the limit used, for a bar; null with no limit.</summary>
        public decimal? Percent => MonthlyLimit is > 0 ? Math.Round(ThisMonth / MonthlyLimit.Value * 100, 1) : null;
    }
}
