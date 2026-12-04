namespace MyFinances.Entities
{
    /// <summary>
    /// Someone in the household whose spending is recorded: the account
    /// holder (always one, the person themselves), a partner, a child.
    /// Expenses point here, so spending adds up per person, the account
    /// holder's with the same detail as everyone else's.
    /// </summary>
    public class HouseholdMember : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        public HouseholdRole Role { get; set; } = HouseholdRole.Other;

        /// <summary>Hidden from the pickers; past entries keep it.</summary>
        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
