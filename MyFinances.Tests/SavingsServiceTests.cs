using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    /// <summary>
    /// Savings and goal timelines against a real ledger: the saving rate
    /// and "saved so far" without double counting, the goal order, the
    /// emergency target, plan and pace dates, the cost of a choice in
    /// days, sinking funds, the payday transfer that waits to be
    /// confirmed, and extra income placed.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class SavingsServiceTests(TestDatabase database)
    {
        private static readonly DateOnly Today = new(2026, 6, 15);

        private static DateOnly D(string date) => DateOnly.Parse(date);

        [Fact]
        public async Task The_saving_rate_comes_from_the_ledger_and_saved_so_far_counts_each_amount_once()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000);
            var savings = await AccountOfAsync(me, "Savings", AccountType.Savings, 1000);
            await AccountOfAsync(me, "Unit trust", AccountType.Investment, 500);

            await PlanAsync(me, 1500, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 900 });

            await IncomeAsync(me, bank, 1500, "2026-06-02", "Employer");
            await me.RecordAsync(TransactionType.Expense, 300, bank, "2026-06-05", "Food and Groceries");
            // A transfer to savings is saving, not spending.
            await me.RecordAsync(TransactionType.Transfer, 200, bank, "2026-06-06", to: savings, received: 200);

            // A goal kept in the savings account, one kept nowhere in particular, one cancelled.
            var house = await GoalAsync(me, "House", 5000, account: savings);
            var holiday = await GoalAsync(me, "Holiday", 1000);
            var old = await GoalAsync(me, "Old idea", 1000);
            await ContributeAsync(me, house, 400);
            await ContributeAsync(me, holiday, 200);
            await ContributeAsync(me, old, 100);
            await me.Goals.SaveAsync(old, await FormAsync(me, old, f => f.Status = GoalStatus.Cancelled));

            // An investment holding counts; a house does not.
            me.Db.Holdings.Add(new Holding { Name = "Shares", Kind = HoldingKind.Asset, Category = HoldingCategory.Investment, Currency = Currency.USD, Valuations = [new HoldingValuation { Date = D("2026-05-01"), Value = 300 }] });
            me.Db.Holdings.Add(new Holding { Name = "Home", Kind = HoldingKind.Asset, Category = HoldingCategory.Property, Currency = Currency.USD, Valuations = [new HoldingValuation { Date = D("2026-05-01"), Value = 50000 }] });
            await me.Db.SaveChangesAsync();

            var summary = await me.Savings.SummaryAsync(Today);

            // This cycle: income received less spending, as the ledger has it.
            var ledgerIn = await me.Db.Transactions.Where(t => t.Type == TransactionType.Income && t.Date >= D("2026-06-01") && t.Date <= D("2026-06-30")).SumAsync(t => t.Amount);
            var ledgerOut = await me.Db.Transactions.Where(t => t.Type == TransactionType.Expense && t.Date >= D("2026-06-01") && t.Date <= D("2026-06-30")).SumAsync(t => t.Amount);
            Assert.Equal(ledgerIn, summary.ThisCycle.Income);
            Assert.Equal(ledgerOut, summary.ThisCycle.Spent);
            Assert.Equal(1200m, summary.ThisCycle.Saved);
            Assert.Equal(80.0m, summary.ThisCycle.Rate);
            Assert.Equal(1200m, summary.SavedThisYear);
            Assert.Equal(80.0m, summary.RateThisYear);
            Assert.True(summary.Trend[^1].IsRunning);

            // Saved so far: the savings account in full (1,000 + 200), the house goal inside it and not added again,
            // the holiday goal on its own, investments with the holding, the cancelled goal and the house left out.
            var parts = summary.SavedSoFar.Parts.ToDictionary(p => p.Kind);
            Assert.Equal(200m, parts[Savings.GoalsPart].Amount);
            Assert.Equal(1200m, parts[Savings.SavingsPart].Amount);
            Assert.Equal(400m, parts[Savings.SavingsPart].Earmarked);
            Assert.Contains("$400.00 is set aside for goals, counted here only", parts[Savings.SavingsPart].Note);
            Assert.Equal(800m, parts[Savings.InvestmentsPart].Amount);
            Assert.Equal(2200m, summary.SavedSoFar.Total);
            Assert.Equal(summary.SavedSoFar.Total, summary.SavedSoFar.Parts.Sum(p => p.Amount));
        }

        [Fact]
        public async Task Goals_keep_their_order_an_emergency_fund_goes_first_and_retargeting_keeps_history()
        {
            await using var me = await Person.SignUpAsync(database);

            var car = await GoalAsync(me, "Car", 2000);
            var holiday = await GoalAsync(me, "Holiday", 1000);
            var fund = await GoalAsync(me, "Rainy day", 1500, kind: GoalKind.Emergency);

            Assert.Equal(["Rainy day", "Car", "Holiday"], (await me.Goals.ListAsync()).Select(p => p.Goal.Name));
            Assert.Equal(Savings.DefaultCoverMonths, (await me.Db.SavingsGoals.FindAsync(fund))!.CoverMonths);

            // Only one emergency fund.
            var second = await me.Goals.SaveAsync(null, new GoalFormViewModel { Name = "Another", TargetAmount = 10, Currency = Currency.USD, Kind = GoalKind.Emergency });
            Assert.False(second.Succeeded);

            // Up and down, and a whole new order.
            Assert.True((await me.Goals.MoveAsync(holiday, up: true)).Succeeded);
            Assert.Equal(["Rainy day", "Holiday", "Car"], (await me.Goals.ListAsync()).Select(p => p.Goal.Name));
            Assert.True((await me.Goals.ReorderAsync([car])).Succeeded);
            Assert.Equal(["Car", "Rainy day", "Holiday"], (await me.Goals.ListAsync()).Select(p => p.Goal.Name));

            // Planned saving goes to the first unfunded, unpaused goal.
            var states = await GoalService.StatesAsync(me.Db, Currency.USD, await me.Currency.LoadAsync(), Today);
            Assert.Equal("Car", GoalMath.First(states)!.Name);
            Assert.True((await me.Goals.PauseAsync(car, true)).Succeeded);
            states = await GoalService.StatesAsync(me.Db, Currency.USD, await me.Currency.LoadAsync(), Today);
            Assert.Equal("Rainy day", GoalMath.First(states)!.Name);
            await ContributeAsync(me, fund, 1500);
            states = await GoalService.StatesAsync(me.Db, Currency.USD, await me.Currency.LoadAsync(), Today);
            Assert.Equal("Holiday", GoalMath.First(states)!.Name);
            Assert.True((await me.Goals.PauseAsync(car, false)).Succeeded);

            // Re-targeting keeps what it was.
            await me.Goals.SaveAsync(holiday, await FormAsync(me, holiday, f => { f.TargetAmount = 1250; f.TargetDate = D("2027-03-01"); }));
            var change = await me.Db.GoalTargetChanges.SingleAsync(c => c.GoalId == holiday);
            Assert.Equal(1000m, change.OldTarget);
            Assert.Equal(1250m, change.NewTarget);
            Assert.Null(change.OldDate);
            Assert.Equal(D("2027-03-01"), change.NewDate);

            // Saving with nothing changed adds no history.
            await me.Goals.SaveAsync(holiday, await FormAsync(me, holiday, _ => { }));
            Assert.Equal(1, await me.Db.GoalTargetChanges.CountAsync(c => c.GoalId == holiday));
        }

        [Fact]
        public async Task The_emergency_target_is_months_of_cover_times_the_plans_essentials()
        {
            await using var me = await Person.SignUpAsync(database);

            await PlanAsync(me, 2000,
                new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400 },
                new PlanLineRequest { Group = CategoryGroup.Household, Value = 100 },
                new PlanLineRequest { Group = CategoryGroup.DebtRepayment, Value = 50 },
                new PlanLineRequest { Group = CategoryGroup.Wants, Value = 200 },
                new PlanLineRequest { Group = CategoryGroup.Giving, Value = 100 });

            var (essentials, _) = await me.Plans.EssentialsAsync(Today);
            Assert.Equal(550m, essentials);

            var none = await me.Savings.SummaryAsync(Today);
            Assert.Null(none.Emergency.GoalId);
            Assert.Equal(1650m, none.Emergency.SuggestedTarget);   // 3 × 550

            var fund = await GoalAsync(me, "Emergency fund", 3300, kind: GoalKind.Emergency, cover: 6);
            await ContributeAsync(me, fund, 825);

            var summary = await me.Savings.SummaryAsync(Today);
            Assert.Equal(fund, summary.Emergency.GoalId);
            Assert.Equal(6, summary.Emergency.CoverMonths);
            Assert.Equal(3300m, summary.Emergency.SuggestedTarget);
            Assert.Equal(1.5m, summary.Emergency.MonthsOfCover);   // 825 ÷ 550

            // Months of cover stay within sense.
            Assert.False((await me.Goals.SaveAsync(fund, await FormAsync(me, fund, f => f.CoverMonths = 40))).Succeeded);
        }

        [Fact]
        public async Task Plan_and_pace_dates_come_from_the_plan_and_the_last_three_whole_cycles()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0, "2026-01-01");

            // Saved 0 in February, then 300, 400 and 500: the pace is the last three, 400.
            foreach (var (month, spent) in new[] { ("02", 1000m), ("03", 700m), ("04", 600m), ("05", 500m) })
            {
                await IncomeAsync(me, bank, 1000, $"2026-{month}-01", "Employer");
                await me.RecordAsync(TransactionType.Expense, spent, bank, $"2026-{month}-10", "Food and Groceries");
            }

            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400 });
            var goal = await GoalAsync(me, "Goal A", 1200);

            var summary = await me.Savings.SummaryAsync(Today);
            Assert.Equal(600m, summary.PlannedSaving);
            Assert.Equal(400m, summary.Pace);
            Assert.Equal(3, summary.PaceCycles);

            var t = summary.Goals.Single(g => g.Id == goal).Timeline!;
            Assert.Equal(2.0m, t.PlanMonths);
            Assert.Equal(Today.AddDays(61), t.PlanDate);   // 2 months × 30.4 days
            Assert.Equal(3.0m, t.PaceMonths);
            Assert.Equal(Today.AddDays(92), t.PaceDate);
            Assert.StartsWith("Estimates.", t.Assumption);

            // Spending beyond plan moves the dates at once: a bigger plan line lowers planned saving.
            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 700 });
            var later = (await me.Savings.SummaryAsync(Today)).Goals.Single(g => g.Id == goal).Timeline!;
            Assert.Equal(4.0m, later.PlanMonths);
        }

        [Fact]
        public async Task A_goal_is_not_reachable_at_this_pace_when_spending_runs_above_income()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000, "2026-01-01");

            foreach (var month in new[] { "03", "04", "05" })
            {
                await IncomeAsync(me, bank, 1000, $"2026-{month}-01", "Employer");
                await me.RecordAsync(TransactionType.Expense, 1100, bank, $"2026-{month}-10", "Food and Groceries");
            }

            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 1000 });
            var goal = await GoalAsync(me, "Goal A", 1200);

            var summary = await me.Savings.SummaryAsync(Today);
            Assert.Equal(0m, summary.PlannedSaving);
            Assert.Equal(-100m, summary.Pace);

            var t = summary.Goals.Single(g => g.Id == goal).Timeline!;
            Assert.Null(t.PlanDate);
            Assert.Equal("Not reachable at the planned saving", t.PlanText);
            Assert.Null(t.PaceDate);
            Assert.Equal("Not reachable at this pace", t.PaceText);
        }

        [Fact]
        public async Task A_stretch_shows_its_cost_in_days_of_the_first_goal_on_the_month_view_and_after_saving()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var family = await me.CategoryAsync("Family Support");

            // The worked example: 1,500 in, 930 of lines, 570 planned saving.
            await PlanAsync(me, 1500,
                new PlanLineRequest { Group = CategoryGroup.Needs, Value = 830, Behaviour = PlanLineBehaviour.Fixed },
                new PlanLineRequest { CategoryId = family, Value = 100, Ceiling = 160, Behaviour = PlanLineBehaviour.Lumpy });
            await GoalAsync(me, "Goal A", 3000);

            var spent = await me.RecordAsync(TransactionType.Expense, 160, bank, "2026-06-10", "Family Support");

            var month = await me.Plans.MonthAsync(Today, Today);
            Assert.Equal(570m, month.Saving.Planned);

            var line = month.Lines.Single(l => l.CategoryId == family);
            Assert.Equal(PlanLineStatus.Stretch, line.Status);
            Assert.Equal(60m, line.Cost!.Amount);
            Assert.Equal(3, line.Cost.Days);
            Assert.Equal("Goal A", line.Cost.Goal);
            Assert.EndsWith("This delays Goal A by about 3 days.", line.Cost.Text);

            var effect = (await me.Plans.EffectAsync(spent.Id, null, Today))!;
            Assert.Equal("Family Support is $60.00 above plan, within its ceiling. This delays Goal A by about 3 days.", effect.Text);
            Assert.Equal(3, effect.Days);

            // Found by the phone's own id too.
            var clientId = Guid.NewGuid();
            var fromPhone = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense, Amount = 5, AccountId = bank, Date = D("2026-06-11"),
                Description = "Airtime for Gogo", CategoryId = family, ClientId = clientId
            });
            Assert.True(fromPhone.Succeeded, fromPhone.Error);
            var byClient = await me.Plans.EffectAsync(null, clientId, Today);
            Assert.Equal("Family Support is $65.00 above plan, past its ceiling of $160.00. This delays Goal A by about 3 days.", byClient?.Text);

            // A cycle that has ended carries no days.
            var past = await me.Plans.MonthAsync(Today, Today.AddMonths(1));
            Assert.Null(past.Lines.Single(l => l.CategoryId == family).Cost!.Days);
        }

        [Fact]
        public async Task Sinking_funds_set_aside_their_share_of_planned_saving_and_ask_for_all_of_it_once_past_due()
        {
            await using var me = await Person.SignUpAsync(database);

            await PlanAsync(me, 1500, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 930 });
            await GoalAsync(me, "Goal A", 3000);

            // A sinking fund needs its due date.
            var undated = await me.Goals.SaveAsync(null, new GoalFormViewModel { Name = "Fees", TargetAmount = 100, Currency = Currency.USD, Kind = GoalKind.SinkingFund });
            Assert.False(undated.Succeeded);

            await GoalAsync(me, "School fees", 1200, kind: GoalKind.SinkingFund, due: Today.AddMonths(6));
            var insurance = await GoalAsync(me, "Insurance", 400, kind: GoalKind.SinkingFund, due: Today.AddDays(-14));
            await ContributeAsync(me, insurance, 100);

            var block = (await me.Plans.MonthAsync(Today, Today)).SetAside!;
            Assert.Equal(200m, block.Items.Single(i => i.Name == "School fees").Amount);
            var late = block.Items.Single(i => i.Name == "Insurance");
            Assert.Equal(300m, late.Amount);
            Assert.True(late.PastDue);
            Assert.Equal(500m, block.Total);
            Assert.Equal(70m, block.LeftForGoals);
            Assert.Equal("Goal A", block.FirstGoal);

            // Goal dates use what is left after them: 3,000 ÷ 70.
            var summary = await me.Savings.SummaryAsync(Today);
            Assert.Equal(500m, summary.SetAside);
            Assert.Equal(70m, summary.ForGoals);
            Assert.Equal(42.9m, summary.Goals.Single(g => g.Name == "Goal A").Timeline!.PlanMonths);
            Assert.Equal(200m, summary.Goals.Single(g => g.Name == "School fees").MonthlySetAside);
            Assert.True(summary.Goals.Single(g => g.Name == "Insurance").PastDue);
        }

        [Fact]
        public async Task A_payday_transfer_waits_to_be_confirmed_and_is_never_posted_on_its_own()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000);
            var savings = await AccountOfAsync(me, "Savings", AccountType.Savings, 0);
            var house = await GoalAsync(me, "House", 5000, account: savings);

            var (setUp, billId) = await me.Goals.SetUpPaydayAsync(house, new PaydayTransferRequest { Amount = 300, FromAccountId = bank, NextDueDate = D("2026-06-01") });
            Assert.True(setUp.Succeeded, setUp.Message);

            // Due, and waiting: nothing has moved.
            var waiting = (await me.Savings.SummaryAsync(Today)).Transfers.Single();
            Assert.True(waiting.IsDue);
            Assert.Equal(300m, waiting.Amount);
            Assert.Equal("Bank", waiting.FromAccount);
            Assert.Equal("Savings", waiting.ToAccount);
            Assert.False(await me.Db.GoalContributions.AnyAsync());
            Assert.Equal(2000m, await me.BalanceAsync(bank));
            Assert.False(await me.Db.Transactions.AnyAsync(t => t.Type == TransactionType.Expense));

            // One tap: the money moves into the goal's account and counts towards it, not as an expense.
            var paid = await me.Bills.PayAsync(billId!.Value, new BillPaymentFormViewModel { PaidDate = D("2026-06-01"), Amount = 300 });
            Assert.True(paid.Succeeded, paid.Message);
            Assert.StartsWith("$300.00 put towards House.", paid.Message);
            Assert.Equal(300m, await me.Goals.SavedAsync(house));
            Assert.Equal(1700m, await me.BalanceAsync(bank));
            Assert.Equal(300m, await me.BalanceAsync(savings));
            Assert.False(await me.Db.Transactions.AnyAsync(t => t.Type == TransactionType.Expense));

            var next = (await me.Savings.SummaryAsync(Today)).Transfers.Single();
            Assert.Equal(D("2026-07-01"), next.DueDate);
            Assert.False(next.IsDue);

            // Undo takes back the contribution and its transfer.
            Assert.True((await me.Bills.UndoLatestAsync(billId.Value)).Succeeded);
            Assert.Equal(0m, await me.Goals.SavedAsync(house));
            Assert.Equal(2000m, await me.BalanceAsync(bank));
            Assert.True((await me.Savings.SummaryAsync(Today)).Transfers.Single().IsDue);
        }

        [Fact]
        public async Task Extra_income_can_go_to_a_goal_or_stay_as_buffer_but_no_more_than_came_in()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);

            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 600 });
            var goal = await GoalAsync(me, "Holiday", 1000);

            await IncomeAsync(me, bank, 1000, "2026-06-01", "Employer");
            await IncomeAsync(me, bank, 300, "2026-06-08", "Side job");

            var offer = (await me.Savings.SummaryAsync(Today)).Extra!;
            Assert.Equal(300m, offer.Extra);
            Assert.Equal(300m, offer.Available);

            var (toGoal, allocationId) = await me.Savings.AllocateAsync(new IncomeAllocationRequest { GoalId = goal, Amount = 200 }, Today);
            Assert.True(toGoal.Succeeded, toGoal.Message);
            Assert.Equal(200m, await me.Goals.SavedAsync(goal));

            var tooMuch = await me.Savings.AllocateAsync(new IncomeAllocationRequest { Amount = 150 }, Today);
            Assert.False(tooMuch.Result.Succeeded);
            Assert.Contains("$100.00", tooMuch.Result.Message);

            Assert.True((await me.Savings.AllocateAsync(new IncomeAllocationRequest { Amount = 100 }, Today)).Result.Succeeded);
            var placed = (await me.Savings.SummaryAsync(Today)).Extra!;
            Assert.Equal(0m, placed.Available);
            Assert.Equal(["Holiday", "Buffer"], placed.Allocations.Select(a => a.Where));

            // Undo gives the money back to place again, and takes the contribution with it.
            Assert.True((await me.Savings.UndoAllocationAsync(allocationId!.Value, Today)).Succeeded);
            Assert.Equal(0m, await me.Goals.SavedAsync(goal));
            Assert.Equal(200m, (await me.Savings.SummaryAsync(Today)).Extra!.Available);
        }

        [Fact]
        public async Task Nobody_sees_or_changes_anyone_elses_goals_order_history_or_placements()
        {
            await using var me = await Person.SignUpAsync(database);
            await using var them = await Person.SignUpAsync(database);

            var mine = await GoalAsync(me, "Mine", 1000);
            await me.Goals.SaveAsync(mine, await FormAsync(me, mine, f => f.TargetAmount = 2000));
            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 600 });
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);
            await IncomeAsync(me, bank, 1300, "2026-06-01", "Employer");
            var (_, placed) = await me.Savings.AllocateAsync(new IncomeAllocationRequest { Amount = 100 }, Today);

            Assert.Empty(await them.Goals.ListAsync());
            Assert.False(await them.Db.GoalTargetChanges.AnyAsync());
            Assert.False(await them.Db.IncomeAllocations.AnyAsync());
            Assert.False((await them.Goals.MoveAsync(mine, true)).Found);
            Assert.False((await them.Goals.PauseAsync(mine, true)).Found);
            Assert.False((await them.Goals.ReorderAsync([mine])).Succeeded);
            Assert.False((await them.Goals.SetUpPaydayAsync(mine, new PaydayTransferRequest { Amount = 1, NextDueDate = Today })).Result.Found);
            Assert.False((await them.Savings.UndoAllocationAsync(placed!.Value, Today)).Found);
            Assert.False((await them.Savings.AllocateAsync(new IncomeAllocationRequest { GoalId = mine, Amount = 1 }, Today)).Result.Succeeded);
            Assert.Empty((await them.Savings.SummaryAsync(Today)).Goals);
        }

        // ---------- Helpers ----------

        private static async Task<int> AccountOfAsync(Person me, string name, AccountType type, decimal opening)
        {
            var account = new Account { Name = name, Type = type, Currency = Currency.USD, OpeningBalance = opening, OpeningDate = D("2026-01-01") };
            me.Db.Accounts.Add(account);
            await me.Db.SaveChangesAsync();
            return account.Id;
        }

        private static async Task PlanAsync(Person me, decimal income, params PlanLineRequest[] lines)
        {
            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = income }],
                Lines = lines.ToList()
            }, Today);

            Assert.True(saved.Result.Succeeded, saved.Result.Message);
        }

        private static async Task IncomeAsync(Person me, int account, decimal amount, string date, string from)
        {
            var result = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Income,
                Amount = amount,
                AccountId = account,
                Date = D(date),
                Description = "Pay",
                CategoryId = await me.CategoryAsync("Salary"),
                Counterparty = from
            });

            Assert.True(result.Succeeded, result.Error);
        }

        private static async Task<int> GoalAsync(Person me, string name, decimal target, GoalKind kind = GoalKind.Standard,
            int? account = null, DateOnly? due = null, int? cover = null)
        {
            var form = new GoalFormViewModel
            {
                Name = name,
                TargetAmount = target,
                Currency = Currency.USD,
                AccountId = account,
                Kind = kind,
                DueDate = due,
                CoverMonths = cover
            };

            var result = await me.Goals.SaveAsync(null, form);
            Assert.True(result.Succeeded, result.Message);

            return form.Id!.Value;
        }

        private static async Task ContributeAsync(Person me, int goal, decimal amount)
        {
            var result = await me.Goals.ContributeAsync(goal, new ContributionFormViewModel { Date = D("2026-06-03"), Amount = amount });
            Assert.True(result.Succeeded, result.Message);
        }

        private static async Task<GoalFormViewModel> FormAsync(Person me, int id, Action<GoalFormViewModel> change)
        {
            var g = await me.Db.SavingsGoals.AsNoTracking().SingleAsync(x => x.Id == id);
            var form = new GoalFormViewModel
            {
                Name = g.Name,
                TargetAmount = g.TargetAmount,
                Currency = g.Currency,
                TargetDate = g.TargetDate,
                AccountId = g.AccountId,
                Status = g.Status,
                Icon = g.Icon,
                Kind = g.Kind,
                DueDate = g.DueDate,
                CoverMonths = g.CoverMonths
            };

            change(form);
            return form;
        }
    }
}
