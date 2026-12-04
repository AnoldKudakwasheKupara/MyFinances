namespace MyFinances.Entities
{
    /// <summary>
    /// A standing arrangement with a payee: an agreed amount, how often
    /// it is paid and a short note ("school fees each term", "help when
    /// asked, from the buffer"). Payments beyond it in a period count as
    /// outside the arrangement, so the year shows the real total.
    /// One per payee.
    /// </summary>
    public class Arrangement : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int CounterpartyId { get; set; }

        public Counterparty? Counterparty { get; set; }

        /// <summary>The agreed amount each period; case by case, the usual most for one request.</summary>
        public decimal Amount { get; set; }

        public Currency Currency { get; set; }

        public ArrangementFrequency Frequency { get; set; }

        public string? Note { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
