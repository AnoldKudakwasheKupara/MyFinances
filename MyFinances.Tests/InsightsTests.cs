using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.Tests
{
    /// <summary>
    /// The insights: group share drift, the biggest changes and month-of-year
    /// patterns, each reconciling with the ledger as the reports add it up.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class InsightsTests(TestDatabase database)
    {
        private static DateOnly Today => UserPreferences.Today;

        /// <summary>The first day of the whole calendar month <paramref name="back"/> months before this one.</summary>
        private static DateOnly MonthsAgo(int back) => Periods.MonthStart(Today).AddMonths(-back);

        private static async Task<int> CategoryAsync(Person p, string name, CategoryGroup group)
        {
            var category = new Category { Name = name, Kind = CategoryKind.Expense, Group = group, Icon = "tag" };
            p.Db.Categories.Add(category);
            await p.Db.SaveChangesAsync();
            return category.Id;
        }

        private static async Task SpendAsync(Person p, int account, int category, decimal amount, DateOnly date)
        {
            var result = await p.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense, Amount = amount, AccountId = account, Date = date,
                Description = "Spent", CategoryId = category
            });

            Assert.True(result.Succeeded, result.Error);
        }

        private static InsightsService Insights(Person p) => new(p.Db, p.Analytics, p.Plans, p.Preferences);

        [Fact]
        public async Task A_group_that_grew_is_said_in_words_and_the_shares_add_up_to_the_ledger()
        {
            await using var p = await Person.SignUpAsync(database);
            var bank = await p.AccountAsync("Bank", Currency.USD, 100000, MonthsAgo(10).ToString("yyyy-MM-dd"));
            var rent = await CategoryAsync(p, "Rent-needs", CategoryGroup.Needs);
            var fun = await CategoryAsync(p, "Fun-wants", CategoryGroup.Wants);

            // Eight whole months: wants a fifth of spending at first, a third at the end.
            for (var back = 8; back >= 1; back--)
            {
                var month = MonthsAgo(back);
                var wants = back >= 6 ? 100m : back <= 3 ? 200m : 150m;
                var needs = back >= 6 ? 400m : back <= 3 ? 400m : 450m;

                await SpendAsync(p, bank, rent, needs, month.AddDays(2));
                await SpendAsync(p, bank, fun, wants, month.AddDays(9));
            }

            // The running month is left out.
            await SpendAsync(p, bank, fun, 999, Today);

            var insights = await Insights(p).BuildAsync(Today);

            Assert.Equal("Calendar months", insights.Basis);
            Assert.Equal(8, insights.Periods.Count);
            Assert.Equal(MonthsAgo(8), insights.Periods[0].Start);
            Assert.Equal(MonthsAgo(1).AddMonths(1).AddDays(-1), insights.Periods[^1].End);

            var wantsRow = insights.Groups.Single(g => g.Group == CategoryGroup.Wants);
            Assert.Equal(20m, wantsRow.Shares[0]);
            Assert.Equal(33.3m, wantsRow.Shares[^1]);
            Assert.Equal("Wants grew from a fifth to a third of spending over the last 8 months.", Assert.Single(insights.Drift, d => d.StartsWith("Wants")));
            Assert.Contains("Needs fell from four fifths to two thirds of spending over the last 8 months.", insights.Drift);

            // Every period's shares come to 100%, and its amounts to the ledger's spending.
            for (var i = 0; i < insights.Periods.Count; i++)
            {
                var period = insights.Periods[i];
                var flows = await p.Analytics.FlowsAsync(new DateRange(period.Start, period.End));

                Assert.Equal(flows.Expenses, period.Spent);
                Assert.Equal(flows.Expenses, insights.Groups.Sum(g => g.Amounts[i]));
                Assert.InRange(insights.Groups.Sum(g => g.Shares[i]), 99.8m, 100.2m);
            }

            // Over the whole span the groups match the spending-by-group figures.
            var all = await p.Analytics.FlowsAsync(new DateRange(insights.Periods[0].Start, insights.Periods[^1].End));
            foreach (var g in Analytics.ByGroup(all))
                Assert.Equal(g.Amount, insights.Groups.Single(r => r.Name == g.Name).Amounts.Sum());

            // The last month against the one before.
            Assert.NotNull(insights.ChangesBetween);
            Assert.Empty(insights.Changes);
        }

        [Fact]
        public async Task The_biggest_changes_since_the_period_before_are_named_with_their_amounts()
        {
            await using var p = await Person.SignUpAsync(database);
            var bank = await p.AccountAsync("Bank", Currency.USD, 100000, MonthsAgo(4).ToString("yyyy-MM-dd"));
            var food = await CategoryAsync(p, "Food-x", CategoryGroup.Needs);
            var fuel = await CategoryAsync(p, "Fuel-x", CategoryGroup.Needs);
            var gym = await CategoryAsync(p, "Gym-x", CategoryGroup.Wants);

            await SpendAsync(p, bank, food, 300, MonthsAgo(2).AddDays(3));
            await SpendAsync(p, bank, gym, 40, MonthsAgo(2).AddDays(3));
            await SpendAsync(p, bank, food, 420, MonthsAgo(1).AddDays(3));
            await SpendAsync(p, bank, fuel, 50, MonthsAgo(1).AddDays(3));

            var insights = await Insights(p).BuildAsync(Today);

            Assert.Equal(3, insights.Changes.Count);
            Assert.Equal("Food-x rose by $120.00, from $300.00 to $420.00.", insights.Changes[0].Text);
            Assert.Equal("Fuel-x: $50.00, with none the month before.", insights.Changes[1].Text);
            Assert.Equal("Gym-x: none, against $40.00 the month before.", insights.Changes[2].Text);
            Assert.Equal(insights.Periods[^1].Spent - insights.Periods[^2].Spent, insights.Changes.Sum(c => c.Change));

            // Too few months for drift, and no year yet for patterns.
            Assert.Empty(insights.Drift);
            Assert.Empty(insights.Patterns);
            Assert.Contains("once there is a year of entries", insights.PatternsNote);
        }

        [Fact]
        public async Task A_cost_that_comes_in_the_same_month_each_year_is_found_once_there_is_a_year()
        {
            await using var p = await Person.SignUpAsync(database);
            var bank = await p.AccountAsync("Bank", Currency.USD, 100000, MonthsAgo(15).ToString("yyyy-MM-dd"));
            var rent = await CategoryAsync(p, "Rent-y", CategoryGroup.Needs);
            var fees = await CategoryAsync(p, "School fees-y", CategoryGroup.Household);

            for (var back = 14; back >= 1; back--)
                await SpendAsync(p, bank, rent, 300, MonthsAgo(back).AddDays(1));

            var feesMonth = MonthsAgo(10);
            await SpendAsync(p, bank, fees, 600, feesMonth.AddDays(5));
            await SpendAsync(p, bank, fees, 10, MonthsAgo(4).AddDays(5));

            var insights = await Insights(p).BuildAsync(Today);

            var pattern = Assert.Single(insights.Patterns);
            Assert.Equal("School fees-y", pattern.Name);
            Assert.Equal(feesMonth.Month, pattern.Month);
            Assert.Equal(600m, pattern.InMonth);
                        Assert.Contains($"in {Contracts.Insights.MonthName(feesMonth.Month)}", pattern.Text);
            Assert.Contains("An estimate", pattern.Text);
            Assert.Contains("Estimates from 14 whole months", insights.PatternsNote);

            // The usual month is the fees' other months, from the ledger.
            var flows = await p.Analytics.FlowsAsync(new DateRange(MonthsAgo(14), MonthsAgo(1).AddMonths(1).AddDays(-1)));
            var feesTotal = flows.Of(TransactionType.Expense).Where(f => f.CategoryId == fees).Sum(f => f.Amount);
            var occurrences = Enumerable.Range(1, 14).Count(b => MonthsAgo(b).Month == feesMonth.Month);
            Assert.Equal(1, occurrences);
            Assert.Equal(Money.Round((feesTotal - 600m) / 13), pattern.Usual);

            // Rent is the same every month: no pattern.
            Assert.DoesNotContain(insights.Patterns, x => x.Name == "Rent-y");
        }

        [Fact]
        public async Task Words_for_a_share_are_plain_fractions_when_close()
        {
            Assert.Equal("a fifth", Contracts.Insights.ShareWords(20));
            Assert.Equal("a third", Contracts.Insights.ShareWords(33.3m));
            Assert.Equal("about a quarter", Contracts.Insights.ShareWords(27.5m));
            Assert.Equal("half", Contracts.Insights.ShareWords(50.9m));
            Assert.Equal("45%", Contracts.Insights.ShareWords(45));
            await Task.CompletedTask;
        }

        [Fact]
        public async Task Insights_never_include_another_persons_spending()
        {
            await using var alice = await Person.SignUpAsync(database);
            await using var bob = await Person.SignUpAsync(database);
            var bank = await alice.AccountAsync("Bank", Currency.USD, 10000, MonthsAgo(3).ToString("yyyy-MM-dd"));
            var food = await CategoryAsync(alice, "Alice-food", CategoryGroup.Needs);

            await SpendAsync(alice, bank, food, 100, MonthsAgo(2).AddDays(1));
            await SpendAsync(alice, bank, food, 200, MonthsAgo(1).AddDays(1));

            Assert.Equal(2, (await Insights(alice).BuildAsync(Today)).Periods.Count);

            var theirs = await Insights(bob).BuildAsync(Today);
            Assert.Empty(theirs.Periods);
            Assert.Empty(theirs.Groups);
            Assert.Empty(theirs.Changes);
            Assert.Empty(theirs.Patterns);
        }
    }
}
