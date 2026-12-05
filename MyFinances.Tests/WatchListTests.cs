using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    /// <summary>
    /// The watch list (4.11, 4.17, 4.18): each rule speaks at its
    /// threshold and stays quiet below it, a person's own threshold and
    /// muting are honoured, and the list is ranked and capped at five.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class WatchListTests(TestDatabase database)
    {
        private static readonly DateOnly Today = new(2026, 6, 15);

        private static DateOnly D(string date) => DateOnly.Parse(date);

        [Fact]
        public async Task A_debt_past_its_due_date_is_watched_and_several_make_one_item()
        {
            await using var me = await Person.SignUpAsync(database);
            await DebtAsync(me, "Tafadzwa", DebtDirection.OwedToMe, 200, D("2026-06-10"));

            var item = Assert.Single(await RuleAsync(me, Watch.DebtOverdue));
            Assert.Equal(WatchLevel.Urgent, item.Level);
            Assert.Contains("5 days ago", item.Reason);
            Assert.Contains(item.Figures, f => f.Label == "Days past due" && f.Value == "5");

            // Five days late: watched from five days, not from six.
            await SetAsync(me, Watch.DebtOverdue, 5);
            Assert.Single(await RuleAsync(me, Watch.DebtOverdue));
            await SetAsync(me, Watch.DebtOverdue, 6);
            Assert.Empty(await RuleAsync(me, Watch.DebtOverdue));

            await SetAsync(me, Watch.DebtOverdue, null);
            await DebtAsync(me, "Bank", DebtDirection.IOwe, 500, D("2026-06-01"));
            var both = Assert.Single(await RuleAsync(me, Watch.DebtOverdue));
            Assert.Equal("debt-overdue:debts", both.Key);
            Assert.Equal("2 debts are past their due date", both.Title);
        }

        [Fact]
        public async Task A_line_over_its_plan_is_watched_from_the_threshold()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000);
            await PlanAsync(me, 1000, new PlanLineRequest { CategoryId = await me.CategoryAsync("Food and Groceries"), Value = 100 });
            await me.RecordAsync(TransactionType.Expense, 110, bank, "2026-06-05", "Food and Groceries");

            // 10% above plan: the default 10% asks for more than that.
            Assert.Empty(await RuleAsync(me, Watch.LineRunsOut));

            await SetAsync(me, Watch.LineRunsOut, 9);
            var item = Assert.Single(await RuleAsync(me, Watch.LineRunsOut));
            Assert.Equal("Food and Groceries is 10% above plan this cycle", item.Title);
            Assert.Equal(WatchAction.Plan, item.Action);
            Assert.Contains(item.Figures, f => f.Label == "Spent");
        }

        [Fact]
        public async Task A_bill_the_account_cannot_cover_is_watched_within_the_days_set()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 50);
            me.Db.Bills.Add(new Bill { Name = "Rent", Type = BillType.Rent, Amount = 100, Currency = Currency.USD, AccountId = bank, Frequency = Frequency.Monthly, NextDueDate = D("2026-06-20") });
            await me.Db.SaveChangesAsync();

            var item = Assert.Single(await RuleAsync(me, Watch.NotSetAside));
            Assert.Equal("Rent is due in 5 days", item.Title);
            Assert.Contains("short of the", item.Reason);

            await SetAsync(me, Watch.NotSetAside, 5);
            Assert.Single(await RuleAsync(me, Watch.NotSetAside));
            await SetAsync(me, Watch.NotSetAside, 4);
            Assert.Empty(await RuleAsync(me, Watch.NotSetAside));

            // Enough in the account: quiet.
            await SetAsync(me, Watch.NotSetAside, null);
            await me.RecordAsync(TransactionType.Income, 100, bank, "2026-06-10", "Salary");
            Assert.Empty(await RuleAsync(me, Watch.NotSetAside));
        }

        [Fact]
        public async Task Income_the_plan_counts_on_is_watched_once_the_days_have_passed()
        {
            await using var me = await Person.SignUpAsync(database);
            await PlanAsync(me, 1000);

            // Fifteen days into the cycle with nothing in.
            var item = Assert.Single(await RuleAsync(me, Watch.IncomeLate));
            Assert.Contains("nothing of the", item.Title);

            await SetAsync(me, Watch.IncomeLate, 15);
            Assert.Single(await RuleAsync(me, Watch.IncomeLate));
            await SetAsync(me, Watch.IncomeLate, 16);
            Assert.Empty(await RuleAsync(me, Watch.IncomeLate));

            // All of it in: quiet.
            await SetAsync(me, Watch.IncomeLate, null);
            var bank = await me.AccountAsync("Bank", Currency.USD);
            await IncomeAsync(me, bank, 1000, "2026-06-02");
            Assert.Empty(await RuleAsync(me, Watch.IncomeLate));
        }

        [Fact]
        public async Task Family_support_is_watched_above_its_allowance_only()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000);
            await PlanAsync(me, 1000, new PlanLineRequest { CategoryId = await me.CategoryAsync("Family Support"), Value = 100 });

            await me.RecordAsync(TransactionType.Expense, 100, bank, "2026-06-05", "Family Support");
            Assert.Empty(await RuleAsync(me, Watch.FamilySupportOver));

            await me.RecordAsync(TransactionType.Expense, 20, bank, "2026-06-06", "Family Support");
            var item = Assert.Single(await RuleAsync(me, Watch.FamilySupportOver));
            Assert.StartsWith("Family Support is above its allowance", item.Title);

            // Its own rule, not the line rule.
            await SetAsync(me, Watch.LineRunsOut, 0);
            Assert.Empty(await RuleAsync(me, Watch.LineRunsOut));
        }

        [Fact]
        public async Task A_personal_allowance_used_up_is_watched_while_enough_days_are_left()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000);
            var member = new HouseholdMember { Name = "Rudo" };
            me.Db.HouseholdMembers.Add(member);
            await me.Db.SaveChangesAsync();
            await PlanAsync(me, 1000, new PlanLineRequest { MemberId = member.Id, Value = 100 });

            await SpendAsync(me, bank, 60, "2026-06-05", "Shopping", member.Id);
            Assert.Empty(await RuleAsync(me, Watch.AllowanceUsed));

            await SpendAsync(me, bank, 40, "2026-06-06", "Shopping", member.Id);
            var item = Assert.Single(await RuleAsync(me, Watch.AllowanceUsed));
            Assert.Contains("Rudo", item.Title);

            var month = (await me.Plans.CurrentMonthAsync(Today))!;
            await SetAsync(me, Watch.AllowanceUsed, month.DaysLeft);
            Assert.Single(await RuleAsync(me, Watch.AllowanceUsed));
            await SetAsync(me, Watch.AllowanceUsed, month.DaysLeft + 1);
            Assert.Empty(await RuleAsync(me, Watch.AllowanceUsed));
        }

        [Fact]
        public async Task A_habit_over_its_limit_or_rising_month_after_month_is_watched()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var coffee = await me.Db.Categories.SingleAsync(c => c.Name == "Entertainment");
            coffee.IsHabit = true;
            await me.Db.SaveChangesAsync();

            // Rising February to May, three rises in a row.
            await me.RecordAsync(TransactionType.Expense, 10, bank, "2026-02-10", "Entertainment");
            await me.RecordAsync(TransactionType.Expense, 20, bank, "2026-03-10", "Entertainment");
            await me.RecordAsync(TransactionType.Expense, 30, bank, "2026-04-10", "Entertainment");
            await me.RecordAsync(TransactionType.Expense, 40, bank, "2026-05-10", "Entertainment");

            var rising = Assert.Single(await RuleAsync(me, Watch.HabitOver));
            Assert.Equal("Entertainment has risen 3 months in a row", rising.Title);
            Assert.Equal(WatchLevel.Info, rising.Level);

            // Four rises asked for, January had nothing: quiet.
            await SetAsync(me, Watch.HabitOver, 4);
            Assert.Empty(await RuleAsync(me, Watch.HabitOver));

            // Over its limit this month.
            coffee.MonthlyLimit = 50;
            await me.Db.SaveChangesAsync();
            await me.RecordAsync(TransactionType.Expense, 50, bank, "2026-06-10", "Entertainment");
            Assert.Empty(await RuleAsync(me, Watch.HabitOver));
            await me.RecordAsync(TransactionType.Expense, 1, bank, "2026-06-11", "Entertainment");
            var over = Assert.Single(await RuleAsync(me, Watch.HabitOver));
            Assert.Equal(WatchLevel.Warning, over.Level);
        }

        [Fact]
        public async Task Drawdowns_from_savings_are_watched_by_streak_and_by_the_year()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            await PlanAsync(me, 1000);

            foreach (var start in new[] { "2026-04-01", "2026-05-01", "2026-06-01" })
                await DrawdownAsync(me, bank, D(start), 10);

            var covering = Assert.Single(await RuleAsync(me, Watch.SavingsCovering));
            Assert.Equal("Savings were used to cover spending 3 cycles in a row", covering.Title);
            await SetAsync(me, Watch.SavingsCovering, 4);
            Assert.Empty(await RuleAsync(me, Watch.SavingsCovering));

            var drawn = Assert.Single(await RuleAsync(me, Watch.DrawdownsThisYear));
            Assert.Contains("30.00", drawn.Title);
            await SetAsync(me, Watch.DrawdownsThisYear, 29);
            Assert.Single(await RuleAsync(me, Watch.DrawdownsThisYear));
            await SetAsync(me, Watch.DrawdownsThisYear, 30);
            Assert.Empty(await RuleAsync(me, Watch.DrawdownsThisYear));
        }

        [Fact]
        public async Task A_thin_emergency_fund_is_watched_below_the_months_set()
        {
            await using var me = await Person.SignUpAsync(database);
            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 500 });

            // No fund at all: nothing to measure.
            Assert.Empty(await RuleAsync(me, Watch.EmergencyLow));

            var form = new GoalFormViewModel { Name = "Emergency", TargetAmount = 1500, Currency = Currency.USD, Kind = GoalKind.Emergency, CoverMonths = 3 };
            Assert.True((await me.Goals.SaveAsync(null, form)).Succeeded);
            Assert.True((await me.Goals.ContributeAsync(form.Id!.Value, new ContributionFormViewModel { Date = D("2026-06-03"), Amount = 500 })).Succeeded);

            var item = Assert.Single(await RuleAsync(me, Watch.EmergencyLow));
            Assert.StartsWith("The emergency fund covers 1 months", item.Title);

            await SetAsync(me, Watch.EmergencyLow, 1);
            Assert.Empty(await RuleAsync(me, Watch.EmergencyLow));
        }

        [Fact]
        public async Task A_saving_rate_falling_cycle_after_cycle_is_watched()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);
            await PlanAsync(me, 1000, today: D("2026-03-10"));

            // Saving 50%, then 40%, then 30%.
            foreach (var (month, spent) in new[] { ("03", 500m), ("04", 600m), ("05", 700m) })
            {
                await IncomeAsync(me, bank, 1000, $"2026-{month}-02");
                await me.RecordAsync(TransactionType.Expense, spent, bank, $"2026-{month}-05", "Food and Groceries");
            }

            var item = Assert.Single(await RuleAsync(me, Watch.SavingRateFalling));
            Assert.Equal("50%, then 40%, then 30%.", item.Reason);

            await SetAsync(me, Watch.SavingRateFalling, 3);
            Assert.Empty(await RuleAsync(me, Watch.SavingRateFalling));
        }

        [Fact]
        public async Task Unplanned_spending_growing_is_watched_from_the_percent_set()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);

            await SpendAsync(me, bank, 100, "2026-03-10", "Shopping", intent: TransactionIntent.Unplanned);
            await SpendAsync(me, bank, 100, "2026-04-10", "Shopping", intent: TransactionIntent.Impulse);
            await SpendAsync(me, bank, 500, "2026-04-11", "Shopping", intent: TransactionIntent.Planned);
            await SpendAsync(me, bank, 120, "2026-05-10", "Shopping", intent: TransactionIntent.Impulse);

            // 120 against an average of 100: 20% up.
            var item = Assert.Single(await RuleAsync(me, Watch.UnplannedGrowing));
            Assert.Equal("/Reports/Show/intent", item.Link);

            await SetAsync(me, Watch.UnplannedGrowing, 21);
            Assert.Empty(await RuleAsync(me, Watch.UnplannedGrowing));
        }

        [Fact]
        public async Task A_member_share_growing_is_watched_by_points()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var a = new HouseholdMember { Name = "Rudo" };
            var b = new HouseholdMember { Name = "Farai" };
            me.Db.HouseholdMembers.AddRange(a, b);
            await me.Db.SaveChangesAsync();

            foreach (var (month, first) in new[] { ("03", 50m), ("04", 50m), ("05", 70m) })
            {
                await SpendAsync(me, bank, first, $"2026-{month}-10", "Shopping", a.Id);
                await SpendAsync(me, bank, 100 - first, $"2026-{month}-11", "Shopping", b.Id);
            }

            var item = Assert.Single(await RuleAsync(me, Watch.MemberShareGrowing));
            Assert.StartsWith("Rudo's share of household spending was 70%", item.Title);

            await SetAsync(me, Watch.MemberShareGrowing, 20);
            Assert.Single(await RuleAsync(me, Watch.MemberShareGrowing));
            await SetAsync(me, Watch.MemberShareGrowing, 21);
            Assert.Empty(await RuleAsync(me, Watch.MemberShareGrowing));
        }

        [Fact]
        public async Task Days_with_nothing_recorded_are_watched()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 100);
            var today = Clock.Today;

            // Nothing recorded at all: nothing to say yet.
            Assert.Empty(await me.Watch.AllAsync(today.AddDays(10)));

            await me.RecordAsync(TransactionType.Expense, 5, bank, today.AddDays(-3).ToString("yyyy-MM-dd"), "Shopping");

            // Made today, so counted from today however old its date.
            Assert.Empty((await me.Watch.AllAsync(today.AddDays(3))).Where(i => i.Rule == Watch.NoEntries));
            var item = Assert.Single((await me.Watch.AllAsync(today.AddDays(4))).Where(i => i.Rule == Watch.NoEntries));
            Assert.Equal("Nothing recorded for 4 days", item.Title);
        }

        [Fact]
        public async Task Cycles_ended_without_a_review_are_watched_until_reviewed()
        {
            await using var me = await Person.SignUpAsync(database);
            await PlanAsync(me, 1000);
            var later = D("2026-08-15");

            // June and July have ended.
            var item = Assert.Single((await me.Watch.AllAsync(later)).Where(i => i.Rule == Watch.PlanNotReviewed));
            Assert.Equal("2 cycles have ended without a review", item.Title);
            Assert.Equal("/Reviews/Month?date=2026-07-01", item.Link);

            await SetAsync(me, Watch.PlanNotReviewed, 3);
            Assert.Empty((await me.Watch.AllAsync(later)).Where(i => i.Rule == Watch.PlanNotReviewed));

            await SetAsync(me, Watch.PlanNotReviewed, 1);
            var (done, _) = await me.Reviews.DoneAsync(new ReviewDoneRequest { CycleStart = D("2026-07-01") }, later);
            Assert.True(done.Succeeded, done.Message);
            Assert.Empty((await me.Watch.AllAsync(later)).Where(i => i.Rule == Watch.PlanNotReviewed));
        }

        [Fact]
        public async Task Muting_from_the_list_mutes_the_rule_and_a_threshold_out_of_range_is_refused()
        {
            await using var me = await Person.SignUpAsync(database);
            await DebtAsync(me, "Tafadzwa", DebtDirection.OwedToMe, 200, D("2026-06-10"));
            Assert.Single(await RuleAsync(me, Watch.DebtOverdue));

            Assert.True((await me.Watch.MuteAsync(Watch.DebtOverdue)).Succeeded);
            Assert.Empty(await RuleAsync(me, Watch.DebtOverdue));

            var list = await me.Watch.ListAsync(Today);
            Assert.Equal(1, list.Muted);
            Assert.True((await me.Watch.RulesAsync()).Single(r => r.Rule == Watch.DebtOverdue).Muted);

            Assert.False((await me.Watch.SetAsync(Watch.DebtOverdue, new WatchRuleRequest { Muted = false, Threshold = 1000 })).Succeeded);
            Assert.False((await me.Watch.MuteAsync("no-such-rule")).Found);

            Assert.True((await me.Watch.SetAsync(Watch.DebtOverdue, new WatchRuleRequest { Muted = false })).Succeeded);
            Assert.Single(await RuleAsync(me, Watch.DebtOverdue));
        }

        [Fact]
        public async Task The_list_is_ranked_by_level_then_rule_order_and_holds_five()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);
            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 500 });

            // Urgent: a debt overdue. Warning: income late, a bill short. Warning: savings covering three cycles. Info: drawdowns this year.
            await DebtAsync(me, "Tafadzwa", DebtDirection.OwedToMe, 200, D("2026-06-10"));
            me.Db.Bills.Add(new Bill { Name = "Rent", Type = BillType.Rent, Amount = 100, Currency = Currency.USD, AccountId = bank, Frequency = Frequency.Monthly, NextDueDate = D("2026-06-25") });
            me.Db.Bills.Add(new Bill { Name = "Water", Type = BillType.Utilities, Amount = 300, Currency = Currency.USD, AccountId = bank, Frequency = Frequency.Monthly, NextDueDate = D("2026-06-26") });
            await me.Db.SaveChangesAsync();
            await DrawdownAsync(me, bank, D("2026-04-01"), 10);
            await DrawdownAsync(me, bank, D("2026-05-01"), 10);
            await DrawdownAsync(me, bank, D("2026-06-01"), 10);

            var all = await me.Watch.AllAsync(Today);
            Assert.True(all.Count > Watch.MaxItems, string.Join(", ", all.Select(i => i.Key)));

            // Levels never rise down the list; within a level, rules keep their order.
            Assert.Equal(all.OrderByDescending(i => i.Level).Select(i => i.Key), all.Select(i => i.Key));
            Assert.Equal(Watch.DebtOverdue, all[0].Rule);
            var warnings = all.Where(i => i.Level == WatchLevel.Warning).Select(i => Watch.Rules.ToList().FindIndex(r => r.Rule == i.Rule)).ToList();
            Assert.Equal(warnings.Order(), warnings);

            // The bigger shortfall first within a rule.
            var bills = all.Where(i => i.Rule == Watch.NotSetAside).ToList();
            Assert.Equal(["Water is due in 11 days", "Rent is due in 10 days"], bills.Select(b => b.Title));

            var list = await me.Watch.ListAsync(Today);
            Assert.Equal(Watch.MaxItems, list.Items.Count);
            Assert.Equal(all.Count - Watch.MaxItems, list.More);
            Assert.Equal(all.Take(Watch.MaxItems).Select(i => i.Key), list.Items.Select(i => i.Key));
        }

        // ---------- Helpers ----------

        private static async Task<List<WatchItemResponse>> RuleAsync(Person me, string rule) =>
            (await me.Watch.AllAsync(Today)).Where(i => i.Rule == rule).ToList();

        private static async Task SetAsync(Person me, string rule, decimal? threshold)
        {
            var result = await me.Watch.SetAsync(rule, new WatchRuleRequest { Muted = false, Threshold = threshold });
            Assert.True(result.Succeeded, result.Message);
        }

        private static async Task PlanAsync(Person me, decimal income, PlanLineRequest? line = null, DateOnly? today = null)
        {
            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = income }],
                Lines = line == null ? [] : [line]
            }, today ?? Today);

            Assert.True(saved.Result.Succeeded, saved.Result.Message);
        }

        private static async Task IncomeAsync(Person me, int account, decimal amount, string date)
        {
            var result = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Income,
                Amount = amount,
                AccountId = account,
                Date = D(date),
                Description = "Pay",
                CategoryId = await me.CategoryAsync("Salary"),
                Counterparty = "Employer"
            });

            Assert.True(result.Succeeded, result.Error);
        }

        private static async Task SpendAsync(Person me, int account, decimal amount, string date, string category,
            int? spender = null, TransactionIntent? intent = null)
        {
            var result = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense,
                Amount = amount,
                AccountId = account,
                Date = D(date),
                Description = category,
                CategoryId = await me.CategoryAsync(category),
                SpenderId = spender,
                Intent = intent
            });

            Assert.True(result.Succeeded, result.Error);
        }

        private static async Task DebtAsync(Person me, string who, DebtDirection direction, decimal amount, DateOnly due)
        {
            me.Db.Debts.Add(new Debt
            {
                Direction = direction,
                Description = $"Loan with {who}",
                Counterparty = who,
                Type = DebtType.PersonalLoan,
                OriginalAmount = amount,
                Currency = Currency.USD,
                StartDate = D("2026-01-01"),
                DueDate = due,
                Status = DebtStatus.Active
            });

            await me.Db.SaveChangesAsync();
        }

        private static async Task DrawdownAsync(Person me, int account, DateOnly cycleStart, decimal amount)
        {
            var spent = await me.RecordAsync(TransactionType.Expense, amount, account, cycleStart.AddDays(2).ToString("yyyy-MM-dd"), "Shopping");

            me.Db.Drawdowns.Add(new Drawdown
            {
                TransactionId = spent.Id,
                Source = DrawdownSource.Goal,
                CycleStart = cycleStart,
                LineKey = "group:Wants",
                LineName = "Wants",
                Amount = amount,
                Currency = Currency.USD
            });

            await me.Db.SaveChangesAsync();
        }
    }
}
