using MyFinances.Entities;

namespace MyFinances.Contracts
{
    // ---------- Starting position ----------

    /// <summary>An account as the starting position shows it: what it holds on the date asked about.</summary>
    public record StartAccount(int Id, string Name, AccountType Type, Currency Currency, decimal OpeningBalance, DateOnly OpeningDate, decimal Balance, bool IsArchived);

    /// <summary>
    /// A goal's starting point: AlreadySaved is what was set aside before
    /// the records began (empty when none was given); Saved is everything
    /// in it now; AccountId is where its money is held.
    /// </summary>
    public record StartGoal(int Id, string Name, GoalKind Kind, Currency Currency, decimal Target, decimal? AlreadySaved, decimal Saved, int? AccountId, string? AccountName);

    /// <summary>An investment holding: its latest value and, if known, the amount put in.</summary>
    public record StartInvestment(int Id, string Name, Currency Currency, decimal? Value, DateOnly? ValuedOn, decimal? AmountPutIn);

    /// <summary>Someone who owes, or is owed: a debt, with what is still outstanding.</summary>
    public record StartPerson(int DebtId, DebtDirection Direction, string Person, string Description, decimal Outstanding, Currency Currency, DateOnly StartDate);

    /// <summary>
    /// Where money stood when the records began, all optional and all
    /// editable later: the ledger start date (saving rate, totals and goal
    /// pace count from it), account balances on a date, what each goal
    /// already had, investments, and who owes whom. AsOf is the date the
    /// balances are shown for. Earmarks shows each account's money set
    /// aside for goals and what is not set aside.
    /// </summary>
    public record StartingPositionResponse(
        DateOnly? LedgerStart,
        DateOnly AsOf,
        Currency Currency,
        IReadOnlyList<StartAccount> Accounts,
        IReadOnlyList<StartGoal> Goals,
        IReadOnlyList<StartInvestment> Investments,
        IReadOnlyList<StartPerson> People,
        IReadOnlyList<AccountEarmarks> Earmarks,
        string ImportNote);

    /// <summary>An account's balance on the starting date; empty leaves it as it is.</summary>
    public class StartBalanceRequest
    {
        public int AccountId { get; set; }

        public decimal? Balance { get; set; }
    }

    /// <summary>
    /// What a goal already had: empty leaves it, 0 takes it away. AccountId
    /// is where it is held (empty: not in an account); the goals held in
    /// one account never come to more than its balance.
    /// </summary>
    public class StartGoalRequest
    {
        public int GoalId { get; set; }

        public decimal? AlreadySaved { get; set; }

        public int? AccountId { get; set; }
    }

    /// <summary>An investment's value on the starting date and, if known, the amount put in. Empty HoldingId adds one.</summary>
    public class StartInvestmentRequest
    {
        public int? HoldingId { get; set; }

        public string? Name { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        public decimal? Value { get; set; }

        public decimal? AmountPutIn { get; set; }
    }

    /// <summary>Someone who owes you or whom you owe, added as a debt with nothing written to the ledger.</summary>
    public class StartPersonRequest
    {
        public DebtDirection Direction { get; set; }

        public string Person { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public Currency Currency { get; set; } = Currency.USD;

        public DateOnly? Date { get; set; }

        public string? Description { get; set; }
    }

    /// <summary>
    /// The starting position to save. Every part is optional. AsOf is the
    /// date the balances and values hold on (today when left out).
    /// LedgerStart sets the ledger start date; ClearLedgerStart takes it away.
    /// </summary>
    public class StartingPositionRequest
    {
        public DateOnly? AsOf { get; set; }

        public DateOnly? LedgerStart { get; set; }

        public bool ClearLedgerStart { get; set; }

        public List<StartBalanceRequest> Accounts { get; set; } = new();

        public List<StartGoalRequest> Goals { get; set; } = new();

        public List<StartInvestmentRequest> Investments { get; set; } = new();

        public List<StartPersonRequest> People { get; set; } = new();
    }

    /// <summary>What saving the starting position did, and the page as it now stands.</summary>
    public record StartingPositionSaved(string Message, StartingPositionResponse Position);

    public static class StartingPosition
    {
        /// <summary>Said where import will be offered (Phase 8).</summary>
        public const string ImportNote = "Have a spreadsheet of balances? Import it on the website (Activity › Import) and choose \"Use these as my starting balances\".";

        public const string LedgerStartHelp = "Your saving rate, totals and goal pace count from this date, so months you never recorded do not pull them down.";
    }
}
