using System.ComponentModel.DataAnnotations;
using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.ViewModels
{
    public class ProjectFormViewModel
    {
        public int? Id { get; set; }

        [Required(ErrorMessage = "Give the project a name.")]
        [StringLength(Projects.MaxName)]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Kind")]
        public ProjectKind Kind { get; set; } = ProjectKind.Personal;

        public ProjectStatus Status { get; set; } = ProjectStatus.Active;

        [Display(Name = "Budget")]
        [Range(0, 9_999_999_999_999, ErrorMessage = "Enter a budget of zero or more.")]
        public decimal Budget { get; set; }

        public Currency Currency { get; set; }

        [Display(Name = "The asset it builds")]
        public int? HoldingId { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        /// <summary>Assets to pick from.</summary>
        public List<Holding> Assets { get; set; } = new();

        public ProjectRequest ToRequest() => new()
        {
            Name = Name,
            Kind = Kind,
            Status = Status,
            Budget = Budget,
            Currency = Currency,
            HoldingId = HoldingId,
            Notes = Notes
        };
    }

    public class ProjectItemFormViewModel
    {
        [Required(ErrorMessage = "Say what is needed.")]
        [StringLength(Projects.MaxItem)]
        public string Description { get; set; } = string.Empty;

        [Display(Name = "Planned cost")]
        [Range(0, 9_999_999_999_999, ErrorMessage = "Enter a planned cost of zero or more.")]
        public decimal PlannedAmount { get; set; }

        [Display(Name = "Needed")]
        [Range(0.01, 1_000_000_000, ErrorMessage = "Enter how many are needed, above zero.")]
        public decimal Quantity { get; set; } = 1;

        [Display(Name = "On hand")]
        [Range(0, 1_000_000_000, ErrorMessage = "Enter how many you have, zero or more.")]
        public decimal QuantityOnHand { get; set; }

        public bool Done { get; set; }

        public ProjectItemRequest ToRequest() => new()
        {
            Description = Description,
            PlannedAmount = PlannedAmount,
            Quantity = Quantity,
            QuantityOnHand = QuantityOnHand,
            // Ticked: done whatever the quantities say. Not ticked: worked out from them.
            Done = Done ? true : null
        };
    }

    public class ProjectDetailsViewModel
    {
        public ProjectDetailResponse Detail { get; init; } = default!;

        /// <summary>The newest entries, for the shared transaction table.</summary>
        public List<Transaction> Entries { get; init; } = new();

        public ProjectItemFormViewModel ItemForm { get; init; } = new();
    }
}
