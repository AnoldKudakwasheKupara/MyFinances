using System.ComponentModel.DataAnnotations;
using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.ViewModels
{
    public class CounterpartyFormViewModel
    {
        [Required(ErrorMessage = "Enter a name.")]
        [StringLength(Counterparties.MaxName)]
        public string Name { get; set; } = string.Empty;

        public CounterpartyKind Kind { get; set; } = CounterpartyKind.Person;

        [StringLength(40)]
        public string? Relationship { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        [Display(Name = "Show in the pickers")]
        public bool IsActive { get; set; } = true;

        public CounterpartyRequest ToRequest() => new()
        {
            Name = Name,
            Kind = Kind,
            Relationship = Relationship,
            Notes = Notes,
            IsActive = IsActive
        };

        public static CounterpartyFormViewModel From(CounterpartyResponse c) => new()
        {
            Name = c.Name,
            Kind = c.Kind,
            Relationship = c.Relationship,
            Notes = c.Notes,
            IsActive = c.IsActive
        };
    }

    public class CounterpartiesIndexViewModel
    {
        public string Q { get; init; } = string.Empty;

        public bool ShowHidden { get; init; }

        public int HiddenCount { get; init; }

        public List<CounterpartyResponse> Rows { get; init; } = new();

        public CounterpartyFormViewModel Form { get; init; } = new();
    }

    public class CounterpartyDetailsViewModel
    {
        public CounterpartyResponse Party { get; init; } = default!;

        public CounterpartyFormViewModel Form { get; init; } = new();

        public List<Transaction> Recent { get; init; } = new();

        public List<Debt> Debts { get; init; } = new();

        /// <summary>Everyone else, to merge into.</summary>
        public List<KeyValuePair<int, string>> Others { get; init; } = new();

        /// <summary>Their standing arrangement as it stands today, if they have one.</summary>
        public ArrangementResponse? Arrangement { get; init; }

        public ArrangementFormViewModel ArrangementForm { get; init; } = new();
    }

    /// <summary>A standing arrangement on the payer's page.</summary>
    public class ArrangementFormViewModel
    {
        [Display(Name = "Agreed amount")]
        [Range(0.01, 9_999_999_999, ErrorMessage = "Enter the agreed amount, above zero.")]
        public decimal? Amount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        [Display(Name = "How often")]
        public ArrangementFrequency Frequency { get; set; } = ArrangementFrequency.Monthly;

        [StringLength(Arrangements.MaxNote)]
        [Display(Name = "Note (optional)")]
        public string? Note { get; set; }

        public ArrangementRequest ToRequest() => new()
        {
            Amount = Amount ?? 0,
            Currency = Currency,
            Frequency = Frequency,
            Note = Note
        };

        public static ArrangementFormViewModel From(ArrangementResponse? a, Currency fallback) => a == null
            ? new ArrangementFormViewModel { Currency = fallback }
            : new ArrangementFormViewModel { Amount = a.Amount, Currency = a.Currency, Frequency = a.Frequency, Note = a.Note };
    }
}
