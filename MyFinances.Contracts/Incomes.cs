using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Money coming in, for everyone ----------

    /// <summary>A kind of source with its plain words: who it is for, what we ask, and how sure it is by default.</summary>
    public record IncomeKindInfo(IncomeKind Kind, string Name, string Icon, string Help, bool CountOnByDefault, bool AsksLowest);

    /// <summary>
    /// A plan line a template offers: its plain name, the expense
    /// category it takes (found, or added when the template was asked
    /// for) and its group. Value is a starting amount; 0 leaves it to the
    /// person.
    /// </summary>
    public record PlanLineTemplate(string Name, string Icon, int CategoryId, CategoryGroup Group, PlanLineBehaviour Behaviour, decimal Value);

    /// <summary>
    /// Lines for a learner on an allowance, ready to add to the plan
    /// editor (nothing is saved to the plan until the plan is saved). The
    /// saving jar is what is left after the lines, the plan's saving;
    /// SavingJarGoalId is a goal of that name, when there is one.
    /// </summary>
    public record PlanTemplateResponse(string Key, string Name, string Text, IReadOnlyList<PlanLineTemplate> Lines, int? SavingJarGoalId, string? SavingJar);

    /// <summary>
    /// The rules for money coming in (section 4.19 of the improvement
    /// plan), the same on the phone and the website.
    /// </summary>
    /// <remarks>
    /// The counted amount: money that can be counted on (guaranteed) sets
    /// the plan. When it has a lowest usual amount, that is what is
    /// counted, as a monthly figure, not the expected amount: a business
    /// owner plans on a lean month, and anything above it arrives as
    /// extra. Money that comes and goes is never counted, nor is money that
    /// comes whenever (Irregular), which has no expected amount at all.
    /// </remarks>
    public static class IncomeKinds
    {
        public static readonly IReadOnlyList<IncomeKindInfo> All =
        [
            new(IncomeKind.Job, "Job", "briefcase",
                "Take-home pay from an employer. Your cycle starts on payday.", true, false),
            new(IncomeKind.Business, "Own business", "shop",
                "What you pay yourself from the business (the draw) is your income. Keep the business money apart: moving money from the business to you is a transfer, so it is neither counted twice nor lost. Give your lowest usual month and the plan counts that.", true, true),
            new(IncomeKind.Casual, "Side work or gigs", "laptop",
                "Freelance or casual work. It comes and goes, so it shows as extra when it arrives.", false, false),
            new(IncomeKind.Allowance, "Pocket money or allowance", "wallet2",
                "Money from a parent or guardian, weekly, monthly or whenever. Costs someone else pays, such as fees, are left out unless you want to track them.", true, false),
            new(IncomeKind.Support, "Help from family or friends", "people",
                "Help from someone close. It shows where your money came from without being treated as a salary.", false, false),
            new(IncomeKind.Benefit, "Grant, bursary, pension or benefit", "bank",
                "A grant, bursary, pension or benefit paid on set dates.", true, false),
            new(IncomeKind.Investment, "Rent, interest or investments", "graph-up-arrow",
                "Rent, interest or dividends. Count on it only when it is regular.", false, false),
            new(IncomeKind.Other, "Other", "plus-circle",
                "Anything else. Say how sure it is.", true, false)
        ];

        public static IncomeKindInfo Info(IncomeKind kind) => All.FirstOrDefault(k => k.Kind == kind) ?? All[^1];

        public static string Text(IncomeKind kind) => Info(kind).Name;

        /// <summary>"I can count on it" for a job, a business draw, an allowance, a benefit and other; "it comes and goes" for the rest.</summary>
        public static bool CountOnByDefault(IncomeKind kind) => Info(kind).CountOnByDefault;

        public static string Text(IncomeFrequency frequency) => frequency switch
        {
            IncomeFrequency.Weekly => "Weekly",
            IncomeFrequency.Fortnightly => "Every two weeks",
            IncomeFrequency.Quarterly => "Every three months",
            IncomeFrequency.Yearly => "Yearly",
            IncomeFrequency.Irregular => "Whenever it comes",
            _ => "Monthly"
        };

        /// <summary>The nearest frequency older apps know, sent alongside the real one.</summary>
        public static Frequency Legacy(IncomeFrequency frequency) => frequency switch
        {
            IncomeFrequency.Weekly or IncomeFrequency.Fortnightly => Frequency.Weekly,
            IncomeFrequency.Quarterly => Frequency.Quarterly,
            IncomeFrequency.Yearly => Frequency.Yearly,
            _ => Frequency.Monthly
        };

        public static IncomeFrequency From(Frequency frequency) => frequency switch
        {
            Frequency.Weekly => IncomeFrequency.Weekly,
            Frequency.Quarterly => IncomeFrequency.Quarterly,
            Frequency.Yearly => IncomeFrequency.Yearly,
            _ => IncomeFrequency.Monthly
        };

        /// <summary>A first guess at the kind for a payer: an employer is a job.</summary>
        public static IncomeKind Guess(CounterpartyKind? payer) => payer == CounterpartyKind.Employer ? IncomeKind.Job : IncomeKind.Other;

        /// <summary>The money is counted on: marked guaranteed, and not money that comes whenever.</summary>
        public static bool IsCounted(bool isGuaranteed, IncomeFrequency frequency) => isGuaranteed && frequency != IncomeFrequency.Irregular;

        /// <summary>
        /// The monthly amount the plan works with, in the income's own
        /// currency: the lowest usual amount when it is set and the money
        /// is counted on, else the expected amount; nothing for money that
        /// comes whenever.
        /// </summary>
        public static decimal Monthly(decimal expected, IncomeFrequency frequency, bool isGuaranteed, decimal? lowest) =>
            Plans.Monthly(IsCounted(isGuaranteed, frequency) && lowest is > 0 ? lowest.Value : expected, frequency);

        /// <summary>The cycle starts on payday for a job, and on the 1st for everyone else.</summary>
        public static int DefaultPayDay(IEnumerable<IncomeKind> kinds, int payday) =>
            kinds.Contains(IncomeKind.Job) ? Math.Clamp(payday, 1, 28) : 1;

        public const string LearnerKey = "learner";

        /// <summary>The learner template's lines, by plain name, with the category names each may already have.</summary>
        public static readonly IReadOnlyList<(string Name, string Icon, CategoryGroup Group, PlanLineBehaviour Behaviour, string[] Categories)> LearnerLines =
        [
            ("Data and airtime", "wifi", CategoryGroup.Needs, PlanLineBehaviour.Variable, ["Data and Airtime", "Internet and Mobile Data"]),
            ("Transport", "bus-front", CategoryGroup.Needs, PlanLineBehaviour.Variable, ["Transport", "Transport and Fuel"]),
            ("Lunch and snacks", "cup-hot", CategoryGroup.Needs, PlanLineBehaviour.Variable, ["Lunch and Snacks"]),
            ("Supplies", "pencil", CategoryGroup.Needs, PlanLineBehaviour.Lumpy, ["School Supplies", "Supplies", "Stationery"]),
            ("Fun", "controller", CategoryGroup.Wants, PlanLineBehaviour.Variable, ["Fun", "Entertainment"])
        ];

        public const string SavingJar = "Saving jar";
    }
}
