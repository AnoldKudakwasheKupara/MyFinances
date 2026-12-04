using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Savings ----------

    /// <summary>
    /// One pay cycle's saving: income received, spending, and saved (the
    /// two apart), straight from the ledger in the plan currency. Rate is
    /// saved ÷ income received, as a percent; null with no income.
    /// IsRunning for the cycle running today.
    /// </summary>
    public record SavingCycle(DateOnly Start, DateOnly End, decimal Income, decimal Spent, decimal Saved, decimal? Rate, bool IsRunning);

    /// <summary>
    /// One part of "saved so far". Kind is Goals (money set aside for goals
    /// that is not inside a savings or investment account), Savings
    /// (savings accounts), or Investments (investment accounts and
    /// investment holdings). Earmarked is the goals' money already inside
    /// this part's balances, shown so it is not counted twice.
    /// </summary>
    public record SavedSoFarPart(string Kind, string Name, decimal Amount, decimal Earmarked, string Note);

    /// <summary>
    /// Everything saved, once: goals outside savings accounts, savings
    /// accounts and investments. Total is the three parts added; a goal
    /// whose money sits in a savings or investment account is inside
    /// that account's balance and never added again. MissingRates names
    /// amounts with no rate to the currency, left out.
    /// </summary>
    public record SavedSoFar(Currency Currency, decimal Total, IReadOnlyList<SavedSoFarPart> Parts, IReadOnlyList<string> MissingRates);

    /// <summary>
    /// The emergency fund at a glance. Essentials is the plan's monthly
    /// needs, household and debt repayment lines; SuggestedTarget is
    /// CoverMonths × Essentials; MonthsOfCover what the fund holds ÷
    /// Essentials. GoalId is empty while there is no emergency fund.
    /// </summary>
    public record EmergencyFund(int? GoalId, string? Name, decimal Essentials, int CoverMonths, decimal SuggestedTarget, decimal? Saved, decimal? MonthsOfCover, Currency Currency);

    /// <summary>
    /// A payday saving transfer waiting to be confirmed: a bill whose
    /// payment puts money towards a goal. IsDue once its date has come;
    /// it is never posted until the person confirms it.
    /// </summary>
    public record PaydayTransfer(int BillId, int GoalId, string GoalName, decimal Amount, Currency Currency, DateOnly DueDate, bool IsDue, string? FromAccount, string? ToAccount, Frequency Frequency);

    /// <summary>
    /// Extra income this cycle (beyond the income the plan counts on),
    /// what has been placed already, and what is still to place.
    /// </summary>
    public record ExtraIncomeOffer(DateOnly CycleStart, Currency Currency, decimal Extra, decimal Allocated, decimal Available, IReadOnlyList<IncomeAllocationResponse> Allocations, IReadOnlyList<SplitPart>? Suggested = null);

    /// <summary>Extra income given a home: a goal (with the contribution it made) or the buffer (GoalId empty).</summary>
    public record IncomeAllocationResponse(int Id, DateOnly CycleStart, decimal Amount, Currency Currency, int? GoalId, string Where, int? ContributionId, DateTime CreatedAt);

    /// <summary>
    /// The Save view. This cycle, this year (cycles that started this
    /// year) and the last twelve cycles' saving, from the ledger; saved so
    /// far, once; planned saving and the pace (the average saved over the
    /// last PaceCycles whole cycles, up to three) that goal dates rest on;
    /// what sinking funds take first and what is left for the goals; the
    /// goals in order; the emergency fund; payday transfers to confirm;
    /// extra income to place; and the sinking funds due a yearly review.
    /// </summary>
    public record SavingsResponse(
        Currency Currency,
        SavingCycle ThisCycle,
        decimal SavedThisYear,
        decimal IncomeThisYear,
        decimal? RateThisYear,
        IReadOnlyList<SavingCycle> Trend,
        SavedSoFar SavedSoFar,
        decimal? PlannedSaving,
        decimal? Pace,
        int PaceCycles,
        decimal SetAside,
        decimal? ForGoals,
        IReadOnlyList<GoalResponse> Goals,
        EmergencyFund Emergency,
        IReadOnlyList<PaydayTransfer> Transfers,
        ExtraIncomeOffer? Extra,
        IReadOnlyList<string> ToReview,
        IReadOnlyList<string> MissingRates,
        IReadOnlyList<AccountEarmarks>? Earmarks = null,
        DateOnly? LedgerStart = null,
        SavingAdvice? Advice = null);

    /// <summary>One goal's share of an account's balance.</summary>
    public record Earmark(int GoalId, string Goal, decimal Amount);

    /// <summary>
    /// An account's balance and the goals whose money is held in it.
    /// Earmarked is their total; NotSetAside what is left (never below
    /// zero); OverBy how far the goals go past the balance, which happens
    /// only when money left the account by other means. Amounts are in the
    /// account's currency.
    /// </summary>
    public record AccountEarmarks(
        int AccountId,
        string Account,
        AccountType Type,
        Currency Currency,
        decimal Balance,
        decimal Earmarked,
        decimal NotSetAside,
        decimal OverBy,
        IReadOnlyList<Earmark> Goals,
        string Text);

    /// <summary>
    /// Places some of this cycle's extra income: towards a goal (GoalId),
    /// or left as buffer (GoalId empty). FromAccountId, for a goal with an
    /// account of its own, records a transfer into it too. Amount is in
    /// the plan currency, and for a goal in another currency too (it must
    /// match).
    /// </summary>
    public class IncomeAllocationRequest
    {
        public int? GoalId { get; set; }

        public decimal Amount { get; set; }

        public int? FromAccountId { get; set; }

        public DateOnly? Date { get; set; }
    }

    /// <summary>A common irregular cost to start a sinking fund from: its name, icon and how often it usually comes.</summary>
    public record SinkingFundTemplate(string Key, string Name, string Icon, Frequency Frequency, string Hint);

    /// <summary>Words, limits and the rules of section 7 for savings, the same on the phone and the website.</summary>
    public static class Savings
    {
        /// <summary>The days in an average month, to turn months of saving into days.</summary>
        public const decimal DaysPerMonth = 30.4m;

        /// <summary>How many whole cycles the pace averages over.</summary>
        public const int PaceCycles = 3;

        /// <summary>How many cycles the trend shows.</summary>
        public const int TrendCycles = 12;

        public const int DefaultCoverMonths = 3;

        public const int MaxCoverMonths = 24;

        /// <summary>How long before a sinking fund asks to be checked again.</summary>
        public const int ReviewAfterMonths = 12;

        public const string GoalsPart = "Goals";

        public const string SavingsPart = "Savings";

        public const string InvestmentsPart = "Investments";

        /// <summary>The one rule, said the same way everywhere.</summary>
        public const string GrowthRule = "Goals grow only from what you record: contributions, transfers and payday transfers you confirm. A savings account's balance is never taken into a goal on its own.";

        /// <summary>The groups whose lines count as essential spending for the emergency fund.</summary>
        public static readonly IReadOnlyList<CategoryGroup> EssentialGroups = [CategoryGroup.Needs, CategoryGroup.Household, CategoryGroup.DebtRepayment];

        public static readonly IReadOnlyList<SinkingFundTemplate> Templates =
        [
            new("school-fees", "School fees", "mortarboard", Frequency.Quarterly, "Fees each term, uniforms and books."),
            new("insurance", "Insurance", "shield-check", Frequency.Yearly, "Car, house or medical cover paid once a year."),
            new("funeral-cover", "Funeral cover", "heart", Frequency.Yearly, "A yearly premium, or a fund for family funerals."),
            new("festive-season", "Festive season", "gift", Frequency.Yearly, "Gifts, food and travel at the end of the year."),
            new("repairs", "Repairs", "tools", Frequency.Yearly, "The car, the house, the borehole or the geyser."),
            new("annual-subscriptions", "Annual subscriptions", "arrow-repeat", Frequency.Yearly, "Software, memberships and services paid yearly."),
            new("taxes-and-licences", "Taxes and licences", "receipt", Frequency.Yearly, "Vehicle licence, radio licence, rates and tax.")
        ];

        public static string Text(GoalKind kind) => kind switch
        {
            GoalKind.Emergency => "Emergency fund",
            GoalKind.SinkingFund => "Sinking fund",
            _ => "Goal"
        };

        /// <summary>"about 3 days", "about 1 day".</summary>
        public static string Days(int days) => $"about {days} {(days == 1 ? "day" : "days")}";

        /// <summary>
        /// An amount in days of planned saving: amount ÷ monthly saving ×
        /// 30.4, rounded, and at least 1 for any amount above zero. Null
        /// when there is no saving above zero to measure by.
        /// </summary>
        public static int? DaysOf(decimal amount, decimal? monthlySaving)
        {
            if (amount <= 0 || monthlySaving is not { } monthly || monthly <= 0)
                return null;

            var days = Math.Round(amount / monthly * DaysPerMonth, 0, MidpointRounding.AwayFromZero);

            return (int)Math.Max(1, Math.Min(days, 365_000));
        }

        /// <summary>"This delays Goal A by about 3 days." or, with no goal, "That is about 3 days of planned saving."</summary>
        public static string Delay(int days, string? goal) =>
            goal != null ? $"This delays {goal} by {Days(days)}." : $"That is {Days(days)} of planned saving.";
    }
}
