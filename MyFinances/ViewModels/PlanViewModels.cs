using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.ViewModels
{
    /// <summary>The Plan section's month view: one cycle, or the welcome when there is no plan yet.</summary>
    public class PlanMonthViewModel
    {
        public PlanMonthResponse Month { get; init; } = default!;

        public bool HasBudgets { get; init; }

        /// <summary>The household, to name a personal allowance's member.</summary>
        public Dictionary<int, string> Members { get; init; } = new();
    }

    /// <summary>
    /// The plan editor. The rows post as Incomes[i] and Lines[i]; a
    /// line's Target is "c:12" for a category or "g:Needs" for a group,
    /// so one list offers both.
    /// </summary>
    public class PlanFormViewModel
    {
        public string? Name { get; set; } = "My plan";

        public int PayDay { get; set; } = 1;

        public Currency Currency { get; set; }

        public PlanStart From { get; set; } = PlanStart.ThisCycle;

        /// <summary>The day the plan starts, when From is a date chosen.</summary>
        public DateOnly? StartDate { get; set; }

        /// <summary>The last day of the first cycle, when set by hand.</summary>
        public DateOnly? FirstCycleEnd { get; set; }

        public string? Notes { get; set; }

        public List<PlanIncomeForm> Incomes { get; set; } = new();

        public List<PlanLineForm> Lines { get; set; } = new();

        // What the page shows around the form.

        public PlansResponse? Overview { get; set; }

        public List<Category> Categories { get; set; } = new();

        public List<MemberResponse> Members { get; set; } = new();

        public List<string> Payers { get; set; } = new();

        /// <summary>Today's recorded rates, from → to → rate, for the live saving figure.</summary>
        public Dictionary<string, Dictionary<string, decimal>> Rates { get; set; } = new();

        public PlanRequest ToRequest() => new()
        {
            Name = Name,
            PayDay = PayDay,
            Currency = Currency,
            From = From,
            StartDate = StartDate,
            FirstCycleEnd = FirstCycleEnd,
            Notes = Notes,
            Incomes = Incomes
                .Where(i => !string.IsNullOrWhiteSpace(i.Source) || (i.ExpectedAmount ?? 0) != 0)
                .Select(i => new PlanIncomeRequest
                {
                    Key = i.Key,
                    Source = i.Source,
                    ExpectedAmount = i.ExpectedAmount ?? 0,
                    Currency = i.Currency,
                    Frequency = IncomeKinds.Legacy(i.HowOften),
                    HowOften = i.HowOften,
                    Kind = i.Kind,
                    // The website always sends the kind, so an empty lowest amount means none.
                    LowestUsualAmount = i.LowestUsualAmount ?? 0,
                    IsGuaranteed = i.IsGuaranteed && i.HowOften != IncomeFrequency.Irregular
                })
                .ToList(),
            Lines = Lines
                .Where(l => !string.IsNullOrWhiteSpace(l.Target) || l.MemberId != null || !string.IsNullOrWhiteSpace(l.Counterparty)
                    || (!string.IsNullOrWhiteSpace(l.Name) && string.IsNullOrWhiteSpace(l.ParentKey)))
                .Select(l => new PlanLineRequest
                {
                    Key = l.Key,
                    ParentKey = string.IsNullOrWhiteSpace(l.ParentKey) ? null : l.ParentKey,
                    Counterparty = string.IsNullOrWhiteSpace(l.ParentKey) ? null : l.Counterparty,
                    Name = l.Name,
                    CategoryId = l.Target?.StartsWith("c:") == true && int.TryParse(l.Target[2..], out var c) ? c : null,
                    Group = l.Target?.StartsWith("g:") == true && Enum.TryParse<CategoryGroup>(l.Target[2..], out var g) ? g : null,
                    MemberId = l.MemberId,
                    Mode = l.Mode,
                    Value = l.Value ?? 0,
                    SourceKey = l.Mode == PlanLineMode.PercentOfIncome ? l.SourceKey : null,
                    Behaviour = l.Behaviour,
                    Rollover = l.Rollover,
                    Ceiling = l.Ceiling,
                    Notes = l.Notes
                })
                .ToList()
        };

        public static PlanFormViewModel Of(PlanResponse plan) => new()
        {
            Name = plan.Name,
            PayDay = plan.PayDay,
            Currency = plan.Currency,
            FirstCycleEnd = plan.FirstCycleEnd,
            Notes = plan.Notes,
            Incomes = plan.Incomes.Select(i => new PlanIncomeForm
            {
                Key = i.Key,
                Source = i.Source,
                ExpectedAmount = i.ExpectedAmount,
                Currency = i.Currency,
                HowOften = i.HowOften,
                Kind = i.Kind,
                LowestUsualAmount = i.LowestUsualAmount,
                IsGuaranteed = i.IsGuaranteed
            }).ToList(),
            Lines = plan.Lines.Select(l => new PlanLineForm
            {
                Key = l.Key,
                ParentKey = l.ParentKey,
                Counterparty = l.Counterparty,
                Name = l.Label,
                Target = l.CategoryId != null ? $"c:{l.CategoryId}" : l.Group != null ? $"g:{l.Group}" : null,
                MemberId = l.MemberId,
                Mode = l.Mode,
                Value = l.Value,
                SourceKey = l.SourceKey,
                Behaviour = l.Behaviour,
                Rollover = l.Rollover,
                Ceiling = l.Ceiling,
                Notes = l.Notes
            }).ToList()
        };
    }

    public class PlanIncomeForm
    {
        public string? Key { get; set; }

        public string? Source { get; set; }

        public decimal? ExpectedAmount { get; set; }

        public Currency Currency { get; set; }

        public IncomeFrequency HowOften { get; set; } = IncomeFrequency.Monthly;

        public IncomeKind Kind { get; set; } = IncomeKind.Job;

        /// <summary>A business owner's lean month: counted instead of the usual amount when it can be counted on.</summary>
        public decimal? LowestUsualAmount { get; set; }

        public bool IsGuaranteed { get; set; } = true;
    }

    public class PlanLineForm
    {
        /// <summary>Names the line for its sub-lines, which carry it as ParentKey.</summary>
        public string? Key { get; set; }

        public string? ParentKey { get; set; }

        /// <summary>For a sub-line: the payee whose spending it takes, by name.</summary>
        public string? Counterparty { get; set; }

        public string? Name { get; set; }

        public string? Target { get; set; }

        public int? MemberId { get; set; }

        public PlanLineMode Mode { get; set; } = PlanLineMode.Fixed;

        public decimal? Value { get; set; }

        public string? SourceKey { get; set; }

        public PlanLineBehaviour Behaviour { get; set; } = PlanLineBehaviour.Variable;

        public bool Rollover { get; set; }

        public decimal? Ceiling { get; set; }

        public string? Notes { get; set; }
    }

    /// <summary>How a verdict or a line status looks on the website: a tone and an icon, always with words.</summary>
    public static class PlanLook
    {
        public static string Tone(PlanVerdict verdict) => verdict switch
        {
            PlanVerdict.OnTrack => "tone-green",
            PlanVerdict.AtRisk => "tone-amber",
            _ => "tone-rose"
        };

        public static string Icon(PlanVerdict verdict) => verdict switch
        {
            PlanVerdict.OnTrack => "check-circle",
            PlanVerdict.AtRisk => "exclamation-triangle",
            _ => "exclamation-octagon"
        };

        public static string Tone(PlanLineStatus status, PlanLineStatus? projected) =>
            status == PlanLineStatus.Over ? "tone-rose"
            : status == PlanLineStatus.Stretch || projected is PlanLineStatus.Over or PlanLineStatus.Stretch ? "tone-amber"
            : "tone-green";

        public static string Icon(PlanLineStatus status, PlanLineStatus? projected) =>
            status == PlanLineStatus.Over ? "exclamation-octagon"
            : status == PlanLineStatus.Stretch || projected is PlanLineStatus.Over or PlanLineStatus.Stretch ? "exclamation-triangle"
            : "check-circle";

        /// <summary>The guide's badge for a verdict (.mf-badge--ok, --stretch, --over).</summary>
        public static string Badge(PlanVerdict verdict) => verdict switch
        {
            PlanVerdict.OnTrack => "mf-badge--ok",
            PlanVerdict.AtRisk => "mf-badge--stretch",
            _ => "mf-badge--over"
        };

        /// <summary>The guide's badge for a line: over, stretching or heading that way, or on track.</summary>
        public static string Badge(PlanLineStatus status, PlanLineStatus? projected) =>
            status == PlanLineStatus.Over ? "mf-badge--over"
            : status == PlanLineStatus.Stretch || projected is PlanLineStatus.Over or PlanLineStatus.Stretch ? "mf-badge--stretch"
            : "mf-badge--ok";

        /// <summary>The tone class a plan bar takes (.mf-plan--over or --stretch), empty when fine.</summary>
        public static string Bar(PlanLineStatus status) => status switch
        {
            PlanLineStatus.Over => "mf-plan--over",
            PlanLineStatus.Stretch => "mf-plan--stretch",
            _ => ""
        };

        public static string Meter(PlanLineStatus status) => status switch
        {
            PlanLineStatus.Over => "is-over",
            PlanLineStatus.Stretch => "is-warning",
            _ => ""
        };
    }
}
