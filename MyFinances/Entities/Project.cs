namespace MyFinances.Entities
{
    /// <summary>
    /// Something being built or run with its own budget: a house, a
    /// wedding, a small shop. Spending is tagged to it from the ledger
    /// (<see cref="Transaction.ProjectId"/>), so the project's figures
    /// always add up to its entries. A business project also takes its
    /// sales in. When it builds an asset (<see cref="HoldingId"/>), its
    /// spending is added to that asset's cost.
    /// </summary>
    public class Project : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        /// <summary>What it should cost in all, in <see cref="Currency"/>. Zero: no budget set.</summary>
        public decimal Budget { get; set; }

        public Currency Currency { get; set; }

        public ProjectStatus Status { get; set; } = ProjectStatus.Active;

        /// <summary>Empty is personal.</summary>
        public ProjectKind? Kind { get; set; }

        /// <summary>The asset it builds, if any; its spending is added to that asset's cost.</summary>
        public int? HoldingId { get; set; }

        public Holding? Holding { get; set; }

        public string? Notes { get; set; }

        public List<ProjectItem> Items { get; set; } = new();

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }

        public bool IsBusiness => Kind == ProjectKind.Business;
    }

    /// <summary>
    /// One thing the project needs, for planning: how many are needed and
    /// how many are already on hand, so what is still to buy (and roughly
    /// what it will cost) shows. The money itself comes from the ledger.
    /// </summary>
    public class ProjectItem : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int ProjectId { get; set; }

        public Project? Project { get; set; }

        public string Description { get; set; } = string.Empty;

        /// <summary>The planned cost of the whole quantity, in the project's currency.</summary>
        public decimal PlannedAmount { get; set; }

        public decimal Quantity { get; set; } = 1;

        public decimal QuantityOnHand { get; set; }

        /// <summary>Ticked off by hand, whatever the quantities say. Empty: worked out from them.</summary>
        public bool? Done { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
