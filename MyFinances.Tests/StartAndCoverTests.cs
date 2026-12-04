using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    /// <summary>
    /// The rest of Phase 4 against a real ledger: the starting position
    /// (balances on a date, already saved, earmarks that never pass the
    /// balance, investments, people), the ledger start date, what covered
    /// an overspend (a goal, another line, the next cycle, or nothing),
    /// putting money back, the honest verdict, months of cover, the watch
    /// list's data, and money coming in of every kind.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class StartAndCoverTests(TestDatabase database)
    {
        private static readonly DateOnly Today = new(2026, 6, 15);

        private static DateOnly D(string date) => DateOnly.Parse(date);

        // ---------- Starting position ----------

        [Fact]
        public async Task Earmarks_never_come_to_more_than_the_accounts_balance()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000);
            var savings = await AccountOfAsync(me, "Savings", AccountType.Savings, 1000);
            var fund = await GoalAsync(me, "Emergency fund", 3000, GoalKind.Emergency);
            var car = await GoalAsync(me, "Car", 2000);

            // 6,000 and 4,000 in the plan's example; here 600 and 400 of a 1,000 balance.
            var saved = await me.Start.SaveAsync(new StartingPositionRequest
            {
                AsOf = Today,
                Goals =
                [
                    new StartGoalRequest { GoalId = fund, AlreadySaved = 600, AccountId = savings },
                    new StartGoalRequest { GoalId = car, AlreadySaved = 400, AccountId = savings }
                ]
            }, Today);
            Assert.True(saved.Succeeded, saved.Message);

            var marks = (await me.Start.GetAsync(Today)).Earmarks.Single(e => e.AccountId == savings);
            Assert.Equal(1000m, marks.Earmarked);
            Assert.Equal(0m, marks.NotSetAside);
            Assert.Equal(0m, marks.OverBy);
            Assert.Equal([fund, car], marks.Goals.Select(g => g.GoalId));

            // One more than the balance is refused, and nothing in that request is kept.
            var tooMuch = await me.Start.SaveAsync(new StartingPositionRequest
            {
                LedgerStart = D("2026-03-01"),
                Goals = [new StartGoalRequest { GoalId = car, AlreadySaved = 401, AccountId = savings }]
            }, Today);
            Assert.False(tooMuch.Succeeded);
            Assert.Contains("$400.00 not set aside", tooMuch.Message);
            Assert.Equal(400m, await me.Goals.SavedAsync(car));
            Assert.Null((await me.Db.UserSettings.AsNoTracking().SingleAsync()).LedgerStartDate);

            // Earmarking by a contribution is held to the same rule; moving money in makes room.
            var earmark = await me.Goals.ContributeAsync(fund, new ContributionFormViewModel { Date = Today, Amount = 1 });
            Assert.False(earmark.Succeeded);
            var moved = await me.Goals.ContributeAsync(fund, new ContributionFormViewModel { Date = Today, Amount = 200, OtherAccountId = bank });
            Assert.True(moved.Succeeded, moved.Message);

            // Linking a goal with money to an account that cannot hold it is refused too.
            var holiday = await GoalAsync(me, "Holiday", 500);
            await me.Goals.ContributeAsync(holiday, new ContributionFormViewModel { Date = Today, Amount = 50 });
            var relink = await me.Goals.SaveAsync(holiday, await FormAsync(me, holiday, f => f.AccountId = savings));
            Assert.False(relink.Succeeded);

            // Spending straight from the account shows the goals past the balance, and never blocks the entry.
            await me.RecordAsync(TransactionType.Expense, 300, savings, "2026-06-14", "Food and Groceries");
            marks = (await me.Savings.SummaryAsync(Today)).Earmarks!.Single(e => e.AccountId == savings);
            Assert.Equal(900m, marks.Balance);
            Assert.Equal(1200m, marks.Earmarked);
            Assert.Equal(300m, marks.OverBy);
            Assert.Contains("more than the balance", marks.Text);

            // Already saved counts in saved so far once: inside the savings account.
            var parts = (await me.Savings.SummaryAsync(Today)).SavedSoFar.Parts.ToDictionary(p => p.Kind);
            Assert.Equal(900m, parts[Savings.SavingsPart].Amount);
            Assert.Equal(50m, parts[Savings.GoalsPart].Amount);
        }

        [Fact]
        public async Task The_starting_position_sets_balances_on_a_date_goals_investments_and_people()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0, "2026-01-01");
            await me.RecordAsync(TransactionType.Expense, 100, bank, "2026-05-20", "Food and Groceries");
            await me.RecordAsync(TransactionType.Expense, 40, bank, "2026-06-10", "Food and Groceries");
            var fund = await GoalAsync(me, "Emergency fund", 3000, GoalKind.Emergency);
            var shares = new Holding { Name = "Shares", Kind = HoldingKind.Asset, Category = HoldingCategory.Investment, Currency = Currency.USD, Valuations = [new HoldingValuation { Date = D("2026-01-01"), Value = 300 }] };
            me.Db.Holdings.Add(shares);
            await me.Db.SaveChangesAsync();

            var result = await me.Start.SaveAsync(new StartingPositionRequest
            {
                AsOf = D("2026-06-01"),
                LedgerStart = D("2026-06-01"),
                Accounts = [new StartBalanceRequest { AccountId = bank, Balance = 2500 }],
                Goals = [new StartGoalRequest { GoalId = fund, AlreadySaved = 1000 }],
                Investments =
                [
                    new StartInvestmentRequest { HoldingId = shares.Id, Value = 350, AmountPutIn = 250 },
                    new StartInvestmentRequest { Name = "Unit trust", Value = 800, AmountPutIn = 700 }
                ],
                People = [new StartPersonRequest { Direction = DebtDirection.OwedToMe, Person = "Tendai", Amount = 50, Date = D("2026-05-01") }]
            }, Today);
            Assert.True(result.Succeeded, result.Message);

            // The balance on the date is what was given; entries already recorded before it are kept and taken into account.
            var position = await me.Start.GetAsync(Today, D("2026-06-01"));
            Assert.Equal(D("2026-06-01"), position.LedgerStart);
            Assert.Equal(2500m, position.Accounts.Single(a => a.Id == bank).Balance);
            Assert.Equal(2460m, await me.BalanceAsync(bank));
            Assert.Equal(D("2026-01-01"), position.Accounts.Single(a => a.Id == bank).OpeningDate);

            // Already saved is one opening contribution, changed in place and taken away with 0.
            var goal = position.Goals.Single(g => g.Id == fund);
            Assert.Equal(1000m, goal.AlreadySaved);
            Assert.Equal(1000m, goal.Saved);
            Assert.True((await me.Db.GoalContributions.SingleAsync(c => c.GoalId == fund)).IsOpening);
            Assert.True((await me.Start.SaveAsync(new StartingPositionRequest { Goals = [new StartGoalRequest { GoalId = fund, AlreadySaved = 1200 }] }, Today)).Succeeded);
            Assert.Equal(1200m, await me.Goals.SavedAsync(fund));
            Assert.Equal(1, await me.Db.GoalContributions.CountAsync(c => c.GoalId == fund));

            // Investments: a new value and the amount put in; a new one is added.
            var investments = position.Investments.ToDictionary(i => i.Name);
            Assert.Equal(350m, investments["Shares"].Value);
            Assert.Equal(250m, investments["Shares"].AmountPutIn);
            Assert.Equal(800m, investments["Unit trust"].Value);
            Assert.Equal(700m, investments["Unit trust"].AmountPutIn);

            // Who owes whom: a debt, with nothing written to the ledger.
            var person = position.People.Single();
            Assert.Equal("Tendai", person.Person);
            Assert.Equal(DebtDirection.OwedToMe, person.Direction);
            Assert.Equal(50m, person.Outstanding);
            Assert.Equal(DebtType.Informal, (await me.Db.Debts.SingleAsync()).Type);
            Assert.Equal(2, await me.Db.Transactions.CountAsync());

            // A date in the future is refused; clearing the start date works.
            Assert.False((await me.Start.SaveAsync(new StartingPositionRequest { AsOf = Today.AddDays(1) }, Today)).Succeeded);
            Assert.True((await me.Start.SaveAsync(new StartingPositionRequest { ClearLedgerStart = true }, Today)).Succeeded);
            Assert.Null((await me.Start.GetAsync(Today)).LedgerStart);
        }

        [Fact]
        public async Task The_ledger_start_date_leaves_older_months_out_of_the_rate_the_totals_and_the_pace()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0, "2026-01-01");

            // Saved nothing in February and March (half-recorded months), then 400 and 500.
            foreach (var (month, spent) in new[] { ("02", 1000m), ("03", 1000m), ("04", 600m), ("05", 500m) })
            {
                await IncomeAsync(me, bank, 1000, $"2026-{month}-01");
                await me.RecordAsync(TransactionType.Expense, spent, bank, $"2026-{month}-10", "Food and Groceries");
            }

            await PlanAsync(me, 1000, new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400 });
            var goal = await GoalAsync(me, "Goal A", 1800);

            var before = await me.Savings.SummaryAsync(Today);
            Assert.Equal(300m, before.Pace);                        // (0 + 400 + 500) ÷ 3
            Assert.Equal(900m, before.SavedThisYear);
            Assert.Equal(22.5m, before.RateThisYear);                // 900 of 4,000
            Assert.Contains(before.Trend, c => c.Start == D("2026-02-01"));

            await me.Start.SaveAsync(new StartingPositionRequest { LedgerStart = D("2026-04-01") }, Today);

            var after = await me.Savings.SummaryAsync(Today);
            Assert.Equal(D("2026-04-01"), after.LedgerStart);
            Assert.Equal(450m, after.Pace);                         // (400 + 500) ÷ 2
            Assert.Equal(2, after.PaceCycles);
            Assert.Equal(900m, after.SavedThisYear);
            Assert.Equal(45.0m, after.RateThisYear);                 // 900 of 2,000
            Assert.All(after.Trend, c => Assert.True(c.End >= D("2026-04-01")));

            // The goal's pace date follows: 1,800 at 450 a month is 4 months, not 6.
            Assert.Equal(6.0m, before.Goals.Single(g => g.Id == goal).Timeline!.PaceMonths);
            Assert.Equal(4.0m, after.Goals.Single(g => g.Id == goal).Timeline!.PaceMonths);
        }

        // ---------- What covered an overspend ----------

        [Fact]
        public async Task A_drawdown_from_the_emergency_fund_lowers_it_moves_its_date_and_putting_it_back_restores_it()
        {
            await using var me = await Person.SignUpAsync(database);
            var (bank, food) = await CoverSetupAsync(me);
            var fund = await GoalAsync(me, "Emergency fund", 3000, GoalKind.Emergency);
            await me.Goals.ContributeAsync(fund, new ContributionFormViewModel { Date = D("2026-06-02"), Amount = 500 });

            var spent = await me.RecordAsync(TransactionType.Expense, 380, bank, "2026-06-10", "Food and Groceries");

            // The note after saving offers what can cover the extra 80.
            var effect = (await me.Drawdowns.EffectAsync(spent.Id, null, Today))!;
            var offer = effect.Cover!;
            Assert.Equal(80m, offer.Extra);
            Assert.Equal("Cover the extra $80.00 from:", offer.Text);
            Assert.Equal(fund, offer.Emergency!.GoalId);
            Assert.Equal(80m, offer.Emergency.Covers);
            Assert.Equal(4, offer.Emergency.Days);                  // 80 ÷ 600 × 30.4
            Assert.Contains(offer.Lines, l => l.Name == "Needs");
            Assert.True(offer.CanBorrow);

            var planBefore = (await me.Savings.SummaryAsync(Today)).Goals.Single(g => g.Id == fund).Timeline!;

            var (covered, id) = await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = spent.Id, Choice = CoverChoice.EmergencyFund, Reason = "Visitors" }, Today);
            Assert.True(covered.Succeeded, covered.Message);
            Assert.StartsWith("$80.00 taken from Emergency fund to cover Food and Groceries.", covered.Message);

            // The goal's balance is true, and its date moves out.
            Assert.Equal(420m, await me.Goals.SavedAsync(fund));
            var goal = (await me.Savings.SummaryAsync(Today)).Goals.Single(g => g.Id == fund);
            Assert.True(goal.Timeline!.PlanMonths > planBefore.PlanMonths);
            Assert.True(goal.Timeline.PlanDate > planBefore.PlanDate);
            Assert.Equal(80m, goal.Drawn);

            // The goal lists it, with its date, reason and entry.
            var listed = Assert.Single(await me.Drawdowns.ForGoalAsync(fund));
            Assert.Equal(spent.Id, listed.TransactionId);
            Assert.Equal(D("2026-06-10"), listed.Date);
            Assert.Equal("Visitors", listed.Reason);
            Assert.True(listed.CanRepay);

            // The month view says it plainly and the verdict stays honest.
            var month = await me.Plans.MonthAsync(Today, Today);
            var line = month.Lines.Single(l => l.CategoryId == food);
            Assert.Equal(80m, line.Covered);
            Assert.Equal("Food and Groceries is $80.00 over. Covered from the emergency fund.", line.CoverNote);
            Assert.Equal(PlanVerdict.OnTrack, month.Verdict);
            Assert.Equal("On track, with $80.00 drawn from savings", month.VerdictText);
            Assert.Equal(80m, month.Drawn);
            Assert.Equal(line.CoverNote, month.Reasons[0]);
            Assert.Single(month.Covers!);

            // Nothing is left to cover.
            Assert.Equal(0m, (await me.Drawdowns.OfferAsync(spent.Id, null, Today))!.Extra);

            // Put 80 back: the goal is restored and the flag clears.
            var repaid = await me.Drawdowns.RepayAsync(id!.Value, Today);
            Assert.True(repaid.Succeeded, repaid.Message);
            Assert.Equal(500m, await me.Goals.SavedAsync(fund));
            Assert.Equal(planBefore.PlanMonths, (await me.Savings.SummaryAsync(Today)).Goals.Single(g => g.Id == fund).Timeline!.PlanMonths);
            month = await me.Plans.MonthAsync(Today, Today);
            Assert.Equal("On track", month.VerdictText);
            Assert.False(Assert.Single(await me.Drawdowns.ForGoalAsync(fund)).CanRepay);
            Assert.False((await me.Drawdowns.RepayAsync(id.Value, Today)).Succeeded);

            // Deleting the entry takes its cover with it and the goal keeps its money.
            Assert.True((await me.Ledger.DeleteAsync(spent.Id)).Succeeded);
            Assert.Empty(await me.Db.Drawdowns.ToListAsync());
            Assert.Equal(500m, await me.Goals.SavedAsync(fund));
        }

        [Fact]
        public async Task Borrowing_from_the_next_cycle_lowers_that_cycles_line()
        {
            await using var me = await Person.SignUpAsync(database);
            var (bank, food) = await CoverSetupAsync(me);
            var spent = await me.RecordAsync(TransactionType.Expense, 350, bank, "2026-06-10", "Food and Groceries");

            var (borrowed, id) = await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = spent.Id, Choice = CoverChoice.NextCycle }, Today);
            Assert.True(borrowed.Succeeded, borrowed.Message);

            // This cycle's line has the 50 and is no longer over; saving is unchanged.
            var june = await me.Plans.MonthAsync(Today, Today);
            var line = june.Lines.Single(l => l.CategoryId == food);
            Assert.Equal(350m, line.Amount);
            Assert.Equal(50m, line.Borrowed);
            Assert.Equal(PlanLineStatus.OnTrack, line.Status);
            Assert.Equal(600m, june.Saving.Planned);
            Assert.Contains("Covered from next cycle's plan", line.CoverNote);

            // The next cycle's line shows it: it plans 50 less.
            var july = await me.Plans.MonthAsync(D("2026-07-05"), Today);
            var next = july.Lines.Single(l => l.CategoryId == food);
            Assert.Equal(300m, next.Planned);
            Assert.Equal(250m, next.Amount);
            Assert.Equal(-50m, next.Borrowed);
            Assert.Contains("went to last cycle's Food and Groceries", next.CoverNote);
            Assert.Equal(600m, july.Saving.Planned);

            // Taken back while the cycle runs: both cycles are as planned.
            Assert.True((await me.Drawdowns.UndoAsync(id!.Value, Today)).Succeeded);
            Assert.Equal(300m, (await me.Plans.MonthAsync(D("2026-07-05"), Today)).Lines.Single(l => l.CategoryId == food).Amount);

            // Once the cycle has ended, a borrow stays as it was.
            (_, id) = await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = spent.Id, Choice = CoverChoice.NextCycle, Amount = 20 }, Today);
            Assert.False((await me.Drawdowns.UndoAsync(id!.Value, D("2026-07-02"))).Succeeded);
        }

        [Fact]
        public async Task Another_line_covers_with_a_move_and_leaving_it_over_changes_nothing()
        {
            await using var me = await Person.SignUpAsync(database);
            var (bank, food) = await CoverSetupAsync(me);
            var spent = await me.RecordAsync(TransactionType.Expense, 350, bank, "2026-06-10", "Food and Groceries");

            // Leave it over: nothing is recorded and the month view is the same.
            var before = await me.Plans.MonthAsync(Today, Today);
            var (left, leftId) = await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = spent.Id, Choice = CoverChoice.LeaveOver }, Today);
            Assert.True(left.Succeeded);
            Assert.Null(leftId);
            Assert.Empty(await me.Db.Drawdowns.ToListAsync());
            Assert.Empty(await me.Db.PlanAdjustments.ToListAsync());
            var after = await me.Plans.MonthAsync(Today, Today);
            Assert.Equal(before.Verdict, after.Verdict);
            Assert.Equal(before.Reasons, after.Reasons);
            Assert.Equal(before.Saving, after.Saving);
            Assert.Equal(before.LeftToSpend, after.LeftToSpend);
            Assert.Equal(PlanLineStatus.Over, after.Lines.Single(l => l.CategoryId == food).Status);
            Assert.Equal("At risk", after.VerdictText);
            Assert.Equal(50m, (await me.Drawdowns.OfferAsync(spent.Id, null, Today))!.Extra);

            // Another line with room: a move for this cycle, linked to the entry.
            var offer = (await me.Drawdowns.OfferAsync(spent.Id, null, Today))!;
            var needs = offer.Lines.Single(l => l.Name == "Needs");
            var tooMuch = await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = spent.Id, Choice = CoverChoice.Line, LineId = needs.LineId, Amount = 60 }, Today);
            Assert.False(tooMuch.Result.Succeeded);

            var (moved, id) = await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = spent.Id, Choice = CoverChoice.Line, LineId = needs.LineId }, Today);
            Assert.True(moved.Succeeded, moved.Message);
            var month = await me.Plans.MonthAsync(Today, Today);
            Assert.Equal(350m, month.Lines.Single(l => l.CategoryId == food).Amount);
            Assert.Equal(PlanLineStatus.OnTrack, month.Lines.Single(l => l.CategoryId == food).Status);
            Assert.Equal(50m, month.Lines.Single(l => l.Name == "Needs").Amount);
            Assert.Equal("Food and Groceries is $50.00 over. Covered from Needs.", month.Lines.Single(l => l.CategoryId == food).CoverNote);
            Assert.Equal(DrawdownSource.Line, (await me.Db.Drawdowns.SingleAsync()).Source);
            Assert.NotNull((await me.Db.Drawdowns.SingleAsync()).AdjustmentId);

            // Undo takes the move back too.
            Assert.True((await me.Drawdowns.UndoAsync(id!.Value, Today)).Succeeded);
            Assert.Empty(await me.Db.PlanAdjustments.ToListAsync());
            Assert.Equal(PlanLineStatus.Over, (await me.Plans.MonthAsync(Today, Today)).Lines.Single(l => l.CategoryId == food).Status);
        }

        [Fact]
        public async Task Months_of_cover_and_the_watch_lists_data_follow_the_emergency_fund_and_drawdowns()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var food = await me.CategoryAsync("Food and Groceries");

            // Essentials: food 300 (needs) and household 250, so 550 a month. The plan runs from May.
            await PlanAsync(me, D("2026-05-15"), 1000,
                new PlanLineRequest { CategoryId = food, Value = 300, Behaviour = PlanLineBehaviour.Lumpy },
                new PlanLineRequest { Group = CategoryGroup.Household, Value = 250 },
                new PlanLineRequest { Group = CategoryGroup.Wants, Value = 100 });
            var fund = await GoalAsync(me, "Emergency fund", 3300, GoalKind.Emergency);
            await me.Goals.ContributeAsync(fund, new ContributionFormViewModel { Date = D("2026-05-02"), Amount = 1100 });

            var summary = await me.Savings.SummaryAsync(Today);
            Assert.Equal(550m, summary.Emergency.Essentials);
            Assert.Equal(2.0m, summary.Emergency.MonthsOfCover);
            Assert.Equal(2.0m, summary.Goals.Single(g => g.Id == fund).MonthsOfCover);

            // Drawn in May and June: two cycles in a row, and the cover falls.
            var may = await me.RecordAsync(TransactionType.Expense, 400, bank, "2026-05-10", "Food and Groceries");
            var june = await me.RecordAsync(TransactionType.Expense, 410, bank, "2026-06-10", "Food and Groceries");
            Assert.True((await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = may.Id, Choice = CoverChoice.EmergencyFund }, Today)).Result.Succeeded);
            var offer = (await me.Drawdowns.OfferAsync(june.Id, null, Today))!;
            Assert.Equal(1.6m, offer.Emergency!.MonthsOfCoverAfter);    // (1,000 − 110) ÷ 550
            Assert.True((await me.Drawdowns.CoverAsync(new CoverRequest { TransactionId = june.Id, Choice = CoverChoice.EmergencyFund }, Today)).Result.Succeeded);

            Assert.Equal(1.6m, (await me.Savings.SummaryAsync(Today)).Emergency.MonthsOfCover);   // 890 ÷ 550

            var watch = await me.Drawdowns.WatchAsync(Today);
            Assert.Equal(12, watch.Cycles.Count);
            Assert.Equal(2, watch.CyclesInARow);
            Assert.Equal(210m, watch.DrawnThisYear);
            Assert.Equal(100m, watch.Cycles.Single(c => c.Start == D("2026-05-01")).Amount);
            Assert.Equal(1.6m, watch.MonthsOfCover);
            Assert.Equal(Savings.DefaultCoverMonths, watch.CoverMonths);
        }

        // ---------- Money coming in, for everyone ----------

        [Fact]
        public void Each_frequency_is_counted_as_a_monthly_figure_and_whenever_counts_nothing()
        {
            Assert.Equal(433.33m, Plans.Monthly(100, IncomeFrequency.Weekly));       // 52 ÷ 12
            Assert.Equal(216.67m, Plans.Monthly(100, IncomeFrequency.Fortnightly));  // 26 ÷ 12
            Assert.Equal(100m, Plans.Monthly(100, IncomeFrequency.Monthly));
            Assert.Equal(33.33m, Plans.Monthly(100, IncomeFrequency.Quarterly));
            Assert.Equal(8.33m, Plans.Monthly(100, IncomeFrequency.Yearly));
            Assert.Equal(0m, Plans.Monthly(100, IncomeFrequency.Irregular));

            // The lowest usual amount is what is counted, when it is set and the money can be counted on.
            Assert.Equal(600m, IncomeKinds.Monthly(1000, IncomeFrequency.Monthly, true, 600));
            Assert.Equal(1000m, IncomeKinds.Monthly(1000, IncomeFrequency.Monthly, false, 600));
            Assert.Equal(1300m, IncomeKinds.Monthly(1000, IncomeFrequency.Fortnightly, true, 600));   // 600 × 26 ÷ 12
            Assert.False(IncomeKinds.IsCounted(true, IncomeFrequency.Irregular));

            // How sure comes from the kind; the cycle starts on payday only for a job.
            Assert.False(IncomeKinds.CountOnByDefault(IncomeKind.Casual));
            Assert.False(IncomeKinds.CountOnByDefault(IncomeKind.Support));
            Assert.True(IncomeKinds.CountOnByDefault(IncomeKind.Job));
            Assert.True(IncomeKinds.CountOnByDefault(IncomeKind.Allowance));
            Assert.Equal(25, IncomeKinds.DefaultPayDay([IncomeKind.Job, IncomeKind.Casual], 25));
            Assert.Equal(1, IncomeKinds.DefaultPayDay([IncomeKind.Allowance], 25));
            Assert.Equal(IncomeKind.Job, IncomeKinds.Guess(CounterpartyKind.Employer));

            Assert.Equal("On track, with $50.00 drawn from savings", PlanMath.VerdictText(PlanVerdict.OnTrack, 50, Currency.USD));
            Assert.Equal("At risk", PlanMath.VerdictText(PlanVerdict.AtRisk, 0, Currency.USD));
        }

        [Fact]
        public async Task Only_counted_money_sets_the_plan_and_a_business_is_planned_on_its_lowest_usual_month()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0);

            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                Incomes =
                [
                    new PlanIncomeRequest { Source = "Shop", Kind = IncomeKind.Business, ExpectedAmount = 2000, LowestUsualAmount = 800, IsGuaranteed = true },
                    new PlanIncomeRequest { Source = "Paper round", Kind = IncomeKind.Job, ExpectedAmount = 50, HowOften = IncomeFrequency.Weekly, IsGuaranteed = true },
                    new PlanIncomeRequest { Source = "Gigs", Kind = IncomeKind.Casual, ExpectedAmount = 300, IsGuaranteed = false },
                    new PlanIncomeRequest { Source = "Gran", Kind = IncomeKind.Support, HowOften = IncomeFrequency.Irregular, IsGuaranteed = true }
                ],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 600 }]
            }, Today);
            Assert.True(saved.Result.Succeeded, saved.Result.Message);

            var plan = (await me.Plans.GetAsync(saved.Id!.Value, Today))!;
            var incomes = plan.Incomes.ToDictionary(i => i.Source);

            // 800 (the lean month) + 216.67 (50 × 52 ÷ 12); gigs and Gran are extra.
            Assert.Equal(1016.67m, plan.GuaranteedIncome);
            Assert.Equal(416.67m, plan.PlannedSaving);
            Assert.Equal(800m, incomes["Shop"].Monthly);
            Assert.True(incomes["Shop"].Counted);
            Assert.Equal(IncomeFrequency.Weekly, incomes["Paper round"].HowOften);
            Assert.False(incomes["Gigs"].Counted);
            Assert.False(incomes["Gran"].Counted);
            Assert.False(incomes["Gran"].IsGuaranteed);              // money that comes whenever is never counted on
            Assert.Equal(0m, incomes["Gran"].Monthly);

            // A good month: what comes above the lean month is extra.
            var shop = (await me.Db.Counterparties.SingleAsync(c => c.Name == "Shop")).Id;
            var received = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Income, Amount = 1500, AccountId = bank, Date = D("2026-06-05"), Description = "Draw",
                CategoryId = await me.CategoryAsync("Business Income"), CounterpartyId = shop
            });
            Assert.True(received.Succeeded, received.Error);

            var month = await me.Plans.MonthAsync(Today, Today);
            Assert.Equal(800m, month.Income.Sources.Single(s => s.Source == "Shop").Expected);
            Assert.Equal(700m, month.Income.Extra);

            // The lowest usual amount is at most the usual amount.
            var wrong = await me.Plans.SaveAsync(new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Shop", Kind = IncomeKind.Business, ExpectedAmount = 500, LowestUsualAmount = 800 }]
            }, Today);
            Assert.False(wrong.Result.Succeeded);
        }

        [Fact]
        public async Task The_learner_template_finds_or_adds_its_categories_and_changes_no_plan()
        {
            await using var me = await Person.SignUpAsync(database);

            var template = await me.Plans.LearnerTemplateAsync();
            Assert.Equal(["Data and airtime", "Transport", "Lunch and snacks", "Supplies", "Fun"], template.Lines.Select(l => l.Name));
            Assert.Equal(await me.CategoryAsync("Internet and Mobile Data"), template.Lines[0].CategoryId);
            Assert.Equal(await me.CategoryAsync("Transport and Fuel"), template.Lines[1].CategoryId);
            Assert.Equal(await me.CategoryAsync("Lunch and Snacks"), template.Lines[2].CategoryId);
            Assert.Equal(await me.CategoryAsync("Entertainment"), template.Lines[4].CategoryId);
            Assert.Equal(IncomeKinds.SavingJar, template.SavingJar);
            Assert.Empty(await me.Db.Plans.ToListAsync());

            // Asking again adds nothing more.
            var count = await me.Db.Categories.CountAsync();
            await me.Plans.LearnerTemplateAsync();
            Assert.Equal(count, await me.Db.Categories.CountAsync());
        }

        // ---------- Helpers ----------

        /// <summary>A bank, and a plan of 1,000 in with food 300 (no ceiling, not projected) and needs 100: 600 planned saving.</summary>
        private static async Task<(int Bank, int Food)> CoverSetupAsync(Person me)
        {
            var bank = await me.AccountAsync("Bank", Currency.USD, 5000);
            var food = await me.CategoryAsync("Food and Groceries");

            await PlanAsync(me, 1000,
                new PlanLineRequest { CategoryId = food, Value = 300, Behaviour = PlanLineBehaviour.Lumpy },
                new PlanLineRequest { Group = CategoryGroup.Needs, Value = 100 });

            return (bank, food);
        }

        private static async Task<int> AccountOfAsync(Person me, string name, AccountType type, decimal opening)
        {
            var account = new Account { Name = name, Type = type, Currency = Currency.USD, OpeningBalance = opening, OpeningDate = D("2026-01-01") };
            me.Db.Accounts.Add(account);
            await me.Db.SaveChangesAsync();
            return account.Id;
        }

        private static Task PlanAsync(Person me, decimal income, params PlanLineRequest[] lines) =>
            PlanAsync(me, Today, income, lines);

        private static async Task PlanAsync(Person me, DateOnly from, decimal income, params PlanLineRequest[] lines)
        {
            var saved = await me.Plans.SaveAsync(new PlanRequest
            {
                PayDay = 1,
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = income }],
                Lines = lines.ToList()
            }, from);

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

        private static async Task<int> GoalAsync(Person me, string name, decimal target, GoalKind kind = GoalKind.Standard, int? account = null)
        {
            var form = new GoalFormViewModel { Name = name, TargetAmount = target, Currency = Currency.USD, AccountId = account, Kind = kind };
            var result = await me.Goals.SaveAsync(null, form);
            Assert.True(result.Succeeded, result.Message);

            return form.Id!.Value;
        }

        private static async Task<GoalFormViewModel> FormAsync(Person me, int id, Action<GoalFormViewModel> change)
        {
            var g = await me.Db.SavingsGoals.AsNoTracking().SingleAsync(x => x.Id == id);
            var form = new GoalFormViewModel
            {
                Name = g.Name, TargetAmount = g.TargetAmount, Currency = g.Currency, TargetDate = g.TargetDate, AccountId = g.AccountId,
                Status = g.Status, Icon = g.Icon, Kind = g.Kind, DueDate = g.DueDate, CoverMonths = g.CoverMonths
            };

            change(form);
            return form;
        }
    }
}
