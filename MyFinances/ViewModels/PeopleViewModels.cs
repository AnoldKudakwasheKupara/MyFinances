using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.ViewModels
{
    /// <summary>The People page: the list on the left, the chosen person on the right.</summary>
    public class PeopleIndexViewModel
    {
        public PeopleResponse List { get; init; } = new([], [], 0);

        /// <summary>"all", "owe" (I owe) or "owed" (owed to me).</summary>
        public string Show { get; init; } = "all";

        public PersonLedgerResponse? Selected { get; init; }

        public List<Account> Accounts { get; init; } = new();

        public IEnumerable<PersonSummaryResponse> Shown => Show switch
        {
            "owe" => List.People.Where(p => p.Amounts.Any(a => a.IOwe > 0)),
            "owed" => List.People.Where(p => p.Amounts.Any(a => a.OwedToMe > 0)),
            _ => List.People
        };
    }
}
