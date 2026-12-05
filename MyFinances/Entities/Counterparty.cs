namespace MyFinances.Entities
{
    /// <summary>
    /// Someone money comes from or goes to: an employer, a client, a
    /// relative, a church, a shop, a landlord. Entries and debts point
    /// here, so totals add up per person. Names and notes describe
    /// relationships and are treated as personal data.
    /// </summary>
    public class Counterparty : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public string Name { get; set; } = string.Empty;

        /// <summary>The name with spaces tidied and in capitals, so one person is never two.</summary>
        public string NormalizedName { get; set; } = string.Empty;

        public CounterpartyKind Kind { get; set; }

        /// <summary>A short word such as family, friend, church or work.</summary>
        public string? Relationship { get; set; }

        public string? Notes { get; set; }

        /// <summary>Hidden from the pickers; past entries keep it.</summary>
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// The day to remind the person to ask for repayment (People ›
        /// Set a reminder). Shown while they still owe something; empty
        /// is no reminder.
        /// </summary>
        public DateOnly? RemindOn { get; set; }

        /// <summary>
        /// "Was this a gift or a loan?" is not asked about this person
        /// before this day: answering "Gift" sets it a while ahead.
        /// </summary>
        public DateOnly? GiftAskAfter { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
