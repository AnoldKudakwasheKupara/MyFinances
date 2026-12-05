using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// Projects and investments (Phase 6): budget, spent and left, items
    /// needed against bought, a business project's result without the
    /// owner's draw, the tag on transfers, a project's spending rolling
    /// into its asset's cost, gain or loss with and without a cost, and
    /// net worth at each month end.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ProjectsTests(TestDatabase database)
    {
        private static DateOnly Today => UserPreferences.Today;

        private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd");

        [Fact]
        public async Task A_project_shows_budget_spent_and_left_and_items_needed_against_bought()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var project = await ProjectAsync(me, new ProjectRequest { Name = "Cottage", Budget = 1000, Currency = Currency.USD });

            await TaggedAsync(me, TransactionType.Expense, 300, bank, "Shopping", project);
            await TaggedAsync(me, TransactionType.Expense, 200, bank, "Other Expenses", project);
            await me.RecordAsync(TransactionType.Expense, 50, bank, Day(Today), "Shopping");

            await ItemAsync(me, project, new ProjectItemRequest { Description = "Cement", Quantity = 10, QuantityOnHand = 4, PlannedAmount = 100 });
            await ItemAsync(me, project, new ProjectItemRequest { Description = "Bricks", Quantity = 500, QuantityOnHand = 500, PlannedAmount = 250 });
            await ItemAsync(me, project, new ProjectItemRequest { Description = "Paint", Quantity = 4, QuantityOnHand = 0, PlannedAmount = 80, Done = true });

            var detail = (await me.Projects.DetailAsync(project))!;
            var p = detail.Project;

            Assert.Equal(500m, p.Spent);
            Assert.Equal(500m, p.Left);
            Assert.Equal(50m, p.Percent);
            Assert.Equal(2, p.EntryCount);
            Assert.Null(p.SalesIn);
            Assert.Null(p.Result);

            // Cement: 6 of 10 still needed, so 60 of its planned 100; the others are done.
            Assert.Equal(3, p.ItemCount);
            Assert.Equal(2, p.ItemsDone);
            Assert.Equal(60m, p.StillToBuy);
            var cement = detail.Items.Single(i => i.Description == "Cement");
            Assert.False(cement.IsDone);
            Assert.Equal(6m, cement.StillNeeded);
            Assert.Equal(60m, cement.StillToBuy);
            Assert.True(detail.Items.Single(i => i.Description == "Paint").IsDone);

            Assert.Equal(["Shopping", "Other Expenses"], detail.SpendingByCategory.Select(c => c.Name));
            Assert.Equal(500m, detail.SpendingByCategory.Sum(c => c.Amount));
            Assert.Equal(2, detail.Entries.Count);
            Assert.All(detail.Entries, e => Assert.Equal("Cottage", e.ProjectName));

            // Past the budget, left goes below zero.
            await TaggedAsync(me, TransactionType.Expense, 600, bank, "Shopping", project);
            p = (await me.Projects.GetAsync(project))!;
            Assert.Equal(1100m, p.Spent);
            Assert.Equal(-100m, p.Left);

            // Bought the rest of the cement.
            var item = await me.Db.ProjectItems.SingleAsync(i => i.Description == "Cement");
            Assert.True((await me.Projects.SaveItemAsync(project, item.Id, new ProjectItemRequest { Description = "Cement", Quantity = 10, QuantityOnHand = 10, PlannedAmount = 100 })).Result.Succeeded);
            Assert.Equal(0m, (await me.Projects.GetAsync(project))!.StillToBuy);

            // Refusals.
            Assert.False((await me.Projects.SaveItemAsync(project, null, new ProjectItemRequest { Description = "Sand", Quantity = 0 })).Result.Succeeded);
            Assert.False((await me.Projects.SaveAsync(null, new ProjectRequest { Name = "cottage" })).Result.Succeeded);
            Assert.False((await me.Projects.SaveAsync(null, new ProjectRequest { Name = "Fence", Budget = -1 })).Result.Succeeded);
        }

        [Fact]
        public async Task A_business_project_shows_sales_costs_and_the_result_and_the_owners_draw_is_not_counted()
        {
            await using var me = await Person.SignUpAsync(database);
            var shop = await me.AccountAsync("Shop till", Currency.USD, 0);
            var mine = await me.AccountAsync("My bank", Currency.USD, 0);
            var project = await ProjectAsync(me, new ProjectRequest { Name = "Tuck shop", Kind = ProjectKind.Business, Currency = Currency.USD });

            await TaggedAsync(me, TransactionType.Income, 800, shop, "Business Income", project);
            await TaggedAsync(me, TransactionType.Expense, 300, shop, "Shopping", project);

            // The owner's draw is a transfer: the tag is never kept on one.
            var draw = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Transfer, Amount = 200, AccountId = shop, ToAccountId = mine, Date = Today, Description = "Paid myself", ProjectId = project
            });
            Assert.True(draw.Succeeded, draw.Error);
            Assert.Null(draw.Transaction!.ProjectId);

            var p = (await me.Projects.GetAsync(project))!;
            Assert.Equal(800m, p.SalesIn);
            Assert.Equal(300m, p.Spent);
            Assert.Equal(500m, p.Result);
            Assert.Equal(2, p.EntryCount);

            var detail = (await me.Projects.DetailAsync(project))!;
            Assert.Equal(800m, Assert.Single(detail.SalesByCategory).Amount);

            // A business with sales cannot quietly become personal.
            Assert.False((await me.Projects.SaveAsync(project, new ProjectRequest { Name = "Tuck shop", Kind = ProjectKind.Personal })).Result.Succeeded);

            // A personal project takes spending only.
            var personal = await ProjectAsync(me, new ProjectRequest { Name = "Holiday", Currency = Currency.USD });
            var refused = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Income, Amount = 10, AccountId = shop, Date = Today, Description = "Refund",
                CategoryId = await me.CategoryAsync("Other Income"), ProjectId = personal
            });
            Assert.False(refused.Succeeded);
            Assert.Contains("personal project", refused.Error);
        }

        [Fact]
        public async Task The_project_tag_is_kept_by_an_older_app_taken_off_with_0_and_cleared_when_an_entry_becomes_a_transfer()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000);
            var cash = await me.AccountAsync("Cash", Currency.USD, 0);
            var project = await ProjectAsync(me, new ProjectRequest { Name = "Wedding", Currency = Currency.USD });
            var entry = await TaggedAsync(me, TransactionType.Expense, 100, bank, "Shopping", project);

            TransactionInput Edit(TransactionType type, int? projectId) => new()
            {
                Type = type, Amount = 100, AccountId = bank, Date = Today, Description = "Flowers",
                CategoryId = type == TransactionType.Transfer ? null : me.Db.Categories.First(c => c.Name == "Shopping").Id,
                ToAccountId = type == TransactionType.Transfer ? cash : null,
                ProjectId = projectId
            };

            // No project named (an older app): it keeps its project.
            Assert.True((await me.Ledger.UpdateAsync(entry, Edit(TransactionType.Expense, null))).Succeeded);
            Assert.Equal(project, (await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == entry)).ProjectId);

            // 0 takes it off.
            Assert.True((await me.Ledger.UpdateAsync(entry, Edit(TransactionType.Expense, 0))).Succeeded);
            Assert.Null((await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == entry)).ProjectId);

            // Back on, then made a transfer: the tag goes.
            Assert.True((await me.Ledger.UpdateAsync(entry, Edit(TransactionType.Expense, project))).Succeeded);
            Assert.True((await me.Ledger.UpdateAsync(entry, Edit(TransactionType.Transfer, project))).Succeeded);
            Assert.Null((await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == entry)).ProjectId);
            Assert.Equal(0m, (await me.Projects.GetAsync(project))!.Spent);

            // An unknown id with a known name (the phone's offline copy) finds it by name; an unknown name leaves it off.
            var byName = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense, Amount = 5, AccountId = bank, Date = Today, Description = "Cake",
                CategoryId = await me.CategoryAsync("Shopping"), ProjectId = 999_999, Project = "wedding"
            });
            Assert.Equal(project, byName.Transaction!.ProjectId);

            var noName = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense, Amount = 5, AccountId = bank, Date = Today, Description = "Card",
                CategoryId = await me.CategoryAsync("Shopping"), ProjectId = 999_999, Project = "Gone"
            });
            Assert.True(noName.Succeeded);
            Assert.Null(noName.Transaction!.ProjectId);

            var unknown = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense, Amount = 5, AccountId = bank, Date = Today, Description = "Card",
                CategoryId = await me.CategoryAsync("Shopping"), ProjectId = 999_999
            });
            Assert.False(unknown.Succeeded);

            // Deleting the project keeps its entries and their money.
            Assert.True((await me.Projects.DeleteAsync(project)).Succeeded);
            var kept = await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == byName.Transaction.Id);
            Assert.Null(kept.ProjectId);
            Assert.Equal(1000m - 100 - 5 - 5, await me.BalanceAsync(bank));
        }

        [Fact]
        public async Task A_projects_spending_rolls_into_its_holdings_cost()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 10_000);
            var rand = await me.AccountAsync("Rand", Currency.ZAR, 10_000);
            await me.RateAsync(Currency.ZAR, Currency.USD, 0.05m, "2026-01-01");

            var house = new Holding
            {
                Kind = HoldingKind.Asset, Name = "Cottage", Category = HoldingCategory.Property, Currency = Currency.USD,
                AcquiredOn = Today.AddMonths(-3), AmountPutIn = 2000,
                Valuations = { new HoldingValuation { Date = Today, Value = 5000 } }
            };
            me.Db.Holdings.Add(house);
            await me.Db.SaveChangesAsync();

            var project = await ProjectAsync(me, new ProjectRequest { Name = "Building the cottage", Budget = 4000, Currency = Currency.USD, HoldingId = house.Id });

            await TaggedAsync(me, TransactionType.Expense, 700, bank, "Shopping", project);
            await TaggedAsync(me, TransactionType.Expense, 300, bank, "Other Expenses", project);
            await TaggedAsync(me, TransactionType.Expense, 1000, rand, "Shopping", project);   // 50 USD

            var costs = await me.Projects.CostsAsync();
            var cost = costs[house.Id];
            Assert.Equal(2000m, cost.AmountPutIn);
            Assert.Equal(1050m, cost.FromProjects);
            Assert.Equal(3050m, cost.Total);
            Assert.Equal(0, cost.Unconverted);
            Assert.Equal(1050m, (await me.Projects.GetAsync(project))!.Spent);

            var gain = ProjectService.Gain(house, cost, 5000)!;
            Assert.Equal(3050m, gain.Cost);
            Assert.Equal(1950m, gain.Gain);
            Assert.Equal(63.9m, gain.GainPercent);

            // A liability cannot be built by a project.
            var loan = new Holding { Kind = HoldingKind.Liability, Name = "Store card", Category = HoldingCategory.Loan, Currency = Currency.USD };
            me.Db.Holdings.Add(loan);
            await me.Db.SaveChangesAsync();
            Assert.False((await me.Projects.SaveAsync(null, new ProjectRequest { Name = "Bad", HoldingId = loan.Id })).Result.Succeeded);

            // On a day before the spending, the cost is what was put in.
            Assert.Equal(2000m, (await me.Projects.CostsAsync(Today.AddDays(-40)))[house.Id].Total);
        }

        [Fact]
        public async Task Gain_or_loss_shows_only_when_there_is_a_cost()
        {
            await using var me = await Person.SignUpAsync(database);

            var none = new Holding { Id = 1, Kind = HoldingKind.Asset, Name = "Car", Currency = Currency.USD };
            var noCost = ProjectService.Gain(none, new HoldingCost(1, null, 0, 0), 900)!;
            Assert.Null(noCost.Cost);
            Assert.Null(noCost.Gain);
            Assert.Null(noCost.GainPercent);
            Assert.Equal(900m, noCost.Value);

            var shares = new Holding { Id = 2, Kind = HoldingKind.Asset, Name = "Shares", Currency = Currency.USD, AmountPutIn = 400 };
            var withCost = ProjectService.Gain(shares, null, 300)!;
            Assert.Equal(400m, withCost.Cost);
            Assert.Equal(-100m, withCost.Gain);
            Assert.Equal(-25m, withCost.GainPercent);

            var liability = new Holding { Id = 3, Kind = HoldingKind.Liability, Name = "Tax", Currency = Currency.USD };
            Assert.Null(ProjectService.Gain(liability, null, 100));

            // The same through the database: no cost recorded, nothing to show.
            me.Db.Holdings.Add(new Holding { Kind = HoldingKind.Asset, Name = "Laptop", Currency = Currency.USD, Valuations = { new HoldingValuation { Date = Today, Value = 500 } } });
            await me.Db.SaveChangesAsync();
            var laptop = await me.Db.Holdings.SingleAsync(h => h.Name == "Laptop");
            Assert.False((await me.Projects.CostsAsync())[laptop.Id].Known);
        }

        [Fact]
        public async Task Net_worth_by_month_is_taken_at_each_month_end_with_missing_rates_listed()
        {
            await using var me = await Person.SignUpAsync(database);
            var start = Periods.MonthStart(Today).AddMonths(-2);
            var bank = await me.AccountAsync("Bank", Currency.USD, 100, Day(start.AddMonths(-1)));

            await me.RecordAsync(TransactionType.Income, 50, bank, Day(start.AddDays(14)), "Salary");

            me.Db.Holdings.Add(new Holding
            {
                Kind = HoldingKind.Asset, Name = "Plot", Currency = Currency.USD,
                Valuations = { new HoldingValuation { Date = start.AddMonths(1).AddDays(9), Value = 1000 } }
            });
            me.Db.Holdings.Add(new Holding
            {
                Kind = HoldingKind.Asset, Name = "Euro savings", Currency = Currency.EUR,
                Valuations = { new HoldingValuation { Date = start.AddMonths(2), Value = 300 } }
            });
            await me.Db.SaveChangesAsync();

            var months = await me.NetWorth.MonthEndsAsync(3);

            Assert.Equal([start, start.AddMonths(1), start.AddMonths(2)], months.Select(m => m.Month));
            Assert.Equal([start.AddMonths(1).AddDays(-1), start.AddMonths(2).AddDays(-1), Today], months.Select(m => m.Statement.AsOf));
            Assert.Equal([150m, 1150m, 1150m], months.Select(m => m.Statement.NetWorth));

            // The euro holding has no rate: listed in the running month, never counted at one to one.
            Assert.Empty(months[1].Statement.Unconverted);
            Assert.Equal("Euro savings", Assert.Single(months[2].Statement.Unconverted).Name);

            var trend = await me.NetWorth.TrendAsync(3);
            Assert.Equal([true, true, false], trend.Select(t => t.Complete));
        }

        // ---------- Helpers ----------

        private static async Task<int> ProjectAsync(Person me, ProjectRequest request)
        {
            var (result, id) = await me.Projects.SaveAsync(null, request);
            Assert.True(result.Succeeded, result.Message);
            return id!.Value;
        }

        private static async Task ItemAsync(Person me, int project, ProjectItemRequest request) =>
            Assert.True((await me.Projects.SaveItemAsync(project, null, request)).Result.Succeeded);

        private static async Task<int> TaggedAsync(Person me, TransactionType type, decimal amount, int account, string category, int project)
        {
            var result = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = type, Amount = amount, AccountId = account, Date = Today, Description = $"{category} {amount}",
                CategoryId = await me.CategoryAsync(category), ProjectId = project
            });

            Assert.True(result.Succeeded, result.Error);
            Assert.Equal(project, result.Transaction!.ProjectId);
            return result.Transaction.Id;
        }
    }
}
