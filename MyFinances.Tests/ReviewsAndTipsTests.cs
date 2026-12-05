using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    /// <summary>
    /// The monthly review (ranking, the three biggest overruns, decisions
    /// that change the plan from the next cycle only), the year-end
    /// review reconciling with the ledger and its PDF built from the same
    /// figures, tip pacing, and "What if I saved more?" matching the goal
    /// maths.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class ReviewsAndTipsTests(TestDatabase database)
    {
        private static readonly DateOnly June = new(2026, 6, 15);

        private static DateOnly D(string date) => DateOnly.Parse(date);

        // ---------- Monthly review ----------

        [Fact]
        public async Task A_review_ranks_lines_by_difference_and_asks_about_the_three_biggest_overruns()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            await FourLinesAsync(me);

            await SpendAsync(me, bank, 150, "2026-06-05", "Food and Groceries", TransactionIntent.Planned);
            await SpendAsync(me, bank, 130, "2026-06-06", "Transport and Fuel", TransactionIntent.Unplanned);
            await SpendAsync(me, bank, 180, "2026-06-07", "Shopping", TransactionIntent.Impulse);
            await SpendAsync(me, bank, 110, "2026-06-08", "Entertainment");
            await SpendAsync(me, bank, 40, "2026-06-09", "Healthcare");

            var review = await me.Reviews.MonthAsync(D("2026-06-01"), D("2026-07-05"));

            Assert.True(review.HasPlan);
            Assert.True(review.CanReview);
            Assert.Equal(["Shopping", "Food and Groceries", "Transport and Fuel"], review.Overruns.Select(o => o.Name));
            var lines = review.Lines.Select(l => Math.Abs(l.Difference)).ToList();
            Assert.Equal(lines.OrderByDescending(x => x), lines);
            Assert.Equal(review.Spent, review.Lines.Sum(l => l.Spent));

            var shopping = review.Overruns[0];
            Assert.Equal(80m, shopping.Over);
            Assert.Equal(180m, shopping.RaiseTo);
            Assert.Equal(20m, shopping.CutTo);
            Assert.Equal(80m, shopping.SavingCost);

            Assert.Equal(150m, review.Intent.Planned);
            Assert.Equal(130m, review.Intent.Unplanned);
            Assert.Equal(180m, review.Intent.Impulse);
            Assert.Equal(150m, review.Intent.NotTagged);
            Assert.Equal(review.Spent, review.Intent.Total);
        }

        [Fact]
        public async Task Decisions_change_the_plan_from_the_next_cycle_and_leave_past_ones_alone()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            await FourLinesAsync(me);

            await SpendAsync(me, bank, 150, "2026-06-05", "Food and Groceries");
            await SpendAsync(me, bank, 130, "2026-06-06", "Transport and Fuel");
            await SpendAsync(me, bank, 180, "2026-06-07", "Shopping");

            var today = D("2026-07-05");
            var review = await me.Reviews.MonthAsync(D("2026-06-01"), today);
            int Line(string name) => review.Overruns.Single(o => o.Name == name).LineId;

            // The running cycle cannot be reviewed yet.
            var (early, _) = await me.Reviews.DoneAsync(new ReviewDoneRequest { CycleStart = D("2026-07-01") }, today);
            Assert.False(early.Succeeded);

            var (done, after) = await me.Reviews.DoneAsync(new ReviewDoneRequest
            {
                CycleStart = D("2026-06-01"),
                Decisions =
                [
                    new ReviewDecisionRequest { LineId = Line("Shopping"), Decision = ReviewDecision.Raise },
                    new ReviewDecisionRequest { LineId = Line("Food and Groceries"), Decision = ReviewDecision.Cut },
                    new ReviewDecisionRequest { LineId = Line("Transport and Fuel"), Decision = ReviewDecision.Hold }
                ]
            }, today);

            Assert.True(done.Succeeded, done.Message);
            Assert.Contains("2026", done.Message);
            Assert.Equal(ReviewDecision.Raise, after!.Overruns.Single(o => o.Name == "Shopping").Decided);
            Assert.NotNull(after.DoneAt);

            var versions = await me.Plans.VersionsAsync();
            async Task<decimal> ValueAsync(string date, string category)
            {
                var id = await me.CategoryAsync(category);
                return PlanMath.CycleOf(versions, D(date)).Plan!.Lines.Single(l => l.CategoryId == id).Value;
            }

            // June and the running July as they were; August changed.
            foreach (var date in new[] { "2026-06-10", "2026-07-10" })
            {
                Assert.Equal(100m, await ValueAsync(date, "Shopping"));
                Assert.Equal(100m, await ValueAsync(date, "Food and Groceries"));
            }

            Assert.Equal(180m, await ValueAsync("2026-08-10", "Shopping"));
            Assert.Equal(50m, await ValueAsync("2026-08-10", "Food and Groceries"));
            Assert.Equal(100m, await ValueAsync("2026-08-10", "Transport and Fuel"));
            Assert.Equal(100m, await ValueAsync("2026-08-10", "Entertainment"));

            var stored = await me.Db.Reviews.SingleAsync();
            Assert.Equal(D("2026-08-01"), stored.AppliedFrom);
            Assert.Contains($"{Line("Transport and Fuel")}:Hold", stored.Decisions);
        }

        // ---------- Year-end review ----------

        [Fact]
        public async Task The_year_reconciles_with_the_ledger_and_the_pdf_carries_the_same_figures()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000, opened: "2025-12-01");
            var savings = await me.AccountAsync("Savings", Currency.USD);

            await IncomeAsync(me, bank, 1000, "2026-01-02");
            await IncomeAsync(me, bank, 1200, "2026-04-02");
            await me.RecordAsync(TransactionType.Income, 50, bank, "2026-05-02", "Gifts Received");
            await SpendAsync(me, bank, 300, "2026-01-05", "Food and Groceries");
            await SpendAsync(me, bank, 80, "2026-03-05", "Family Support");
            await SpendAsync(me, bank, 45.5m, "2026-05-05", "Shopping", TransactionIntent.Impulse);
            await me.RecordAsync(TransactionType.Transfer, 200, bank, "2026-05-06", to: savings, received: 200);
            // Last year's entry stays out.
            await SpendAsync(me, bank, 999, "2025-12-30", "Shopping");

            var review = await me.Reviews.YearAsync(2026, D("2026-12-04"));

            var inLedger = await me.Db.Transactions.Where(t => t.Type == TransactionType.Income && t.Date.Year == 2026).SumAsync(t => t.Amount);
            var outLedger = await me.Db.Transactions.Where(t => t.Type == TransactionType.Expense && t.Date.Year == 2026).SumAsync(t => t.Amount);
            Assert.Equal(inLedger, review.TotalIn);
            Assert.Equal(outLedger, review.TotalOut);

            ReviewSection Section(string key) => review.Sections.Single(s => s.Key == key);
            decimal Total(string key) => Section(key).Totals![1].Value!.Value;
            Assert.Equal(review.TotalIn, Total("sources"));
            Assert.Equal(review.TotalIn, Total("categories-in"));
            Assert.Equal(review.TotalOut, Total("categories-out"));
            Assert.Equal(review.TotalOut, Total("groups"));
            Assert.Equal(review.TotalOut, Total("recipients"));
            Assert.Equal(review.TotalIn - review.TotalOut, Section("totals").Rows.Single(r => r[0].Text == "In less out")[1].Value);
            Assert.Equal(Reviews.PersonalDataWarning, review.Warning);

            // The PDF is drawn from the very same cells.
            var tables = ReviewExport.Sections(review);
            Assert.Equal(review.Sections.Select(s => s.Title), tables.Select(t => t.Definition.Title));

            foreach (var (section, table) in review.Sections.Zip(tables))
            {
                Assert.Equal(section.Rows.SelectMany(r => r).Select(c => (c.Text, c.Value)), table.Rows.SelectMany(r => r).Select(c => (c.Text, c.Value)));
                Assert.Equal(section.Totals?.Select(c => (c.Text, c.Value)), table.Totals?.Select(c => (c.Text, c.Value)));
            }

            // The file itself is fetched in ApiReviewsTests, where the app's fonts are registered.
        }

        // ---------- Tips ----------

        [Fact]
        public async Task Tips_wait_for_data_come_once_a_week_and_honour_not_now_and_mute()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);
            await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 600 }]
            }, June);

            var now = new DateTime(2026, 6, 15, 8, 0, 0, DateTimeKind.Utc);

            // Two entries, recent: too soon.
            await IncomeAsync(me, bank, 1000, "2026-06-02");
            await SpendAsync(me, bank, 950, "2026-06-03", "Food and Groceries");
            Assert.Null(await me.Tips.CurrentAsync(June, now));

            // Three entries, the first a month ago: a tip, with its guidance.
            await SpendAsync(me, bank, 20, "2026-05-10", "Food and Groceries");
            var first = await me.Tips.CurrentAsync(June, now);
            Assert.NotNull(first);
            Assert.Equal(Tips.EmergencyFund, first.Kind);
            Assert.Equal(Tips.Guidance, first.Guidance);

            // The same tip all week.
            Assert.Equal(Tips.EmergencyFund, (await me.Tips.CurrentAsync(June.AddDays(3), now.AddDays(3)))!.Kind);

            // "Not now": nothing more this week, then another kind; the snoozed one waits a month.
            Assert.True((await me.Tips.SnoozeAsync(Tips.EmergencyFund, June)).Succeeded);
            Assert.Null(await me.Tips.CurrentAsync(June.AddDays(3), now.AddDays(3)));

            var next = await me.Tips.CurrentAsync(June.AddDays(8), now.AddDays(8));
            Assert.NotNull(next);
            Assert.NotEqual(Tips.EmergencyFund, next.Kind);

            // "Don't show this kind": gone for good, the snoozed one back after its month.
            Assert.True((await me.Tips.MuteAsync(next.Kind)).Succeeded);
            var later = await me.Tips.CurrentAsync(June.AddDays(31), now.AddDays(31));
            Assert.Equal(Tips.EmergencyFund, later?.Kind);
            Assert.Contains(next.Kind, await me.Tips.MutedAsync());

            // Tips off in Settings: none.
            var settings = await me.Db.UserSettings.SingleAsync();
            settings.TipsEnabled = false;
            await me.Db.SaveChangesAsync();
            me.Db.ChangeTracker.Clear();
            Assert.Null(await new TipService(me.Db, me.Savings, new UserPreferences(me.Db, me.User)).CurrentAsync(June.AddDays(60), now.AddDays(60)));
        }

        [Fact]
        public async Task The_windfall_split_suggests_half_to_the_first_goal_and_places_what_is_kept()
        {
            var parts = SavingsService.Split(101, 7, "Car");
            Assert.Equal([50.5m, 30.3m, 20.2m], parts.Select(p => p.Amount));
            Assert.Equal(101m, parts.Sum(p => p.Amount));
            Assert.Equal(["goal", "buffer", "spend"], parts.Select(p => p.Key));

            var noGoal = SavingsService.Split(100, null, null);
            Assert.Equal([80m, 20m], noGoal.Select(p => p.Amount));

            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);
            await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 600 }]
            }, June);
            var car = new GoalFormViewModel { Name = "Car", TargetAmount = 5000, Currency = Currency.USD };
            Assert.True((await me.Goals.SaveAsync(null, car)).Succeeded);
            await IncomeAsync(me, bank, 1000, "2026-06-02");
            await me.RecordAsync(TransactionType.Income, 200, bank, "2026-06-04", "Gifts Received");

            var extra = (await me.Savings.SummaryAsync(June)).Extra!;
            Assert.Equal([100m, 60m, 40m], extra.Suggested!.Select(p => p.Amount));

            // Editable: more to the goal than suggested, but never more than is available.
            Assert.False((await me.Savings.SplitAsync(new SplitRequest { Parts = [new SplitPartRequest { GoalId = car.Id, Amount = 201 }] }, June)).Succeeded);

            var placed = await me.Savings.SplitAsync(new SplitRequest
            {
                Parts = [new SplitPartRequest { GoalId = car.Id, Amount = 120 }, new SplitPartRequest { Buffer = true, Amount = 50 }]
            }, June);

            Assert.True(placed.Succeeded, placed.Message);
            var after = (await me.Savings.SummaryAsync(June)).Extra!;
            Assert.Equal(30m, after.Available);
            Assert.Equal(2, after.Allocations.Count);
        }

        // ---------- What if I saved more? ----------

        [Fact]
        public async Task What_if_matches_the_goal_maths_and_apply_trims_wants_from_the_next_cycle()
        {
            await using var me = await Person.SignUpAsync(database);
            await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines =
                [
                    new PlanLineRequest { Group = CategoryGroup.Needs, Value = 500 },
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Shopping"), Value = 150 },
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Entertainment"), Value = 50 }
                ]
            }, June);

            var car = new GoalFormViewModel { Name = "Car", TargetAmount = 3000, Currency = Currency.USD };
            Assert.True((await me.Goals.SaveAsync(null, car)).Succeeded);

            var summary = await me.Savings.SummaryAsync(June);
            var planned = summary.PlannedSaving!.Value;

            // Nothing moved: the dates the Save view shows.
            var none = await me.Savings.WhatIfAsync(0, June);
            Assert.Equal(summary.Goals.Single().Timeline?.PlanDate, none.Goals.Single().Now);

            var whatIf = await me.Savings.WhatIfAsync(100, June);
            var states = await GoalService.StatesAsync(me.Db, Currency.USD, await me.Currency.LoadAsync(), June);
            var expected = GoalMath.Timelines(states, planned + 100, null, 0, 0, Currency.USD, June);

            Assert.Equal(planned + 100, whatIf.NewSaving);
            Assert.Equal(expected[car.Id!.Value].PlanDate, whatIf.Goals.Single().Now);
            Assert.True(whatIf.Goals.Single().DaysSooner > 0);
            Assert.Equal(D("2026-07-01"), whatIf.AppliesFrom);

            // Taken from wants in proportion: 75 from Shopping, 25 from Entertainment.
            Assert.Equal([("Shopping", 75m), ("Entertainment", 25m)], whatIf.Trims.Select(t => (t.Name, t.Trim)));
            Assert.Equal(0m, whatIf.NotFound);

            // Looking changed nothing; Apply changes the plan from July.
            Assert.Single(await me.Plans.VersionsAsync());
            var (applied, _) = await me.Savings.ApplyWhatIfAsync(100, June);
            Assert.True(applied.Succeeded, applied.Message);

            var versions = await me.Plans.VersionsAsync();
            var shopping = await me.CategoryAsync("Shopping");
            Assert.Equal(150m, PlanMath.CycleOf(versions, June).Plan!.Lines.Single(l => l.CategoryId == shopping).Value);
            Assert.Equal(75m, PlanMath.CycleOf(versions, D("2026-07-10")).Plan!.Lines.Single(l => l.CategoryId == shopping).Value);
        }

        // ---------- Helpers ----------

        private static async Task FourLinesAsync(Person me)
        {
            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 2000 }],
                Lines =
                [
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Food and Groceries"), Value = 100 },
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Transport and Fuel"), Value = 100 },
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Shopping"), Value = 100 },
                    new PlanLineRequest { CategoryId = await me.CategoryAsync("Entertainment"), Value = 100 }
                ]
            }, June);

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

        private static async Task SpendAsync(Person me, int account, decimal amount, string date, string category, TransactionIntent? intent = null)
        {
            var result = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense,
                Amount = amount,
                AccountId = account,
                Date = D(date),
                Description = category,
                CategoryId = await me.CategoryAsync(category),
                Intent = intent
            });

            Assert.True(result.Succeeded, result.Error);
        }
    }
}
