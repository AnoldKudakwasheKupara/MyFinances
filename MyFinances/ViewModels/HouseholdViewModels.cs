using System.ComponentModel.DataAnnotations;
using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.ViewModels
{
    public class MemberFormViewModel
    {
        public int? Id { get; set; }

        [Required(ErrorMessage = "Enter a name.")]
        [StringLength(Household.MaxName)]
        public string Name { get; set; } = string.Empty;

        public HouseholdRole Role { get; set; } = HouseholdRole.Partner;

        public bool IsAccountHolder => Role == HouseholdRole.AccountHolder;

        public MemberRequest ToRequest() => new()
        {
            Name = Name,
            Role = Role,
            IsActive = true
        };

        public static MemberFormViewModel From(MemberResponse m) => new()
        {
            Id = m.Id,
            Name = m.Name,
            Role = m.Role
        };
    }

    public class HouseholdViewModel
    {
        public List<MemberResponse> Members { get; init; } = new();

        public MemberFormViewModel Form { get; init; } = new();
    }
}
