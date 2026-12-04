using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// Phase 3's rules with fixed inputs and no database: stretch and over
    /// with their saving cost, giving sub-lines, moves between lines for
    /// one cycle, the offers to move, and standing arrangements inside and
    /// outside across frequencies.
    /// </summary>
    public class AllowanceMathTests
    {
        private static readonly RateBook NoRates = new([]);

        private const int Groceries = 1, Rent = 2, Church = 3, FamilyHelp = 4, Fuel = 5, Snacks = 6;

        private static readonly DateOnly Start = new(2026, 11, 1), End = new(2026, 11, 30);

        // ---------- Stretch, over and the saving cost ----------

        [Fact]
        public void A_stretch_shows_as_stretch_and_costs_exactly_what_it_takes_from_saving()
        {
            // Appendix C: family support planned at 100 may stretch to 160.
            var plan = WorkedExample();

            var within = Evaluate(plan, "2026-12-01", Spent(1, "2026-11-05", 100, FamilyHelp));
            var stretched = Evaluate(plan, "2026-12-01", Spent(1, "2026-11-05", 160, FamilyHelp));
            var line = stretched.Lines.Single(l => l.CategoryId == FamilyHelp);

            Assert.Equal(PlanLineStatus.Stretch, line.Status);
            Assert.Equal("Stretch", Plans.Badge(line.Status, line.ProjectedStatus));
            Assert.DoesNotContain("overspent", line.Hint, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(160m, line.Ceiling);

            // The cost is the amount by which it lowers the cycle's saving.
            Assert.NotNull(line.Cost);
            Assert.Equal(60m, line.Cost!.Amount);
            Assert.False(line.Cost.IsEstimate);
            Assert.Equal(within.Saving.Projected!.Value - stretched.Saving.Projected!.Value, line.Cost.Amount);
            Assert.Null(within.Lines.Single(l => l.CategoryId == FamilyHelp).Cost);
            Assert.Contains(stretched.Reasons, r => r.Contains("$60.00 above plan, within its ceiling") && r.Contains("saving by $60.00"));
        }

        [Fact]
        public void Above_the_ceiling_is_over_and_shows_its_cost_too()
        {
            var plan = WorkedExample();

            var month = Evaluate(plan, "2026-12-01", Spent(1, "2026-11-05", 200, FamilyHelp));
            var line = month.Lines.Single(l => l.CategoryId == FamilyHelp);

            Assert.Equal(PlanLineStatus.Over, line.Status);
            Assert.Equal(100m, line.Cost!.Amount);
            Assert.Equal("This lowered the cycle's saving by $100.00.", line.Cost.Text);
        }

        [Fact]
        public void Mid_cycle_the_cost_follows_the_pace_and_says_it_is_an_estimate()
        {
            var plan = PlanWith([Income(1, 1000)], Line(Groceries, value: 100));

            // Day 15 of 30: 80 spent heads for 160.
            var month = Evaluate(plan, "2026-11-15", Spent(1, "2026-11-02", 80, Groceries));
            var line = month.Lines.Single();

            Assert.Equal(PlanLineStatus.OnTrack, line.Status);
            Assert.Equal(PlanLineStatus.Over, line.ProjectedStatus);
            Assert.Equal(60m, line.Cost!.Amount);
            Assert.True(line.Cost.IsEstimate);
            Assert.Contains("(an estimate)", line.Cost.Text);
        }

        [Fact]
        public void A_line_within_its_plan_costs_nothing()
        {
            var plan = PlanWith([Income(1, 1000)], Line(Groceries, value: 100), Line(Rent, value: 300, behaviour: PlanLineBehaviour.Fixed));

            var month = Evaluate(plan, "2026-11-20", Spent(1, "2026-11-02", 20, Groceries), Spent(2, "2026-11-01", 300, Rent));

            Assert.All(month.Lines, l => Assert.Null(l.Cost));
        }

        // ---------- Giving sub-lines ----------

        [Fact]
        public void Sub_lines_add_up_to_their_parent_and_only_the_parent_counts_in_saving()
        {
            const int relative = 7;
            var giving = Line(name: "Giving", mode: PlanLineMode.PercentOfIncome, value: 10);
            var church = Line(Church, value: 100, parent: giving, name: "Church");
            var relatives = Line(value: 50, parent: giving, payee: relative, name: "Relatives");
            var plan = PlanWith([Income(1, 1500)], giving, church, relatives, Line(FamilyHelp, value: 100));

            var month = Evaluate(plan, "2026-11-20",
                Spent(1, "2026-11-02", 40, Church),
                Spent(2, "2026-11-03", 30, FamilyHelp, payee: relative),   // to the relative: their sub-line, whatever the category
                Spent(3, "2026-11-04", 25, FamilyHelp));

            var parent = month.Lines.Single(l => l.Name == "Giving");
            Assert.Equal(150m, parent.Planned);
            Assert.Equal(70m, parent.Spent);
            Assert.Equal(parent.SubLines!.Sum(s => s.Spent), parent.Spent);
            Assert.Equal(40m, parent.SubLines!.Single(s => s.Name == "Church").Spent);
            Assert.Equal(30m, parent.SubLines!.Single(s => s.Name == "Relatives").Spent);
            Assert.Equal(25m, month.Lines.Single(l => l.CategoryId == FamilyHelp).Spent);

            // Two main lines only: the sub-lines are not lines of their own.
            Assert.Equal(2, month.Lines.Count);
            Assert.Equal(1500m - 150m - 100m, month.Saving.Planned);
            Assert.Equal(month.Spent, month.Lines.Sum(l => l.Spent) + (month.NotInPlan?.Spent ?? 0));
        }

        // ---------- Moves between lines ----------

        [Fact]
        public void A_move_changes_only_its_own_cycle_and_the_plan_stays_as_it_was()
        {
            var groceries = Line(Groceries, value: 300);
            var fuel = Line(Fuel, value: 100);
            var plan = PlanWith([Income(1, 1000)], groceries, fuel);
            var moves = new List<PlanAdjustment>
            {
                new() { Id = 1, PlanId = plan.Id, CycleStart = Start, FromLineId = fuel.Id, ToLineId = groceries.Id, Amount = 50 },
                new() { Id = 2, PlanId = plan.Id, CycleStart = Start.AddMonths(1), FromLineId = fuel.Id, ToLineId = groceries.Id, Amount = 70 }
            };

            var month = Evaluate(plan, "2026-11-20", moves);
            var row = month.Lines.Single(l => l.LineId == groceries.Id);

            Assert.Equal(300m, row.Planned);
            Assert.Equal(350m, row.Amount);
            Assert.Equal(50m, row.Moved);
            Assert.Equal("+$50.00 moved from Category 5", row.MovedNote);
            Assert.Equal(50m, month.Lines.Single(l => l.LineId == fuel.Id).Amount);
            Assert.Equal(600m, month.Saving.Planned);
            Assert.Equal(0m, month.Saving.Moved);
            Assert.Single(month.Moves!);

            // The next cycle has its own move only; the cycle after has none.
            var next = PlanMath.Evaluate(new PlanCycle(Start.AddMonths(1), End.AddMonths(1).AddDays(1), plan), true, new DateOnly(2026, 12, 2), [], NoRates,
                new Dictionary<string, decimal>(), Currency.USD, null, moves).Month;
            Assert.Equal(370m, next.Lines.Single(l => l.LineId == groceries.Id).Amount);

            var later = PlanMath.Evaluate(new PlanCycle(Start.AddMonths(2), End.AddMonths(2), plan), true, new DateOnly(2027, 1, 2), [], NoRates,
                new Dictionary<string, decimal>(), Currency.USD, null, moves).Month;
            Assert.Equal(300m, later.Lines.Single(l => l.LineId == groceries.Id).Amount);
        }

        [Fact]
        public void A_move_from_saving_lowers_this_cycles_saving_and_the_verdict_measures_against_it()
        {
            var groceries = Line(Groceries, value: 300);
            var plan = PlanWith([Income(1, 1000)], groceries);
            var moves = new List<PlanAdjustment> { new() { Id = 1, PlanId = plan.Id, CycleStart = Start, ToLineId = groceries.Id, Amount = 50 } };

            var month = Evaluate(plan, "2026-12-01", moves, Received(1, "2026-11-01", 1000), Spent(2, "2026-11-03", 350, Groceries));

            Assert.Equal(700m, month.Saving.Planned);
            Assert.Equal(-50m, month.Saving.Moved);
            Assert.Equal(650m, month.Saving.Projected);
            Assert.Equal(PlanLineStatus.OnTrack, month.Lines.Single().Status);
            Assert.Equal(PlanVerdict.OnTrack, month.Verdict);
            Assert.Equal("+$50.00 moved from saving", month.Lines.Single().MovedNote);
        }

        [Fact]
        public void A_line_heading_over_is_offered_money_from_a_line_heading_under()
        {
            var groceries = Line(Groceries, value: 120);
            var fuel = Line(Fuel, value: 80);
            var plan = PlanWith([Income(1, 1500)], groceries, fuel, Line(Rent, value: 250, behaviour: PlanLineBehaviour.Fixed));

            // Appendix C: on day 10 of 30, 50 of groceries heads for 150; fuel has barely started.
            var month = Evaluate(plan, "2026-11-10", Spent(1, "2026-11-04", 50, Groceries), Spent(2, "2026-11-05", 5, Fuel));

            var offer = Assert.Single(month.Suggestions!);
            Assert.Equal(fuel.Id, offer.FromLineId);
            Assert.Equal(groceries.Id, offer.ToLineId);
            Assert.Equal(30m, offer.Amount);
            Assert.False(offer.LowersSaving);
            Assert.Equal("Want to move $30.00 of the unused Category 5 to Category 1?", offer.Text);
        }

        [Fact]
        public void With_no_line_to_spare_an_over_line_is_offered_saving_with_its_impact()
        {
            var groceries = Line(Groceries, value: 100);
            var plan = PlanWith([Income(1, 1000)], groceries, Line(Rent, value: 500, behaviour: PlanLineBehaviour.Fixed));

            var month = Evaluate(plan, "2026-11-20", Spent(1, "2026-11-04", 130, Groceries), Spent(2, "2026-11-01", 500, Rent));

            var offer = month.Suggestions!.Single();
            Assert.Null(offer.FromLineId);
            Assert.True(offer.LowersSaving);
            Assert.Equal(400m - offer.Amount, offer.SavingAfter);
            Assert.Contains("planned saving would go to", offer.Text);

            // Ended cycles are not offered anything.
            Assert.Empty(Evaluate(plan, "2026-12-01", Spent(1, "2026-11-04", 130, Groceries)).Suggestions!);
        }

        // ---------- Standing arrangements ----------

        [Fact]
        public void Monthly_arrangements_count_inside_until_the_agreed_amount_then_outside_and_start_again_each_cycle()
        {
            var splits = ArrangementMath.Split(ArrangementFrequency.Monthly, 100,
            [
                Pay(1, "2026-11-02", 60),
                Pay(2, "2026-11-20", 70),
                Pay(3, "2026-12-01", 90)
            ], []);

            Assert.Equal((60m, 0m), (splits[0].Inside, splits[0].Outside));
            Assert.Equal((40m, 30m), (splits[1].Inside, splits[1].Outside));
            Assert.Equal((90m, 0m), (splits[2].Inside, splits[2].Outside));
        }

        [Fact]
        public void Monthly_follows_the_payday_of_the_plan()
        {
            var versions = new List<Plan> { new() { Id = 1, EffectiveFrom = new DateOnly(2026, 1, 25), PayDay = 25 } };

            var splits = ArrangementMath.Split(ArrangementFrequency.Monthly, 100,
                [Pay(1, "2026-11-24", 100), Pay(2, "2026-11-25", 100), Pay(3, "2026-12-20", 50)], versions);

            Assert.Equal(0m, splits[0].Outside);
            Assert.Equal(0m, splits[1].Outside);        // a new cycle began on the 25th
            Assert.Equal(50m, splits[2].Outside);       // the same cycle as the 25th
            Assert.Equal(new DateOnly(2026, 11, 25), splits[2].PeriodStart);
        }

        [Fact]
        public void A_term_is_a_third_of_the_year()
        {
            var splits = ArrangementMath.Split(ArrangementFrequency.PerTerm, 300,
                [Pay(1, "2026-01-10", 200), Pay(2, "2026-03-15", 150), Pay(3, "2026-05-02", 100), Pay(4, "2026-12-31", 400)], []);

            Assert.Equal((200m, 0m), (splits[0].Inside, splits[0].Outside));
            Assert.Equal((100m, 50m), (splits[1].Inside, splits[1].Outside));
            Assert.Equal((100m, 0m), (splits[2].Inside, splits[2].Outside));
            Assert.Equal((300m, 100m), (splits[3].Inside, splits[3].Outside));
            Assert.Equal(new DateOnly(2026, 9, 1), splits[3].PeriodStart);
            Assert.Equal((new DateOnly(2026, 5, 1), new DateOnly(2026, 8, 31)), Arrangements.Term(new DateOnly(2026, 8, 31)));
        }

        [Fact]
        public void Yearly_runs_over_the_calendar_year()
        {
            var splits = ArrangementMath.Split(ArrangementFrequency.Yearly, 1000,
                [Pay(1, "2026-02-01", 600), Pay(2, "2026-11-01", 600), Pay(3, "2027-01-03", 600)], []);

            Assert.Equal(200m, splits[1].Outside);
            Assert.Equal(0m, splits[2].Outside);
        }

        [Fact]
        public void Case_by_case_each_request_may_go_up_to_the_agreed_amount()
        {
            var splits = ArrangementMath.Split(ArrangementFrequency.CaseByCase, 50,
                [Pay(1, "2026-11-01", 30), Pay(2, "2026-11-02", 80), Pay(3, "2026-11-03", 50)], []);

            Assert.Equal((30m, 0m), (splits[0].Inside, splits[0].Outside));
            Assert.Equal((50m, 30m), (splits[1].Inside, splits[1].Outside));
            Assert.Equal((50m, 0m), (splits[2].Inside, splits[2].Outside));

            var window = new ArrangementWindow(Start, End, "November");
            var summary = ArrangementMath.Summarise(ArrangementFrequency.CaseByCase, 50, window, splits);
            Assert.Equal(160m, summary.Paid);
            Assert.Equal(30m, summary.Outside);
            Assert.Equal(50m, summary.Left);
        }

        [Fact]
        public void A_payment_marked_outside_counts_outside_in_full_and_uses_none_of_the_agreed_amount()
        {
            var splits = ArrangementMath.Split(ArrangementFrequency.Monthly, 100,
                [Pay(1, "2026-11-02", 40, outside: true), Pay(2, "2026-11-03", 100)], []);

            Assert.Equal((0m, 40m), (splits[0].Inside, splits[0].Outside));
            Assert.Equal((100m, 0m), (splits[1].Inside, splits[1].Outside));

            var summary = ArrangementMath.Summarise(ArrangementFrequency.Monthly, 100, ArrangementMath.Period(ArrangementFrequency.Monthly, Start, []), splits);
            Assert.Equal(140m, summary.Paid);
            Assert.Equal(100m, summary.Inside);
            Assert.Equal(40m, summary.Outside);
            Assert.Equal(0m, summary.Left);
            Assert.Equal("$140.00 paid of $100.00 agreed this cycle · $40.00 outside the arrangement",
                ArrangementMath.Text(ArrangementFrequency.Monthly, Currency.USD, summary));
        }

        [Fact]
        public void A_split_in_another_currency_shares_the_whole_with_nothing_lost_to_rounding()
        {
            var split = new ArrangementSplit(1, Start, 30, 10, 20, Start);

            var (inside, outside) = ArrangementMath.Share(split, 100m);

            Assert.Equal(33.33m, inside);
            Assert.Equal(100m, inside + outside);
        }

        // ---------- Helpers ----------

        private static ArrangementPayment Pay(int id, string date, decimal amount, bool outside = false) =>
            new(id, DateOnly.Parse(date), amount, outside);

        private static PlanMonthResponse Evaluate(Plan plan, string today, params PlanEntry[] entries) =>
            Evaluate(plan, today, null, entries);

        private static PlanMonthResponse Evaluate(Plan plan, string today, List<PlanAdjustment>? moves, params PlanEntry[] entries) =>
            PlanMath.Evaluate(new PlanCycle(Start, End, plan), true, DateOnly.Parse(today), entries, NoRates,
                new Dictionary<string, decimal>(), Currency.USD, null, moves).Month;

        private static Plan WorkedExample() =>
            PlanWith([Income(1, 1500)],
                Line(Church, PlanLineMode.PercentOfIncome, 10, name: "Giving"),
                Line(Rent, value: 250, behaviour: PlanLineBehaviour.Fixed),
                Line(Groceries, value: 120),
                Line(Fuel, value: 80),
                Line(FamilyHelp, value: 100, ceiling: 160, behaviour: PlanLineBehaviour.Lumpy));

        private static Plan PlanWith(PlanIncome[] incomes, params PlanLine[] lines)
        {
            var plan = new Plan { Id = 1, Name = "Test", PayDay = 1, Currency = Currency.USD, EffectiveFrom = new DateOnly(2026, 1, 1) };
            plan.Incomes.AddRange(incomes);

            for (var i = 0; i < lines.Length; i++)
                lines[i].SortOrder = i;

            plan.Lines.AddRange(lines);
            return plan;
        }

        private static PlanIncome Income(int payer, decimal amount) => new()
        {
            Id = payer * 100,
            CounterpartyId = payer,
            Source = new Counterparty { Id = payer, Name = $"Payer {payer}" },
            ExpectedAmount = amount,
            Currency = Currency.USD,
            Frequency = IncomeFrequency.Monthly,
            IsGuaranteed = true
        };

        private static int _lineIds = 1000;

        private static PlanLine Line(
            int? category = null,
            PlanLineMode mode = PlanLineMode.Fixed,
            decimal value = 0,
            PlanLineBehaviour behaviour = PlanLineBehaviour.Variable,
            decimal? ceiling = null,
            string? name = null,
            PlanLine? parent = null,
            int? payee = null) => new()
        {
            Id = Interlocked.Increment(ref _lineIds),
            Name = name,
            CategoryId = category,
            Category = category == null ? null : new Category { Id = category.Value, Name = $"Category {category}", Icon = "tag" },
            Mode = mode,
            Value = value,
            Behaviour = behaviour,
            Ceiling = ceiling,
            Parent = parent,
            ParentId = parent?.Id,
            CounterpartyId = payee,
            Counterparty = payee == null ? null : new Counterparty { Id = payee.Value, Name = $"Payee {payee}" }
        };

        private static PlanEntry Spent(int id, string date, decimal amount, int? category, int? payee = null) =>
            new(id, DateOnly.Parse(date), TransactionType.Expense, amount, Currency.USD, null, null, "Spent", category, null, null, payee);

        private static PlanEntry Received(int id, string date, decimal amount) =>
            new(id, DateOnly.Parse(date), TransactionType.Income, amount, Currency.USD, null, null, "Received", null, null, null, 1);
    }
}
