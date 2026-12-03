namespace MyFinances.Entities
{
    /// <summary>
    /// A change the app sent with an Idempotency-Key, and the answer it
    /// got. When the same key arrives again (the phone lost the first
    /// answer and sent the change once more) the stored answer is
    /// returned and nothing is done twice.
    /// </summary>
    public class ApiRequest : IUserOwned
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public Guid Key { get; set; }

        public string Method { get; set; } = string.Empty;

        public string Path { get; set; } = string.Empty;

        /// <summary>0 while the change is still being made.</summary>
        public int StatusCode { get; set; }

        public string? Body { get; set; }

        public DateTime CreatedAt { get; set; }
    }
}
