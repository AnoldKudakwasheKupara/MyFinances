using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The plan's rules (section 7 of the improvement plan) with fixed
    /// inputs and no database: the worked example of Appendix C, the
    /// cycle, saving, percent lines, projection, status, matching, left
    /// to spend, rollover and the verdict, edge cases included.
    /// </summary>
    public class PlanMathTests
    {
        private static readonly RateBook NoRates = new([]);

        private const int Groceries = 1, Rent = 2, Church = 3, FamilyHelp = 4, Fuel = 5, Snacks = 6, Airtime = 7;

        // ---------- Cycle ----------

        [Theory]
        [InlineData("2026-12-04", 1, "2026-12-01", "2026-12-31")]
        [InlineData("2026-12-04", 25, "2026-11-25", "2026-12-24")]
        [InlineData("2026-12-25", 25, "2026-12-25", "2027-01-24")]
        [InlineData("2027-03-01", 28, "2027-02-28", "2027-03-27")]
        [InlineData("2027-02-27", 28, "2027-01-28", "2027-02-27")]
        public void A_cycle_runs_from_payday_to_the_day_before_the_next(string date, int payDay, string start, string end)
        {
            var (s, e) = Plans.Cycle(DateOnly.Parse(date), payDay);

            Assert.Equal(DateOnly.Parse(start), s);
            Assert.Equal(DateOnly.Parse(end), e);
        }

        [Fact]
        public void A_new_version_starts_a_cycle_and_the_one_before_stops_the_day_before()
        {
            var first = new Plan { Id = 1, EffectiveFrom = new DateOnly(2026, 10, 1), PayDay = 1 };
            var second = new Plan { Id = 2, EffectiveFrom = new DateOnly(2026, 12, 1), PayDay = 25 };
            var versions = new List<Plan> { first, second };

            // Before any plan: no plan, ending the day before the first.
            var before = PlanMath.CycleOf(versions, new DateOnly(2026, 9, 10));
            Assert.Null(before.Plan);
            Assert.Equal(new DateOnly(2026, 9, 30), before.End);

            Assert.Same(first, PlanMath.CycleOf(versions, new DateOnly(2026, 11, 30)).Plan);

            // The payday moves to the 25th: a short cycle to the 24th, then payday to payday.
            var changeover = PlanMath.CycleOf(versions, new DateOnly(2026, 12, 4));
            Assert.Same(second, changeover.Plan);
            Assert.Equal(new DateOnly(2026, 12, 1), changeover.Start);
            Assert.Equal(new DateOnly(2026, 12, 24), changeover.End);

            var after = PlanMath.CycleOf(versions, new DateOnly(2026, 12, 30));
            Assert.Equal(new DateOnly(2026, 12, 25), after.Start);
            Assert.Equal(new DateOnly(2027, 1, 24), after.End);
        }

        // ---------- Planned saving and percent lines ----------

        [Fact]
        public void The_worked_example_saves_570_from_1500_with_a_ten_percent_giving_line()
        {
            var plan = WorkedExample();
            var month = Evaluate(plan, "2026-11-01", "2026-11-30", today: "2026-11-01");

            Assert.Equal(150m, month.Lines.Single(l => l.Name == "Giving").Planned);
            Assert.Equal(930m, month.Lines.Sum(l => l.Planned));
            Assert.Equal(570m, month.Saving.Planned);
            Assert.Equal(1500m, month.Income.Expected);
        }

        [Fact]
        public void A_percent_line_is_a_share_of_its_own_source_and_extra_income_never_counts()
        {
            var job = Income(1, 1200, guaranteed: true);
            var side = Income(2, 400, guaranteed: false);
            var plan = PlanWith([job, side],
                Line(Church, PlanLineMode.PercentOfIncome, 10, source: side),
                Line(Rent, PlanLineMode.PercentOfIncome, 25));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-01");

            Assert.Equal(40m, month.Lines[0].Planned);   // 10% of the side work
            Assert.Equal(300m, month.Lines[1].Planned);  // 25% of the income counted on (the job only)
            Assert.Equal(1200m, month.Income.Expected);
            Assert.Equal(1200m - 340m, month.Saving.Planned);
        }

        [Fact]
        public void Weekly_income_counts_as_52_weeks_over_12_months()
        {
            Assert.Equal(86.67m, Plans.Monthly(20, Frequency.Weekly));
            Assert.Equal(100m, Plans.Monthly(300, Frequency.Quarterly));
            Assert.Equal(100m, Plans.Monthly(1200, Frequency.Yearly));
        }

        [Fact]
        public void Negative_saving_is_off_plan_and_says_how_short_the_plan_is()
        {
            var plan = PlanWith([Income(1, 500)], Line(Rent, value: 450), Line(Groceries, value: 130));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-02");

            Assert.Equal(-80m, month.Saving.Planned);
            Assert.Equal(PlanVerdict.OffPlan, month.Verdict);
            Assert.Contains("$80.00 short", month.Reasons[0]);
        }

        [Fact]
        public void Zero_saving_is_a_plan_that_spends_everything_and_is_still_on_track()
        {
            var plan = PlanWith([Income(1, 500)], Line(Rent, value: 500, behaviour: PlanLineBehaviour.Fixed));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-02",
                Received(1, "2026-11-01", 500, payer: 1), Spent(2, "2026-11-01", 500, Rent));

            Assert.Equal(0m, month.Saving.Planned);
            Assert.Equal(0m, month.Saving.Projected);
            Assert.Equal(PlanVerdict.OnTrack, month.Verdict);
        }

        [Fact]
        public void With_no_income_counted_on_saving_is_not_known_yet()
        {
            var plan = PlanWith([], Line(Groceries, value: 100));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-02");

            Assert.Null(month.Saving.Planned);
            Assert.Contains(month.Reasons, r => r.Contains("income you can count on"));
            Assert.Equal(PlanVerdict.OnTrack, month.Verdict);
        }

        // ---------- Projection ----------

        [Fact]
        public void A_variable_line_follows_the_pace_after_a_quarter_of_the_cycle()
        {
            // Appendix C: day 10 of 30, 50 spent of 120, so heading for 150.
            var plan = PlanWith([Income(1, 1500)], Line(Groceries, value: 120));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-10", Spent(1, "2026-11-04", 50, Groceries));
            var line = month.Lines.Single();

            Assert.Equal(150m, line.Projected);
            Assert.Equal(PlanLineStatus.OnTrack, line.Status);
            Assert.Equal(PlanLineStatus.Over, line.ProjectedStatus);
            Assert.Equal("Heading over", Plans.Badge(line.Status, line.ProjectedStatus));
            Assert.Equal(PlanVerdict.AtRisk, month.Verdict);
            Assert.Contains("heading 25% above plan", month.Reasons[0]);
        }

        [Fact]
        public void Early_in_the_cycle_a_variable_line_is_not_extrapolated()
        {
            // Day 5 of 30 is under a quarter: 50 spent would be 300 at that pace; the plan's 120 stands.
            var plan = PlanWith([Income(1, 1500)], Line(Groceries, value: 120));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-05", Spent(1, "2026-11-02", 50, Groceries));

            Assert.Equal(120m, month.Lines.Single().Projected);
            Assert.Equal(PlanVerdict.OnTrack, month.Verdict);
        }

        [Fact]
        public void Fixed_lines_project_their_amount_lumpy_lines_are_not_projected_and_past_cycles_are_what_was_spent()
        {
            Assert.Equal(250m, PlanMath.Project(PlanLineBehaviour.Fixed, 250, 0, 0.5m));
            Assert.Equal(260m, PlanMath.Project(PlanLineBehaviour.Fixed, 250, 260, 0.5m));
            Assert.Null(PlanMath.Project(PlanLineBehaviour.Lumpy, 250, 10, 0.5m));
            Assert.Equal(90m, PlanMath.Project(PlanLineBehaviour.Variable, 120, 90, 1));
            Assert.Equal(90m, PlanMath.Project(PlanLineBehaviour.Fixed, 120, 90, 1));
            Assert.Equal(0m, PlanMath.Elapsed(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 10, 31)));
            Assert.Equal(1m, PlanMath.Elapsed(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1)));
        }

        // ---------- Status, ceiling and stretch ----------

        [Theory]
        [InlineData(100, null, PlanLineStatus.OnTrack)]
        [InlineData(100.01, null, PlanLineStatus.Over)]
        [InlineData(130, 160.0, PlanLineStatus.Stretch)]
        [InlineData(160, 160.0, PlanLineStatus.Stretch)]
        [InlineData(160.01, 160.0, PlanLineStatus.Over)]
        [InlineData(110, 90.0, PlanLineStatus.Over)]
        public void Status_is_on_track_to_the_plan_stretch_to_the_ceiling_then_over(double spent, double? ceiling, PlanLineStatus expected)
        {
            Assert.Equal(expected, PlanMath.Status((decimal)spent, 100, ceiling == null ? null : (decimal)ceiling.Value));
        }

        [Fact]
        public void Family_support_at_its_ceiling_is_a_stretch_not_over()
        {
            var plan = WorkedExample();

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-20", Spent(1, "2026-11-05", 160, FamilyHelp));
            var line = month.Lines.Single(l => l.CategoryId == FamilyHelp);

            Assert.Equal(PlanLineStatus.Stretch, line.Status);
            Assert.Equal(60m, line.Over);
            Assert.Equal(0m, line.Left);
            Assert.Equal(PlanVerdict.AtRisk, month.Verdict);
            Assert.Contains(month.Reasons, r => r.Contains("$60.00 above plan, within its ceiling"));
        }

        [Fact]
        public void A_line_over_its_ceiling_with_saving_below_plan_is_off_plan()
        {
            var plan = PlanWith([Income(1, 1000)], Line(Groceries, value: 300, ceiling: 400), Line(Rent, value: 500, behaviour: PlanLineBehaviour.Fixed));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-12-01",
                Received(1, "2026-11-01", 1000, payer: 1),
                Spent(2, "2026-11-05", 450, Groceries),
                Spent(3, "2026-11-06", 500, Rent));

            var groceries = month.Lines[0];
            Assert.Equal(PlanLineStatus.Over, groceries.Status);
            Assert.Equal("$50.00 above its ceiling of $400.00", groceries.Hint);
            Assert.Equal(200m, month.Saving.Planned);
            Assert.Equal(50m, month.Saving.Projected);
            Assert.Equal(PlanVerdict.OffPlan, month.Verdict);
            Assert.Equal("Category 1 is 50% above plan this cycle ($150.00).", month.Reasons[0]);
            Assert.Equal("Saving came to $50.00, not the planned $200.00.", month.Reasons[1]);
        }

        // ---------- Matching spending to lines ----------

        [Fact]
        public void Each_expense_counts_once_on_its_most_specific_line_and_the_rest_is_not_in_the_plan()
        {
            const int partner = 9;
            var plan = PlanWith([Income(1, 1500)],
                Line(Groceries, value: 120),
                Line(group: CategoryGroup.Needs, value: 300),
                Line(member: partner, value: 50),
                Line(member: partner, group: CategoryGroup.Wants, value: 20));

            var entries = new[]
            {
                Spent(1, "2026-11-02", 30, Groceries, CategoryGroup.Needs),                // category line
                Spent(2, "2026-11-03", 40, Fuel, CategoryGroup.Needs),                     // group line: no category line for fuel
                Spent(3, "2026-11-04", 10, Groceries, CategoryGroup.Needs, partner),       // the partner's line beats the category
                Spent(4, "2026-11-05", 7, Snacks, CategoryGroup.Wants, partner),          // the partner's Wants line beats their own line
                Spent(5, "2026-11-06", 15, Airtime, CategoryGroup.Wants),                  // nobody's line, no category or group line
                Spent(6, "2026-11-07", 5, null, null)                                      // uncategorised
            };

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-10", entries);

            Assert.Equal(30m, month.Lines[0].Spent);
            Assert.Equal(40m, month.Lines[1].Spent);
            Assert.Equal(10m, month.Lines[2].Spent);
            Assert.Equal(7m, month.Lines[3].Spent);
            Assert.Equal(20m, month.NotInPlan!.Spent);

            // Everything once: the lines and "Not in the plan" add up to all spending.
            Assert.Equal(entries.Sum(e => e.Amount), month.Lines.Sum(l => l.Spent) + month.NotInPlan.Spent);
            Assert.Equal(month.Spent, month.Lines.Sum(l => l.Spent) + month.NotInPlan.Spent);
            Assert.Contains(month.Reasons, r => r.Contains("$20.00 was spent outside the plan"));
        }

        // ---------- Left to spend, income and saving ----------

        [Fact]
        public void Left_to_spend_never_goes_below_zero_and_adds_extra_income_not_used_outside_the_plan()
        {
            var plan = PlanWith([Income(1, 1000), Income(2, 300, guaranteed: false)],
                Line(Groceries, value: 100), Line(Rent, value: 400, behaviour: PlanLineBehaviour.Fixed));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-15",
                Spent(1, "2026-11-02", 130, Groceries),         // 30 over: left 0, not −30
                Spent(2, "2026-11-03", 400, Rent),
                Spent(3, "2026-11-04", 25, Snacks),             // not in the plan
                Received(4, "2026-11-01", 1050, payer: 1),      // 50 more than expected
                Received(5, "2026-11-10", 120, payer: 2),       // comes and goes
                Received(6, "2026-11-11", 10));                 // no source

            Assert.Equal(0m, month.Lines[0].Left);
            Assert.Equal(0m, month.Lines[1].Left);
            Assert.Equal(180m, month.Income.Extra);              // 50 + 120 + 10
            Assert.Equal(10m, month.Income.NoSource);
            Assert.Equal(0m, month.Income.StillExpected);
            Assert.Equal(1180m, month.Income.Received);
            Assert.Equal(155m, month.LeftToSpend);               // 0 + 0 + (180 − 25)
            Assert.Equal(Money.Round(155m / 16), month.PerDay);   // 16 days left, today included
            Assert.Equal(1180m - 555m, month.Saving.SoFar);
            Assert.Equal(500m, month.Saving.Planned);
        }

        [Fact]
        public void Income_still_expected_is_what_has_not_come_yet_from_sources_counted_on()
        {
            var plan = PlanWith([Income(1, 1000), Income(2, 200)], Line(Rent, value: 400));

            var month = Evaluate(plan, "2026-11-01", "2026-11-30", "2026-11-15", Received(1, "2026-11-01", 600, payer: 1));

            Assert.Equal(1200m, month.Income.Expected);
            Assert.Equal(600m, month.Income.StillExpected);
            Assert.Equal(400m, month.Income.Sources[0].StillExpected);
            Assert.Equal(200m, month.Income.Sources[1].StillExpected);
        }

        // ---------- Rollover ----------

        [Fact]
        public void What_a_rollover_line_left_last_cycle_is_added_to_it()
        {
            var line = Line(Groceries, value: 120, rollover: true);
            var plan = PlanWith([Income(1, 1000)], line);
            var carried = new Dictionary<string, decimal> { [PlanMath.Key(line)] = 30 };

            var month = PlanMath.Evaluate(
                new PlanCycle(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), plan), true, new DateOnly(2026, 11, 20),
                [Spent(1, "2026-11-03", 140, Groceries)], NoRates, carried, Currency.USD, null).Month;

            var row = month.Lines.Single();
            Assert.Equal(120m, row.Planned);
            Assert.Equal(30m, row.Carried);
            Assert.Equal(150m, row.Amount);
            Assert.Equal(PlanLineStatus.OnTrack, row.Status);
            Assert.Equal(10m, row.Left);

            // What was carried was saved last cycle, so it does not lower this cycle's planned saving.
            Assert.Equal(880m, month.Saving.Planned);
        }

        // ---------- Currency ----------

        [Fact]
        public void Spending_in_another_currency_uses_the_rate_of_its_date_and_missing_rates_are_listed()
        {
            var rates = new RateBook(
            [
                new ExchangeRate { FromCurrency = Currency.USD, ToCurrency = Currency.ZAR, Rate = 20, EffectiveDate = new DateOnly(2026, 1, 1) },
                new ExchangeRate { FromCurrency = Currency.USD, ToCurrency = Currency.ZAR, Rate = 25, EffectiveDate = new DateOnly(2026, 11, 10) }
            ]);
            var plan = PlanWith([Income(1, 1000)], Line(Groceries, value: 100));

            var month = PlanMath.Evaluate(
                new PlanCycle(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), plan), true, new DateOnly(2026, 11, 20),
                [
                    Spent(1, "2026-11-05", 200, Groceries, currency: Currency.ZAR),  // at 20: 10.00
                    Spent(2, "2026-11-12", 250, Groceries, currency: Currency.ZAR),  // at 25: 10.00
                    Spent(3, "2026-11-12", 9, Groceries, currency: Currency.GBP)      // no rate: listed
                ],
                rates, new Dictionary<string, decimal>(), Currency.USD, null).Month;

            Assert.Equal(20m, month.Lines.Single().Spent);
            var missing = Assert.Single(month.MissingRates);
            Assert.Equal(3, missing.TransactionId);
            Assert.Equal(Currency.GBP, missing.Currency);
            Assert.Contains(month.Reasons, r => r.Contains("no exchange rate"));
        }

        // ---------- Helpers ----------

        private static PlanMonthResponse Evaluate(Plan plan, string start, string end, string today, params PlanEntry[] entries) =>
            PlanMath.Evaluate(
                new PlanCycle(DateOnly.Parse(start), DateOnly.Parse(end), plan),
                true,
                DateOnly.Parse(today),
                entries,
                NoRates,
                new Dictionary<string, decimal>(),
                Currency.USD,
                null).Month;

        private static Plan WorkedExample()
        {
            // Appendix C: 1,500 take-home; giving 10%; family support 100 with a ceiling of 160.
            var plan = PlanWith([Income(1, 1500)],
                Line(Church, PlanLineMode.PercentOfIncome, 10, name: "Giving"),
                Line(Rent, value: 250, behaviour: PlanLineBehaviour.Fixed),
                Line(Groceries, value: 120),
                Line(10, value: 40, behaviour: PlanLineBehaviour.Fixed),
                Line(Fuel, value: 80),
                Line(11, value: 90),
                Line(12, value: 100, behaviour: PlanLineBehaviour.Lumpy),
                Line(FamilyHelp, value: 100, ceiling: 160));

            return plan;
        }

        private static Plan PlanWith(PlanIncome[] incomes, params PlanLine[] lines)
        {
            var plan = new Plan { Id = 1, Name = "Test", PayDay = 1, Currency = Currency.USD, EffectiveFrom = new DateOnly(2026, 1, 1) };
            plan.Incomes.AddRange(incomes);

            for (var i = 0; i < lines.Length; i++)
                lines[i].SortOrder = i;

            plan.Lines.AddRange(lines);
            return plan;
        }

        private static PlanIncome Income(int payer, decimal amount, bool guaranteed = true) => new()
        {
            Id = payer * 100,
            CounterpartyId = payer,
            Source = new Counterparty { Id = payer, Name = $"Payer {payer}" },
            ExpectedAmount = amount,
            Currency = Currency.USD,
            Frequency = IncomeFrequency.Monthly,
            IsGuaranteed = guaranteed,
            SortOrder = payer
        };

        private static int _lineIds;

        private static PlanLine Line(
            int? category = null,
            PlanLineMode mode = PlanLineMode.Fixed,
            decimal value = 0,
            PlanIncome? source = null,
            CategoryGroup? group = null,
            int? member = null,
            PlanLineBehaviour behaviour = PlanLineBehaviour.Variable,
            decimal? ceiling = null,
            bool rollover = false,
            string? name = null) => new()
        {
            Id = Interlocked.Increment(ref _lineIds),
            Name = name,
            CategoryId = category,
            Category = category == null ? null : new Category { Id = category.Value, Name = $"Category {category}", Icon = "tag" },
            Group = group,
            MemberId = member,
            Mode = mode,
            Value = value,
            PlanIncome = source,
            PlanIncomeId = source?.Id,
            Behaviour = behaviour,
            Ceiling = ceiling,
            Rollover = rollover
        };

        private static PlanEntry Spent(int id, string date, decimal amount, int? category, CategoryGroup? group = null, int? spender = null, Currency currency = Currency.USD) =>
            new(id, DateOnly.Parse(date), TransactionType.Expense, amount, currency, null, null, "Spent", category, group, spender, null);

        private static PlanEntry Received(int id, string date, decimal amount, int? payer = null) =>
            new(id, DateOnly.Parse(date), TransactionType.Income, amount, Currency.USD, null, null, "Received", null, null, null, payer);
    }
}
