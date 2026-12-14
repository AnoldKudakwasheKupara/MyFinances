using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // Everything here travels as JSON with camelCase names, enums as
    // their names ("Expense", "USD") and dates as yyyy-MM-dd.

    /// <summary>Where the API lives on the website.</summary>
    public static class ApiRoutes
    {
        public const string Root = "api/v1";
    }

    /// <summary>
    /// Why a request was refused, when the app should react to it in a
    /// particular way rather than only show the message. Sent as
    /// "code" next to the problem's title.
    /// </summary>
    public static class ApiErrorCodes
    {
        public const string WrongPassword = "wrong_password";
        public const string LockedOut = "locked_out";
        public const string NotAllowed = "not_allowed";
        public const string TwoFactorRequired = "two_factor_required";
        public const string Refused = "refused";

        /// <summary>The same change is still being saved from an earlier send.</summary>
        public const string InProgress = "in_progress";
    }

    public static class ApiHeaders
    {
        /// <summary>
        /// A Guid the app gives each change it queues. Sent again with the
        /// same key, the change is made once and the first answer returned.
        /// </summary>
        public const string IdempotencyKey = "Idempotency-Key";

        /// <summary>Set on an answer that was kept from an earlier send.</summary>
        public const string Replayed = "Idempotent-Replayed";
    }

    // ---------- Signing in ----------

    public record SignInRequest(string Email, string Password, string? TwoFactorCode = null);

    public record RefreshRequest(string RefreshToken);

    /// <summary>A sign-in the website offers besides the password: Google, GitHub, Facebook or X.</summary>
    public record ExternalProviderResponse(string Scheme, string Name);

    /// <summary>
    /// The phone's half of a sign-in through Google and the like. The
    /// browser comes back to the app with a one-off code; the app sends
    /// it with the secret it made before opening the browser (whose
    /// hash went in the address), so only the app that started the
    /// sign-in can finish it.
    /// </summary>
    public record ExternalTokenRequest(string Code, string Verifier, string? TwoFactorCode = null);

    /// <summary>Where the website sends the browser back to the app.</summary>
    public static class AppSignIn
    {
        public const string CallbackScheme = "myfinances";
        public const string Callback = CallbackScheme + "://signin";
    }

    /// <summary>
    /// The website's answer to a sign-in or refresh. The access token
    /// goes in "Authorization: Bearer"; when it runs out (ExpiresIn
    /// seconds) the refresh token buys a new pair.
    /// </summary>
    public record TokenResponse(string TokenType, string AccessToken, long ExpiresIn, string RefreshToken);

    public record MeResponse(
        int Id,
        string FullName,
        string Email,
        Currency ReportingCurrency,
        string DateFormat,
        ThemePreference Theme,
        int? DefaultAccountId);

    // ---------- Lists ----------

    public record PageResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
    {
        public int TotalPages => PageSize == 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;
    }

    // ---------- Accounts ----------

    public record AccountResponse(
        int Id,
        Guid? ClientId,
        string Name,
        AccountType Type,
        Currency Currency,
        decimal OpeningBalance,
        DateOnly OpeningDate,
        string? Description,
        bool IsArchived,
        decimal Balance,
        bool CurrencyLocked,
        bool ForGoal = false);

    /// <summary>
    /// What the active accounts hold: in total, in the reporting
    /// currency at today's recorded rates, and in each currency as it
    /// is. Amounts with no rate to convert them are listed apart.
    /// </summary>
    public record AccountTotalsResponse(
        Currency ReportingCurrency,
        decimal Total,
        IReadOnlyList<MoneyAmount> Unconverted,
        IReadOnlyList<MoneyAmount> ByCurrency);

    /// <summary>
    /// A new account or a change to one. A ClientId made on the phone
    /// makes a repeated create harmless: the second one returns the
    /// account the first one made.
    /// </summary>
    public class AccountRequest
    {
        public Guid? ClientId { get; set; }

        public string Name { get; set; } = string.Empty;

        public AccountType Type { get; set; } = AccountType.Bank;

        public Currency Currency { get; set; } = Currency.USD;

        public decimal OpeningBalance { get; set; }

        public DateOnly OpeningDate { get; set; }

        public string? Description { get; set; }
    }

    // ---------- Categories ----------

    /// <summary>
    /// Group is where an expense category counts (chosen, or guessed from
    /// its name); null for income. A habit category has its own card and
    /// may have a monthly limit, in the reporting currency.
    /// </summary>
    public record CategoryResponse(
        int Id,
        string Name,
        CategoryKind Kind,
        string Icon,
        bool IsActive,
        CategoryGroup? Group = null,
        bool IsHabit = false,
        decimal? MonthlyLimit = null);

    // ---------- Transactions ----------

    public record TransactionResponse(
        int Id,
        Guid? ClientId,
        DateOnly Date,
        TransactionType Type,
        string Description,
        decimal Amount,
        Currency Currency,
        int AccountId,
        string? AccountName,
        int? ToAccountId,
        string? ToAccountName,
        decimal? ToAmount,
        int? CategoryId,
        string? CategoryName,
        string? CategoryIcon,
        string? Notes,
        string? ReceiptFileName,
        Currency? ReportingCurrency,
        decimal? ReportingAmount,
        bool IsLinked,
        int? CounterpartyId = null,
        string? CounterpartyName = null,
        int? SpenderId = null,
        string? SpenderName = null,
        bool? OutsideArrangement = null,
        int? ProjectId = null,
        string? ProjectName = null,
        TransactionIntent? Intent = null)
    {
        public bool HasReceipt => ReceiptFileName != null;
    }

    /// <summary>
    /// An income, expense or transfer to record, or the new state of
    /// one. Debt, bill and savings-goal entries are made through those
    /// records, not here.
    /// </summary>
    public class TransactionRequest
    {
        public Guid? ClientId { get; set; }

        public TransactionType Type { get; set; }

        public DateOnly Date { get; set; }

        public string Description { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public int AccountId { get; set; }

        public int? ToAccountId { get; set; }

        /// <summary>For a transfer between currencies: what arrived.</summary>
        public decimal? ToAmount { get; set; }

        public int? CategoryId { get; set; }

        /// <summary>Who paid or was paid, by id; for income and expenses only.</summary>
        public int? CounterpartyId { get; set; }

        /// <summary>
        /// Or by name, when CounterpartyId is empty: an existing payer or
        /// payee of that name, else a new one. This is how the phone
        /// adds someone new while offline.
        /// </summary>
        public string? Counterparty { get; set; }

        /// <summary>Who in the household spent it, by id; for expenses only. Empty: not recorded.</summary>
        public int? SpenderId { get; set; }

        /// <summary>
        /// Or by name, when SpenderId is empty: the household member of
        /// that name, else a new one. This is how the phone names someone
        /// while offline.
        /// </summary>
        public string? Spender { get; set; }

        /// <summary>
        /// For an expense to someone with a standing arrangement: true
        /// when this payment is a request outside it, so all of it counts
        /// outside. Empty leaves an entry as it was (older apps send none).
        /// </summary>
        public bool? OutsideArrangement { get; set; }

        /// <summary>
        /// The project it belongs to: spending, or a business project's
        /// sales; never a transfer. Empty leaves an entry as it was (older
        /// apps send none); 0 takes it off its project.
        /// </summary>
        public int? ProjectId { get; set; }

        /// <summary>
        /// Or by name, when the id is unknown or was removed: the project
        /// of that name. Projects are made online, so a name that matches
        /// none leaves the entry without one rather than refusing it.
        /// </summary>
        public string? Project { get; set; }

        /// <summary>
        /// Planned, unplanned or impulse; spending only, never required.
        /// Empty leaves an entry as it was (older apps send none); None
        /// takes the tag off.
        /// </summary>
        public TransactionIntent? Intent { get; set; }

        public string? Notes { get; set; }
    }

    /// <summary>Filters for the transaction list, as query parameters.</summary>
    public class TransactionQuery
    {
        public string? Q { get; set; }

        public DateOnly? From { get; set; }

        public DateOnly? To { get; set; }

        public int? AccountId { get; set; }

        public int? CategoryId { get; set; }

        public int? CounterpartyId { get; set; }

        /// <summary>Only expenses this household member spent.</summary>
        public int? SpenderId { get; set; }

        /// <summary>Only entries tagged to this project.</summary>
        public int? ProjectId { get; set; }

        public TransactionType? Type { get; set; }

        /// <summary>date, amount or description.</summary>
        public string Sort { get; set; } = "date";

        public bool Asc { get; set; }

        public int Page { get; set; } = 1;
    }
}
