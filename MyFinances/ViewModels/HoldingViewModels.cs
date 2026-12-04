using System.ComponentModel.DataAnnotations;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.ViewModels
{
    public class HoldingFormViewModel
    {
        public int? Id { get; set; }

        public HoldingKind Kind { get; set; } = HoldingKind.Asset;

        [Required]
        [StringLength(100)]
        public string Name { get; set; } = string.Empty;

        public HoldingCategory Category { get; set; } = HoldingCategory.Property;

        public Currency Currency { get; set; }

        [Display(Name = "Acquired on")]
        public DateOnly? AcquiredOn { get; set; }

        [Display(Name = "Current value")]
        [Range(0, 9_999_999_999_999, ErrorMessage = "Enter a value of zero or more.")]
        public decimal? Value { get; set; }

        [Display(Name = "Valued on")]
        public DateOnly ValuedOn { get; set; } = UserPreferences.Today;

        /// <summary>For an asset: what was paid or put in, so it can show its gain or loss. Optional.</summary>
        [Display(Name = "Amount put in")]
        [Range(0, 9_999_999_999_999, ErrorMessage = "Enter an amount of zero or more.")]
        public decimal? AmountPutIn { get; set; }

        [Display(Name = "Sold or settled")]
        public bool IsClosed { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }
    }

    public class ValuationFormViewModel
    {
        public DateOnly Date { get; set; } = UserPreferences.Today;

        [Range(0, 9_999_999_999_999, ErrorMessage = "Enter a value of zero or more.")]
        public decimal Value { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }
    }

    public class HoldingsIndexViewModel
    {
        public NetWorthStatement Statement { get; init; } = new();

        public List<(Holding Holding, HoldingValuation? Latest)> Holdings { get; init; } = new();

        /// <summary>Each asset's cost against its value, by holding id; liabilities have none.</summary>
        public Dictionary<int, MyFinances.Contracts.HoldingCostResponse> Costs { get; init; } = new();

        /// <summary>Projects that are not done, for the Invest view.</summary>
        public List<MyFinances.Contracts.ProjectResponse> Projects { get; init; } = new();

        public int ProjectCount { get; init; }

        /// <summary>Net worth at each month end, oldest first.</summary>
        public List<(DateOnly Month, NetWorthStatement Statement)> Trend { get; init; } = new();
    }

    public class HoldingDetailsViewModel
    {
        public Holding Holding { get; init; } = default!;

        public MyFinances.Contracts.HoldingCostResponse? Cost { get; init; }

        public List<MyFinances.Contracts.ProjectResponse> Projects { get; init; } = new();
    }
}
