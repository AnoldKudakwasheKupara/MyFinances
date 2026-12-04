using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    /// <summary>
    /// One signed-up person with the services the app would give them,
    /// built by hand instead of through a web request. Each test makes
    /// its own, so tests never see each other's records.
    /// </summary>
    public sealed class Person : IAsyncDisposable
    {
        public int Id { get; private init; }

        public CurrentUser User { get; private init; } = default!;

        public ApplicationDbContext Db { get; private init; } = default!;

        public UserPreferences Preferences { get; private init; } = default!;

        public CurrencyService Currency { get; private init; } = default!;

        public BalanceService Balances { get; private init; } = default!;

        public LedgerService Ledger { get; private init; } = default!;

        public BudgetService Budgets { get; private init; } = default!;

        public GoalService Goals { get; private init; } = default!;

        public DebtService Debts { get; private init; } = default!;

        public CounterpartyService Counterparties { get; private init; } = default!;

        public HouseholdService Household { get; private init; } = default!;

        public BillService Bills { get; private init; } = default!;

        public NetWorthService NetWorth { get; private init; } = default!;

        public Analytics Analytics { get; private init; } = default!;

        public PlanService Plans { get; private init; } = default!;

        public ArrangementService Arrangements { get; private init; } = default!;

        public SavingsService Savings { get; private init; } = default!;

        public DrawdownService Drawdowns { get; private init; } = default!;

        public StartService Start { get; private init; } = default!;

        public PeopleService People { get; private init; } = default!;

        public ProjectService Projects { get; private init; } = default!;

        public HabitService Habits { get; private init; } = default!;

        public ReviewService Reviews { get; private init; } = default!;

        public WatchService Watch { get; private init; } = default!;

        public TipService Tips { get; private init; } = default!;

        public RecurringService Recurring { get; private init; } = default!;

        public Services.Importing.ImportService Imports { get; private init; } = default!;

        public MatchRuleService Rules { get; private init; } = default!;

        public HistoryService History { get; private init; } = default!;

        public static async Task<Person> SignUpAsync(TestDatabase database, Entities.Currency reporting = Entities.Currency.USD)
        {
            int id;

            var setupUser = new CurrentUser(null);

            await using (var setup = database.NewContext(setupUser))
            {
                var user = new ApplicationUser
                {
                    UserName = $"{Guid.NewGuid():N}@test.local",
                    Email = $"{Guid.NewGuid():N}@test.local",
                    FullName = "Test Person",
                    SecurityStamp = Guid.NewGuid().ToString()
                };

                setup.Users.Add(user);
                await setup.SaveChangesAsync();
                id = user.Id;

                await new UserSetupService(setup, setupUser).EnsureSetUpAsync(id, reporting);
            }

            var current = new CurrentUser(null);
            current.ActAs(id);

            var db = database.NewContext(current);
            var preferences = new UserPreferences(db, current);
            var currency = new CurrencyService(db);
            var balances = new BalanceService(db);
            var receipts = new ReceiptStorage(Path.Combine(Path.GetTempPath(), "myfinances-test-receipts"));
            var counterparties = new CounterpartyService(db, preferences);
            var household = new HouseholdService(db, preferences, current);
            var ledger = new LedgerService(db, currency, preferences, receipts, current, counterparties, household);
            var budgets = new BudgetService(db, currency, preferences);
            var arrangements = new ArrangementService(db, currency, preferences);
            var goals = new GoalService(db, ledger);
            var plans = new PlanService(db, currency, preferences, counterparties, arrangements);
            var debts = new DebtService(db, ledger, counterparties);
            var analytics = new Analytics(db, preferences);
            var savings = new SavingsService(db, plans, goals, balances, currency);
            var drawdowns = new DrawdownService(db, plans, goals, currency);
            var habits = new HabitService(db, analytics, preferences);
            var reviews = new ReviewService(db, plans, analytics, arrangements, savings, currency, preferences);
            var start = new StartService(db, balances, goals, debts, preferences);

            return new Person
            {
                Id = id,
                User = current,
                Db = db,
                Preferences = preferences,
                Currency = currency,
                Balances = balances,
                Ledger = ledger,
                Budgets = budgets,
                Goals = goals,
                Debts = debts,
                Counterparties = counterparties,
                Household = household,
                Bills = new BillService(db, ledger, goals),
                NetWorth = new NetWorthService(db, balances, currency, preferences),
                Analytics = analytics,
                Plans = plans,
                Arrangements = arrangements,
                Savings = savings,
                Drawdowns = drawdowns,
                Start = start,
                People = new PeopleService(db, debts, counterparties, preferences),
                Projects = new ProjectService(db, currency),
                Habits = habits,
                Reviews = reviews,
                Watch = new WatchService(db, plans, drawdowns, habits, debts, balances, currency, analytics, reviews, preferences),
                Tips = new TipService(db, savings, preferences),
                Recurring = new RecurringService(db, ledger, counterparties),
                Imports = new Services.Importing.ImportService(db, ledger, counterparties, start),
                Rules = new MatchRuleService(db, counterparties),
                History = new HistoryService(db, ledger)
            };
        }

        public async Task<int> AccountAsync(string name, Currency currency, decimal opening = 0, string opened = "2026-01-01")
        {
            var account = new Account
            {
                Name = name,
                Type = AccountType.Bank,
                Currency = currency,
                OpeningBalance = opening,
                OpeningDate = DateOnly.Parse(opened)
            };

            Db.Accounts.Add(account);
            await Db.SaveChangesAsync();

            return account.Id;
        }

        public async Task<int> CategoryAsync(string name) =>
            (await Db.Categories.FirstAsync(c => c.Name == name)).Id;

        public async Task RateAsync(Currency from, Currency to, decimal rate, string from_date)
        {
            Db.ExchangeRates.Add(new ExchangeRate
            {
                FromCurrency = from,
                ToCurrency = to,
                Rate = rate,
                EffectiveDate = DateOnly.Parse(from_date)
            });

            await Db.SaveChangesAsync();
        }

        public async Task<Transaction> RecordAsync(TransactionType type, decimal amount, int account, string date,
            string? category = null, int? to = null, decimal? received = null)
        {
            var result = await Ledger.CreateAsync(new TransactionInput
            {
                Type = type,
                Amount = amount,
                AccountId = account,
                Date = DateOnly.Parse(date),
                Description = $"{type} {amount}",
                CategoryId = category == null ? null : await CategoryAsync(category),
                ToAccountId = to,
                ToAmount = received
            });

            Assert.True(result.Succeeded, result.Error);

            return result.Transaction!;
        }

        public async Task<decimal> BalanceAsync(int account) =>
            (await Balances.BalanceAsync(account))!.Value;

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
