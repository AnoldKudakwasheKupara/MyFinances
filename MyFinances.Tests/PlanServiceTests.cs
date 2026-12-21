using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Migrations;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    /// <summary>
    /// The monthly plan against a real ledger: the month view adds up to
    /// the ledger to the cent, versions never change past cycles, rollover
    /// follows the cycles, budgets become a first plan, and other
    /// currencies convert at each entry's own date.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class PlanServiceTests(TestDatabase database)
    {
        [Fact]
        public async Task The_month_view_matches_the_ledger_to_the_cent_across_a_month_end()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var today = new DateOnly(2026, 3, 20);

            var food = await me.CategoryAsync("Food and Groceries");
            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 25,
                Incomes = [new PlanIncomeRequest { Key = "job", Source = "My employer", ExpectedAmount = 1500, Currency = Currency.USD }],
                Lines =
                [
                    new PlanLineRequest { CategoryId = food, Value = 120 },
                    new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400 },
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Church and Donations"), Mode = PlanLineMode.PercentOfIncome, Value = 10, SourceKey = "job" }
                ]
            }, today);
            Assert.True(saved.Result.Succeeded, saved.Result.Message);

            // The cycle runs 25 Feb to 24 Mar: the 24th of February and the 25th of March are outside it.
            await me.RecordAsync(TransactionType.Expense, 11.11m, bank, "2026-02-24", "Food and Groceries");
            await me.RecordAsync(TransactionType.Expense, 33.33m, bank, "2026-02-25", "Food and Groceries");
            await me.RecordAsync(TransactionType.Expense, 47.07m, bank, "2026-03-03", "Transport and Fuel");
            await me.RecordAsync(TransactionType.Expense, 150.01m, bank, "2026-03-04", "Church and Donations");
            await me.RecordAsync(TransactionType.Expense, 19.99m, bank, "2026-03-10", "Shopping");
            await me.RecordAsync(TransactionType.Expense, 0.01m, bank, "2026-03-24", "Rent and Accommodation");
            await me.RecordAsync(TransactionType.Expense, 99m, bank, "2026-03-25", "Food and Groceries");
            await me.RecordAsync(TransactionType.Transfer, 20m, bank, "2026-03-05", to: await me.AccountAsync("Cash", Currency.USD), received: 20);

            var pay = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Income, Amount = 1499.99m, AccountId = bank, Date = new DateOnly(2026, 2, 28),
                Description = "Pay", CategoryId = await me.CategoryAsync("Salary"), Counterparty = "my employer"
            });
            Assert.True(pay.Succeeded, pay.Error);
            await me.RecordAsync(TransactionType.Income, 12.34m, bank, "2026-03-15", "Other Income");

            var month = await me.Plans.MonthAsync(new DateOnly(2026, 3, 1), today);

            Assert.Equal(new DateOnly(2026, 2, 25), month.CycleStart);
            Assert.Equal(new DateOnly(2026, 3, 24), month.CycleEnd);

            var ledgerSpent = await me.Db.Transactions.Where(t => t.Type == TransactionType.Expense && t.Date >= month.CycleStart && t.Date <= month.CycleEnd).SumAsync(t => t.Amount);
            var ledgerIn = await me.Db.Transactions.Where(t => t.Type == TransactionType.Income && t.Date >= month.CycleStart && t.Date <= month.CycleEnd).SumAsync(t => t.Amount);

            Assert.Equal(250.41m, ledgerSpent);
            Assert.Equal(ledgerSpent, month.Spent);
            Assert.Equal(ledgerSpent, month.Lines.Sum(l => l.Spent) + (month.NotInPlan?.Spent ?? 0));
            Assert.Equal(ledgerIn, month.Income.Received);
            Assert.Equal(ledgerIn - ledgerSpent, month.Saving.SoFar);

            Assert.Equal(33.33m, month.Lines[0].Spent);           // groceries
            Assert.Equal(47.08m, month.Lines[1].Spent);           // the rest of Needs: fuel and rent
            Assert.Equal(150.01m, month.Lines[2].Spent);          // giving, 10% of 1,500
            Assert.Equal(150m, month.Lines[2].Planned);
            Assert.Equal(19.99m, month.NotInPlan!.Spent);         // shopping is a want, on no line

            // Pay came from the employer, named a little differently; the rest has no source.
            Assert.Equal(1499.99m, month.Income.Sources.Single().Received);
            Assert.Equal(0.01m, month.Income.StillExpected);
            Assert.Equal(12.34m, month.Income.NoSource);
            Assert.Equal(1500m - 670m, month.Saving.Planned);
        }

        [Fact]
        public async Task A_plan_can_start_on_a_chosen_date_but_not_before_this_cycle()
        {
            await using var me = await Person.SignUpAsync(database);
            var food = await me.CategoryAsync("Food and Groceries");
            var march = new DateOnly(2026, 3, 10);

            Assert.True((await me.Plans.SaveAsync(Simple(food, 200), march)).Result.Succeeded);

            // Chosen inside this cycle: the new version starts that day, the old one stops the day before.
            var chosen = Simple(food, 260);
            chosen.From = PlanStart.OnDate;
            chosen.StartDate = new DateOnly(2026, 3, 5);
            var saved = await me.Plans.SaveAsync(chosen, march);
            Assert.True(saved.Result.Succeeded, saved.Result.Message);

            Assert.Equal(200m, (await me.Plans.MonthAsync(new DateOnly(2026, 3, 4), march)).Lines.Single().Planned);
            Assert.Equal(260m, (await me.Plans.MonthAsync(new DateOnly(2026, 3, 6), march)).Lines.Single().Planned);

            // Before this cycle began, and no date at all, are refused.
            chosen.StartDate = new DateOnly(2026, 2, 20);
            Assert.False((await me.Plans.SaveAsync(chosen, march)).Result.Succeeded);
            chosen.StartDate = null;
            Assert.False((await me.Plans.SaveAsync(chosen, march)).Result.Succeeded);
        }

        [Fact]
        public async Task A_cycle_can_start_and_end_on_chosen_days_and_the_pay_day_takes_over_after()
        {
            await using var me = await Person.SignUpAsync(database);
            var food = await me.CategoryAsync("Food and Groceries");
            var today = new DateOnly(2026, 12, 21);

            // Paid on 17 December instead of the 25th; the next pay day is 25 January.
            var request = Simple(food, 200);
            request.PayDay = 25;
            request.From = PlanStart.OnDate;
            request.StartDate = new DateOnly(2026, 12, 17);
            request.FirstCycleEnd = new DateOnly(2027, 1, 24);
            var saved = await me.Plans.SaveAsync(request, today);
            Assert.True(saved.Result.Succeeded, saved.Result.Message);

            var now = await me.Plans.OverviewAsync(today);
            Assert.Equal(new DateOnly(2026, 12, 17), now.CycleStart);
            Assert.Equal(new DateOnly(2027, 1, 24), now.CycleEnd);
            Assert.Equal(new DateOnly(2027, 1, 25), now.NextCycleStart);

            // After it, cycles follow the pay day again.
            var later = await me.Plans.OverviewAsync(new DateOnly(2027, 1, 30));
            Assert.Equal(new DateOnly(2027, 1, 25), later.CycleStart);
            Assert.Equal(new DateOnly(2027, 2, 24), later.CycleEnd);

            // An end before the start, or months away, is refused.
            request.FirstCycleEnd = new DateOnly(2026, 12, 10);
            Assert.False((await me.Plans.SaveAsync(request, today)).Result.Succeeded);
            request.FirstCycleEnd = new DateOnly(2027, 6, 1);
            Assert.False((await me.Plans.SaveAsync(request, today)).Result.Succeeded);
        }

        [Fact]
        public async Task A_line_with_only_a_name_counts_entries_that_say_its_name_and_a_move_into_savings()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            // Not typed as a savings account: its name says what it is.
            var pot = await me.AccountAsync("Savings Account", Currency.USD, 0, "2026-01-01");
            var today = new DateOnly(2026, 3, 10);

            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                Name = "Test plan",
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 3000, Currency = Currency.USD }],
                Lines =
                [
                    new PlanLineRequest { Name = "Home Groceries", Value = 200 },
                    new PlanLineRequest { Name = "Parents Groceries", Value = 100 },
                    new PlanLineRequest { Name = "Rent", Value = 340 },
                    new PlanLineRequest { Name = "Savings", Value = 1000 }
                ]
            }, today);
            Assert.True(saved.Result.Succeeded, saved.Result.Message);

            async Task Spend(string description, decimal amount, string category)
            {
                var made = await me.Ledger.CreateAsync(new TransactionInput
                {
                    Type = TransactionType.Expense, Amount = amount, AccountId = bank, Date = new DateOnly(2026, 3, 5),
                    Description = description, CategoryId = await me.CategoryAsync(category)
                });
                Assert.True(made.Succeeded, made.Error);
            }

            // The two grocery lines share one category, told apart by what the entry says.
            await Spend("Home groceries", 150, "Food and Groceries");
            await Spend("Parents groceries", 60, "Food and Groceries");
            // A line named Rent also reads the category: "Rent and Accommodation".
            await Spend("Flat", 340, "Rent and Accommodation");
            await Spend("Cinema", 20, "Entertainment");
            await me.RecordAsync(TransactionType.Transfer, 1000, bank, "2026-03-06", to: pot, received: 1000);

            var month = await me.Plans.MonthAsync(today, today);
            decimal SpentOn(string name) => month.Lines.Single(l => l.Name == name).Spent;

            Assert.Equal(150m, SpentOn("Home Groceries"));
            Assert.Equal(60m, SpentOn("Parents Groceries"));
            Assert.Equal(340m, SpentOn("Rent"));
            Assert.Equal(1000m, SpentOn("Savings"));
            // Set aside in one go: not projected at a pace into "heading over".
            Assert.Equal(1000m, month.Lines.Single(l => l.Name == "Savings").Projected);
            Assert.Equal(20m, month.NotInPlan!.Spent);
        }

        [Fact]
        public async Task A_longer_cycle_moves_a_later_version_to_start_after_it_instead_of_being_cut_short()
        {
            await using var me = await Person.SignUpAsync(database);
            var food = await me.CategoryAsync("Food and Groceries");
            var today = new DateOnly(2026, 12, 21);

            var request = Simple(food, 200);
            request.PayDay = 25;
            request.From = PlanStart.OnDate;
            request.StartDate = new DateOnly(2026, 12, 17);
            Assert.True((await me.Plans.SaveAsync(request, today)).Result.Succeeded);

            // A version for the next cycle already exists, starting 25 December.
            var next = Simple(food, 260);
            next.PayDay = 25;
            next.From = PlanStart.NextCycle;
            var second = await me.Plans.SaveAsync(next, today);
            Assert.True(second.Result.Succeeded, second.Result.Message);
            Assert.Equal(new DateOnly(2026, 12, 24), (await me.Plans.OverviewAsync(today)).CycleEnd);

            // The cycle is set to run to 24 January: the later version starts the day after, keeping its plan.
            request.FirstCycleEnd = new DateOnly(2027, 1, 24);
            var longer = await me.Plans.SaveAsync(request, today);
            Assert.True(longer.Result.Succeeded, longer.Result.Message);

            Assert.Equal(new DateOnly(2027, 1, 24), (await me.Plans.OverviewAsync(today)).CycleEnd);
            // The editor starts from what is saved, so saving again does not clear the end.
            Assert.Equal(new DateOnly(2027, 1, 24), (await me.Plans.OverviewAsync(today)).Current!.FirstCycleEnd);
            Assert.Equal(new DateOnly(2027, 1, 25), (await me.Db.Plans.AsNoTracking().SingleAsync(p => p.Id == second.Id)).EffectiveFrom);
            Assert.Equal(260m, (await me.Plans.MonthAsync(new DateOnly(2027, 1, 30), today)).Lines.Single().Planned);
        }

        [Fact]
        public async Task Spending_no_line_takes_is_suggested_as_lines_and_adding_one_counts_it()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var food = await me.CategoryAsync("Food and Groceries");
            var today = new DateOnly(2026, 3, 10);

            Assert.True((await me.Plans.SaveAsync(Simple(food, 200), today)).Result.Succeeded);

            await me.RecordAsync(TransactionType.Expense, 23, bank, "2026-03-05", "Entertainment");
            await me.RecordAsync(TransactionType.Expense, 12, bank, "2026-03-06", "Entertainment");
            await me.RecordAsync(TransactionType.Expense, 90, bank, "2026-03-07", "Transport and Fuel");
            await me.RecordAsync(TransactionType.Expense, 40, bank, "2026-03-08", "Food and Groceries");

            var month = await me.Plans.MonthAsync(today, today);

            // Biggest first; the groceries are on a line already, so they are not suggested.
            Assert.Equal(["Transport and Fuel", "Entertainment"], month.LineSuggestions!.Select(s => s.Name));
            var fun = month.LineSuggestions!.Single(s => s.Name == "Entertainment");
            Assert.Equal(2, fun.Count);
            Assert.Equal(35m, fun.Spent);
            Assert.Equal(35m, fun.Suggested);

            var entertainment = await me.CategoryAsync("Entertainment");
            var added = await me.Plans.AddLinesAsync([(entertainment, fun.Suggested)], today);
            Assert.True(added.Succeeded, added.Message);

            var after = await me.Plans.MonthAsync(today, today);
            Assert.Equal(35m, after.Lines.Single(l => l.CategoryId == entertainment).Spent);
            Assert.DoesNotContain(after.LineSuggestions!, s => s.Name == "Entertainment");
            Assert.Equal(40m, after.Lines.Single(l => l.CategoryId == food).Spent);

            // Adding the same line again is refused, not doubled.
            Assert.False((await me.Plans.AddLinesAsync([(entertainment, 35)], today)).Succeeded);
        }

        [Fact]
        public async Task Changing_the_next_cycle_leaves_this_one_and_past_cycles_as_they_were()
        {
            await using var me = await Person.SignUpAsync(database);
            var food = await me.CategoryAsync("Food and Groceries");
            var march = new DateOnly(2026, 3, 10);

            var first = await me.Plans.SaveAsync(Simple(food, 200), march);
            Assert.True(first.Result.Succeeded, first.Result.Message);

            // From the next cycle: a new version from 1 April.
            var next = Simple(food, 260);
            next.From = PlanStart.NextCycle;
            var second = await me.Plans.SaveAsync(next, march);
            Assert.True(second.Result.Succeeded, second.Result.Message);
            Assert.NotEqual(first.Id, second.Id);

            Assert.Equal(200m, (await me.Plans.MonthAsync(march, march)).Lines.Single().Planned);
            Assert.Equal(260m, (await me.Plans.MonthAsync(new DateOnly(2026, 4, 2), march)).Lines.Single().Planned);

            // Saved again from the next cycle, the April version changes in place.
            next.Lines[0].Value = 275;
            var again = await me.Plans.SaveAsync(next, march);
            Assert.Equal(second.Id, again.Id);
            Assert.Equal(2, await me.Db.Plans.CountAsync());

            // In May, the March version has planned past cycles: it cannot change, but May can.
            var may = new DateOnly(2026, 5, 3);
            var refused = await me.Plans.UpdateAsync(first.Id!.Value, Simple(food, 1), may);
            Assert.False(refused.Result.Succeeded);
            Assert.False((await me.Plans.DeleteAsync(first.Id.Value, may)).Succeeded);

            var fromMay = await me.Plans.SaveAsync(Simple(food, 300), may);
            Assert.True(fromMay.Result.Succeeded, fromMay.Result.Message);

            Assert.Equal(200m, (await me.Plans.MonthAsync(march, may)).Lines.Single().Planned);
            Assert.Equal(275m, (await me.Plans.MonthAsync(new DateOnly(2026, 4, 30), may)).Lines.Single().Planned);
            Assert.Equal(300m, (await me.Plans.MonthAsync(may, may)).Lines.Single().Planned);

            var overview = await me.Plans.OverviewAsync(may);
            Assert.Equal(3, overview.Versions.Count);
            Assert.Equal(new DateOnly(2026, 4, 30), overview.Versions.Single(v => v.Id == second.Id).EffectiveTo);
            Assert.Equal(fromMay.Id, overview.Current!.Id);

            // A version that has not run a past cycle can go; the one before carries on.
            var june = Simple(food, 999);
            june.From = PlanStart.NextCycle;
            var juneVersion = await me.Plans.SaveAsync(june, may);
            Assert.True((await me.Plans.DeleteAsync(juneVersion.Id!.Value, may)).Succeeded);
            Assert.Equal(300m, (await me.Plans.MonthAsync(new DateOnly(2026, 6, 5), may)).Lines.Single().Planned);
        }

        [Fact]
        public async Task Unspent_money_on_a_rollover_line_carries_into_the_next_cycle()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000);
            var food = await me.CategoryAsync("Food and Groceries");
            var plan = Simple(food, 100);
            plan.Lines[0].Rollover = true;

            Assert.True((await me.Plans.SaveAsync(plan, new DateOnly(2026, 1, 5))).Result.Succeeded);

            await me.RecordAsync(TransactionType.Expense, 70, bank, "2026-01-10", "Food and Groceries");
            await me.RecordAsync(TransactionType.Expense, 100, bank, "2026-02-10", "Food and Groceries");

            var today = new DateOnly(2026, 3, 2);
            var feb = (await me.Plans.MonthAsync(new DateOnly(2026, 2, 1), today)).Lines.Single();
            var mar = (await me.Plans.MonthAsync(today, today)).Lines.Single();

            Assert.Equal(30m, feb.Carried);
            Assert.Equal(130m, feb.Amount);
            Assert.Equal(30m, mar.Carried);       // 130 − 100
            Assert.Equal(130m, mar.Amount);
        }

        [Fact]
        public async Task Budgets_become_a_first_plan_monthly_quarterly_and_yearly_and_stay_as_they_were()
        {
            await using var me = await Person.SignUpAsync(database);
            var start = new DateOnly(2026, 1, 1);

            await Budget(me, "Food and Groceries", 200, BudgetPeriod.Monthly, start);
            await Budget(me, "Transport and Fuel", 300, BudgetPeriod.Quarterly, start);
            await Budget(me, "Shopping", 1200, BudgetPeriod.Yearly, start);
            await Budget(me, "Healthcare", 50, BudgetPeriod.Monthly, start, end: new DateOnly(2026, 2, 28));   // ended: left out
            await Budget(me, "Entertainment", 400, BudgetPeriod.Monthly, start, Currency.ZAR);                // a rate exists
            await Budget(me, "Education", 500, BudgetPeriod.Monthly, start, Currency.GBP);                    // no rate
            await me.RateAsync(Currency.USD, Currency.ZAR, 20, "2026-01-01");

            // The migration's own SQL; run twice, it changes nothing the second time.
            await me.Db.Database.ExecuteSqlRawAsync(PlanFromBudgets.Sql);
            await me.Db.Database.ExecuteSqlRawAsync(PlanFromBudgets.Sql);

            var plan = await me.Db.Plans.Include(p => p.Lines).ThenInclude(l => l.Category).SingleAsync();
            Assert.Equal(Periods.MonthStart(Clock.Today), plan.EffectiveFrom);
            Assert.Equal(1, plan.PayDay);
            Assert.Equal(Currency.USD, plan.Currency);
            Assert.Equal(5, plan.Lines.Count);

            decimal Value(string name) => plan.Lines.Single(l => l.Category!.Name == name).Value;
            string? Note(string name) => plan.Lines.Single(l => l.Category!.Name == name).Notes;

            Assert.Equal(200m, Value("Food and Groceries"));
            Assert.Null(Note("Food and Groceries"));
            Assert.Equal(100m, Value("Transport and Fuel"));
            Assert.Contains("divided by 3", Note("Transport and Fuel"));
            Assert.Equal(100m, Value("Shopping"));
            Assert.Contains("divided by 12", Note("Shopping"));
            Assert.Equal(20m, Value("Entertainment"));
            Assert.Equal(0m, Value("Education"));
            Assert.Contains("no rate to USD", Note("Education"));
            Assert.All(plan.Lines, l => Assert.Equal(PlanLineBehaviour.Variable, l.Behaviour));
            Assert.All(plan.Lines, l => Assert.Equal(PlanLineMode.Fixed, l.Mode));

            Assert.Equal(6, await me.Db.Budgets.CountAsync());

            // The website's "Start from my budgets" follows the same rules, for someone with no plan.
            await using var other = await Person.SignUpAsync(database);
            await Budget(other, "Food and Groceries", 200, BudgetPeriod.Monthly, start);
            await Budget(other, "Transport and Fuel", 300, BudgetPeriod.Quarterly, start);
            await Budget(other, "Shopping", 1200, BudgetPeriod.Yearly, start);

            var made = await other.Plans.FromBudgetsAsync(Clock.Today);
            Assert.True(made.Result.Succeeded, made.Result.Message);
            var mine = await other.Plans.GetAsync(made.Id!.Value, Clock.Today);
            Assert.Equal([200m, 100m, 100m], mine!.Lines.OrderBy(l => l.Name).Select(l => l.Amount).ToArray());
            Assert.False((await other.Plans.FromBudgetsAsync(Clock.Today)).Result.Succeeded);
        }

        [Fact]
        public async Task A_plan_in_another_currency_converts_each_entry_at_its_own_date_and_lists_missing_rates()
        {
            await using var me = await Person.SignUpAsync(database);
            var usd = await me.AccountAsync("Dollars", Currency.USD);
            var gbp = await me.AccountAsync("Pounds", Currency.GBP);
            var food = await me.CategoryAsync("Food and Groceries");

            await me.RateAsync(Currency.USD, Currency.ZAR, 18, "2026-01-01");
            await me.RateAsync(Currency.USD, Currency.ZAR, 20, "2026-03-15");

            var request = Simple(food, 1000);
            request.Currency = Currency.ZAR;
            request.Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 500, Currency = Currency.USD }];
            var today = new DateOnly(2026, 3, 20);
            Assert.True((await me.Plans.SaveAsync(request, today)).Result.Succeeded);

            await me.RecordAsync(TransactionType.Expense, 10, usd, "2026-03-05", "Food and Groceries");  // R180
            await me.RecordAsync(TransactionType.Expense, 10, usd, "2026-03-16", "Food and Groceries");  // R200
            var lost = await me.RecordAsync(TransactionType.Expense, 7, gbp, "2026-03-17", "Food and Groceries");

            var month = await me.Plans.MonthAsync(today, today);

            Assert.Equal(Currency.ZAR, month.Currency);
            Assert.Equal(380m, month.Lines.Single().Spent);
            Assert.Equal(9000m, month.Income.Expected);       // 500 at the cycle's first day, 18
            var missing = Assert.Single(month.MissingRates);
            Assert.Equal(lost.Id, missing.TransactionId);
            Assert.Equal(7m, missing.Amount);
            Assert.Equal(Currency.GBP, missing.Currency);
        }

        [Fact]
        public async Task A_plan_is_refused_when_it_does_not_add_up()
        {
            await using var me = await Person.SignUpAsync(database);
            var food = await me.CategoryAsync("Food and Groceries");
            var salary = await me.CategoryAsync("Salary");
            var today = new DateOnly(2026, 3, 20);

            async Task Refused(PlanRequest r, string words)
            {
                var (result, _) = await me.Plans.SaveAsync(r, today);
                Assert.False(result.Succeeded);
                Assert.Contains(words, result.Message);
            }

            await Refused(new PlanRequest { Lines = [new PlanLineRequest { Value = 1 }] }, "needs a name");
            await Refused(new PlanRequest { Lines = [new PlanLineRequest { CategoryId = salary, Value = 1 }] }, "expense categories");
            await Refused(new PlanRequest { Lines = [new PlanLineRequest { CategoryId = food, Group = CategoryGroup.Needs, Value = 1 }] }, "not both");
            await Refused(new PlanRequest { Lines = [new PlanLineRequest { CategoryId = food, Value = 1 }, new PlanLineRequest { CategoryId = food, Value = 2 }] }, "twice");
            await Refused(new PlanRequest { Lines = [new PlanLineRequest { CategoryId = food, Value = 100, Ceiling = 90 }] }, "ceiling");
            await Refused(new PlanRequest { Lines = [new PlanLineRequest { CategoryId = food, Mode = PlanLineMode.PercentOfIncome, Value = 120 }] }, "100%");
            await Refused(new PlanRequest { Lines = [new PlanLineRequest { CategoryId = food, Mode = PlanLineMode.PercentOfIncome, Value = 5, SourceKey = "nope" }] }, "not in the plan");
            await Refused(new PlanRequest { PayDay = 31 }, "payday");
            await Refused(new PlanRequest { Incomes = [new PlanIncomeRequest { ExpectedAmount = 10 }] }, "who each income");

            Assert.False(await me.Db.Plans.AnyAsync());
        }

        [Fact]
        public async Task A_line_needs_no_category_group_or_person_only_a_name()
        {
            await using var me = await Person.SignUpAsync(database);
            var today = new DateOnly(2026, 3, 20);

            var (result, _) = await me.Plans.SaveAsync(
                new PlanRequest { Lines = [new PlanLineRequest { Name = "Rent", Value = 500 }] }, today);

            Assert.True(result.Succeeded, result.Message);
            var line = await me.Db.PlanLines.SingleAsync();
            Assert.Equal("Rent", line.Name);
            Assert.Null(line.CategoryId);
            Assert.Null(line.Group);
            Assert.Null(line.MemberId);
        }

        // ---------- Helpers ----------

        private static PlanRequest Simple(int category, decimal amount) => new()
        {
            Name = "Test plan",
            Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000, Currency = Currency.USD }],
            Lines = [new PlanLineRequest { CategoryId = category, Value = amount }]
        };

        private static async Task Budget(Person p, string category, decimal amount, BudgetPeriod period, DateOnly start, Currency currency = Currency.USD, DateOnly? end = null)
        {
            var result = await p.Budgets.SaveAsync(null, new BudgetFormViewModel
            {
                CategoryId = await p.CategoryAsync(category), Amount = amount, Currency = currency,
                Period = period, StartDate = start, EndDate = end, Name = category
            });

            Assert.True(result.Succeeded, result.Message);
        }
    }
}
