using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The savings rules of section 7 with fixed figures, starting from the
    /// worked example of Appendix C: 570 a month of planned saving, Goal A
    /// 3,000 then Goal B 9,000, and a pace of 500.
    /// </summary>
    public class GoalMathTests
    {
        private static readonly DateOnly Today = new(2026, 6, 15);

        private static GoalState Goal(int id, string name, decimal target, decimal saved = 0, GoalStatus status = GoalStatus.Active,
            GoalKind kind = GoalKind.Standard, int? order = null, DateOnly? due = null, decimal? remaining = -1) =>
            new(id, name, "piggy-bank", kind, status, order ?? id, target, saved, Currency.USD, due,
                remaining == -1 ? Math.Max(0, target - saved) : remaining);

        [Fact]
        public void Plan_and_pace_dates_follow_the_order_as_in_the_worked_example()
        {
            var goals = new[] { Goal(1, "Goal A", 3000), Goal(2, "Goal B", 9000) };

            var t = GoalMath.Timelines(goals, 570, 500, 3, 0, Currency.USD, Today);

            // Plan: 3,000 ÷ 570 ≈ 5.3 months; both: 12,000 ÷ 570 ≈ 21.1 months.
            Assert.Equal(5.3m, t[1].PlanMonths);
            Assert.Equal(21.1m, t[2].PlanMonths);

            // Pace: 3,000 ÷ 500 = 6.0; both 12,000 ÷ 500 = 24 months.
            Assert.Equal(6.0m, t[1].PaceMonths);
            Assert.Equal(24.0m, t[2].PaceMonths);

            // Months become days at 30.4 a month, from today.
            Assert.Equal(Today.AddDays((int)Math.Ceiling(5.3m * 30.4m)), t[1].PlanDate);
            Assert.Equal(Today.AddDays((int)Math.Ceiling(24m * 30.4m)), t[2].PaceDate);
            Assert.StartsWith("About ", t[2].PaceText);

            // Labelled as estimates, with what they rest on.
            Assert.StartsWith("Estimates.", t[2].Assumption);
            Assert.Contains("$570.00 a month of planned saving", t[2].Assumption);
            Assert.Contains("average saved over the last 3 cycles", t[2].Assumption);
            Assert.Contains("the 1 goal before it", t[2].Assumption);
        }

        [Fact]
        public void Zero_or_negative_saving_is_not_reachable_at_this_pace()
        {
            var goals = new[] { Goal(1, "Goal A", 3000) };

            var zero = GoalMath.Timelines(goals, 0, -40, 3, 0, Currency.USD, Today)[1];
            Assert.Null(zero.PlanDate);
            Assert.False(zero.PlanReachable);
            Assert.Equal("Not reachable at the planned saving", zero.PlanText);
            Assert.Null(zero.PaceDate);
            Assert.False(zero.PaceReachable);
            Assert.Equal("Not reachable at this pace", zero.PaceText);

            // No whole cycle yet: no pace, said plainly.
            var fresh = GoalMath.Timelines(goals, 570, null, 0, 0, Currency.USD, Today)[1];
            Assert.Equal("Not enough history yet", fresh.PaceText);
            Assert.NotNull(fresh.PlanDate);

            // Sinking funds taking all of the planned saving leave none for goals.
            var taken = GoalMath.Timelines(goals, 570, 600, 3, 570, Currency.USD, Today)[1];
            Assert.False(taken.PlanReachable);
            Assert.Equal(100.0m, taken.PaceMonths);   // 600 − 570 = 30 a month for goals: 3,000 ÷ 30
        }

        [Fact]
        public void Planned_saving_goes_to_the_first_unfunded_unpaused_goal_then_the_next()
        {
            var goals = new[]
            {
                Goal(1, "Funded", 500, saved: 500),
                Goal(2, "Paused", 1000, status: GoalStatus.Paused),
                Goal(3, "Holiday", 1140),
                Goal(4, "School fees", 1200, kind: GoalKind.SinkingFund, due: Today.AddMonths(6)),
                Goal(5, "Car", 2280)
            };

            Assert.Equal("Holiday", GoalMath.First(goals)!.Name);
            Assert.Equal([3, 5], GoalMath.Queue(goals).Select(g => g.Id));

            var t = GoalMath.Timelines(goals, 570, null, 0, 0, Currency.USD, Today);
            Assert.Equal(2.0m, t[3].PlanMonths);
            Assert.Equal(6.0m, t[5].PlanMonths);   // (1,140 + 2,280) ÷ 570
            Assert.Equal("Paused", t[2].PlanText);
            Assert.Equal("Reached", t[1].PlanText);
            Assert.Equal(Today.AddMonths(6), t[4].PlanDate);   // a sinking fund's date is its due date

            // Order decides, not the id.
            var reordered = new[] { Goal(3, "Holiday", 1140, order: 2), Goal(5, "Car", 2280, order: 1) };
            Assert.Equal("Car", GoalMath.First(reordered)!.Name);
            Assert.Equal(6.0m, GoalMath.Timelines(reordered, 570, null, 0, 0, Currency.USD, Today)[3].PlanMonths);
        }

        [Fact]
        public void A_goal_with_no_rate_and_those_after_it_have_no_dates()
        {
            var goals = new[] { Goal(1, "Here", 570), Goal(2, "Abroad", 1000, remaining: null), Goal(3, "Later", 570) };

            var t = GoalMath.Timelines(goals, 570, 570, 3, 0, Currency.USD, Today);

            Assert.Equal(1.0m, t[1].PlanMonths);
            Assert.Null(t[2].PlanDate);
            Assert.Contains("no exchange rate", t[2].Assumption);
            Assert.Null(t[3].PlanMonths);
        }

        [Fact]
        public void Sinking_funds_take_their_set_aside_first()
        {
            var goals = new[] { Goal(1, "Goal A", 3000) };

            // 570 planned, 70 for sinking funds: 500 a month is left for goals.
            var t = GoalMath.Timelines(goals, 570, 570, 3, 70, Currency.USD, Today)[1];

            Assert.Equal(6.0m, t.PlanMonths);
            Assert.Contains("after $70.00 for sinking funds", t.Assumption);
        }

        [Fact]
        public void A_sinking_fund_sets_aside_what_remains_over_the_months_left_and_all_of_it_once_due()
        {
            // 1,200 still to find, due in six months: 200 a month.
            Assert.Equal(200m, GoalMath.SetAside(1200, Today.AddMonths(6), Today));
            Assert.False(GoalMath.PastDue(1200, Today.AddMonths(6), Today));

            // Uneven: rounded to the cent.
            Assert.Equal(333.33m, GoalMath.SetAside(1000, Today.AddMonths(3), Today));

            // Due this month: all of it.
            Assert.Equal(1200m, GoalMath.SetAside(1200, new DateOnly(2026, 6, 30), Today));

            // Past due with money still to find: all of it, and marked so.
            Assert.Equal(450m, GoalMath.SetAside(450, Today.AddDays(-10), Today));
            Assert.True(GoalMath.PastDue(450, Today.AddDays(-10), Today));

            // Nothing left to find: nothing to set aside, and not past due.
            Assert.Equal(0m, GoalMath.SetAside(0, Today.AddDays(-10), Today));
            Assert.False(GoalMath.PastDue(0, Today.AddDays(-10), Today));
        }

        [Fact]
        public void The_emergency_target_is_months_of_cover_times_essential_spending()
        {
            Assert.Equal(1650m, GoalMath.EmergencyTarget(3, 550));
            Assert.Equal(3300m, GoalMath.EmergencyTarget(6, 550));
            Assert.Equal(0m, GoalMath.EmergencyTarget(3, 0));

            Assert.Equal(1.5m, GoalMath.MonthsOfCover(825, 550));
            Assert.Null(GoalMath.MonthsOfCover(825, 0));
        }

        [Fact]
        public void A_cost_in_days_is_the_amount_over_monthly_planned_saving()
        {
            // The worked example: 60 above plan ÷ 570 a month ≈ 0.105 months ≈ 3 days.
            Assert.Equal(3, Savings.DaysOf(60, 570));
            Assert.Equal("This delays Goal A by about 3 days.", Savings.Delay(3, "Goal A"));
            Assert.Equal("That is about 1 day of planned saving.", Savings.Delay(1, null));

            // Any amount above zero is at least a day; nothing to measure by, no days.
            Assert.Equal(1, Savings.DaysOf(0.50m, 570));
            Assert.Null(Savings.DaysOf(60, 0));
            Assert.Null(Savings.DaysOf(60, -100));
            Assert.Null(Savings.DaysOf(60, null));
            Assert.Null(Savings.DaysOf(0, 570));

            // On the month view's cost, with its words.
            var cost = PlanMath.WithDays(new PlanSavingCost(60, false, "This lowers this cycle's saving by $60.00."), 570, "Goal A");
            Assert.Equal(3, cost.Days);
            Assert.Equal("Goal A", cost.Goal);
            Assert.Equal("This lowers this cycle's saving by $60.00. This delays Goal A by about 3 days.", cost.Text);
        }

        [Fact]
        public void The_saving_rate_and_pace()
        {
            Assert.Equal(20.0m, GoalMath.Rate(300, 1500));
            Assert.Equal(-10.0m, GoalMath.Rate(-150, 1500));
            Assert.Null(GoalMath.Rate(300, 0));

            // The pace is the last three whole cycles only.
            Assert.Equal(366.67m, GoalMath.Pace([100, 200, 300, 600]));
            Assert.Equal(150m, GoalMath.Pace([100, 200]));
            Assert.Null(GoalMath.Pace([]));
        }
    }
}
