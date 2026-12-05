using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Tips and saving advice ----------

    /// <summary>Where a tip's one action goes.</summary>
    public enum TipAction
    {
        Savings,
        WhatIf,
        EmergencyFund,
        Split,
        Payday,
        Plan
    }

    /// <summary>
    /// One tip: its reason in the person's own numbers and one action.
    /// "Not now" snoozes its kind for a month; "Don't show this kind" mutes it.
    /// </summary>
    public record TipResponse(
        string Kind,
        string Title,
        string Reason,
        string ActionText,
        TipAction Action,
        string Link,
        string Guidance);

    /// <summary>
    /// A starting point for saving, by the kind of income a person lives
    /// on (4.20). Widely used rules of thumb, shown with the reasoning,
    /// never rules.
    /// </summary>
    public record SavingSituation(
        IncomeKind Kind,
        string Name,
        decimal? StartPercent,
        decimal? AimPercent,
        string Start,
        string Aim,
        string EmergencyFund,
        string Note);

    /// <summary>
    /// The person's saving rate against the starting point and aim for
    /// their situation, for the benchmark meter on the Save view.
    /// </summary>
    public record SavingAdvice(
        SavingSituation Situation,
        decimal? Rate,
        string RateLabel,
        decimal? Income,
        decimal? StartAmount,
        decimal? AimAmount,
        string Text,
        string Guidance);

    /// <summary>A goal's plan date now and with the extra saving.</summary>
    public record WhatIfGoal(int GoalId, string Name, DateOnly? Was, DateOnly? Now, string WasText, string NowText, int? DaysSooner);

    /// <summary>A plan line that could give some of the extra saving.</summary>
    public record WhatIfTrim(int LineId, string Name, decimal Planned, decimal Trim);

    /// <summary>
    /// "What if I saved more?": the effect of saving <see cref="Extra"/>
    /// more a month on the goals' plan dates, and where in the plan the
    /// money could come from. Nothing changes until Apply, which lowers
    /// those lines from <see cref="AppliesFrom"/>.
    /// </summary>
    public record WhatIfResponse(
        Currency Currency,
        decimal Extra,
        decimal? PlannedSaving,
        decimal? NewSaving,
        decimal? Rate,
        decimal? NewRate,
        IReadOnlyList<WhatIfGoal> Goals,
        IReadOnlyList<WhatIfTrim> Trims,
        decimal NotFound,
        DateOnly AppliesFrom,
        string Text);

    public class WhatIfRequest
    {
        public decimal Extra { get; set; }
    }

    /// <summary>What Apply or a split did, in words, and the Save view as it now stands.</summary>
    public record SavingsChanged(string Message, SavingsResponse Savings);

    /// <summary>A share of extra income: a goal, the buffer, or to spend (left unplaced).</summary>
    public record SplitPart(string Key, int? GoalId, string Name, decimal Amount, decimal Percent);

    public class SplitPartRequest
    {
        /// <summary>A goal; empty with <see cref="Buffer"/> for the buffer.</summary>
        public int? GoalId { get; set; }

        public bool Buffer { get; set; }

        public decimal Amount { get; set; }
    }

    /// <summary>Places extra income in several goals and the buffer at once; what is left stays to spend.</summary>
    public class SplitRequest
    {
        public List<SplitPartRequest> Parts { get; set; } = new();

        public int? FromAccountId { get; set; }
    }

    public static class Tips
    {
        public const string Guidance = "General guidance, not personal financial advice.";

        /// <summary>At most one tip in this many days.</summary>
        public const int EveryDays = 7;

        /// <summary>"Not now" hides a tip for this long.</summary>
        public const int SnoozeDays = 30;

        /// <summary>Tips wait for this many entries…</summary>
        public const int MinEntries = 3;

        /// <summary>…and about a month of history.</summary>
        public const int MinDays = 28;

        public const string PayYourselfFirst = "pay-yourself-first";
        public const string StartingRate = "starting-rate";
        public const string EmergencyFund = "emergency-fund";
        public const string Windfall = "windfall";
        public const string Jar = "jar";

        public static readonly IReadOnlyList<string> Kinds = [Windfall, EmergencyFund, PayYourselfFirst, StartingRate, Jar];

        public static string Name(string kind) => kind switch
        {
            PayYourselfFirst => "Pay yourself first",
            StartingRate => "A starting rate for saving",
            EmergencyFund => "An emergency fund",
            Windfall => "Extra money",
            Jar => "A saving jar",
            _ => kind
        };

        /// <summary>The 4.20 table: suggested saving by situation.</summary>
        public static readonly IReadOnlyList<SavingSituation> Situations =
        [
            new(IncomeKind.Job, "Job, regular pay", 10, 20, "10%", "20%",
                "3 months of essentials (6 with dependants or one income)", "Pay yourself first: move it on payday."),
            new(IncomeKind.Business, "Own business, income varies", 10, 25, "10% of your lowest month", "20 to 30% in good months",
                "6 months of personal essentials", "Save more in strong months; keep tax money apart."),
            new(IncomeKind.Casual, "Side work or gigs", 20, 30, "20% of each payment", "30%",
                "Counted on the steady part only", "Set some aside the day it arrives."),
            new(IncomeKind.Allowance, "Learner on an allowance", 10, 20, "10%", "20%",
                "About 4 weeks of spending", "Save 2 of every 10 you get. Start with a goal you can reach soon."),
            new(IncomeKind.Support, "Supported by family", 5, 10, "A small regular amount", "5 to 10%",
                "1 month of spending", "A small habit matters more than the amount."),
            new(IncomeKind.Benefit, "Pension or fixed benefit", null, null, "Keep a buffer rather than a rate", "1 to 3 months of bills in reserve",
                "3 months of essentials", "The aim is to cover bills when something unexpected happens.")
        ];

        /// <summary>The situation for an income kind; investments and other income read as regular pay.</summary>
        public static SavingSituation Situation(IncomeKind kind) =>
            Situations.FirstOrDefault(s => s.Kind == kind) ?? Situations[0];

        /// <summary>The suggested split of extra money: half to the first goal, 30% buffer, 20% to spend.</summary>
        public const decimal GoalShare = 50, BufferShare = 30, SpendShare = 20;
    }
}
