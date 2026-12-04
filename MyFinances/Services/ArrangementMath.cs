using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>A payment to someone with an arrangement, in the arrangement's currency.</summary>
    public sealed record ArrangementPayment(int Id, DateOnly Date, decimal Amount, bool MarkedOutside);

    /// <summary>One payment split into what the arrangement covers and what it does not, with the period it fell in.</summary>
    public sealed record ArrangementSplit(int Id, DateOnly Date, decimal Amount, decimal Inside, decimal Outside, DateOnly PeriodStart);

    /// <summary>A period of an arrangement: a pay cycle, a term, a year, or (case by case) a cycle to show requests in.</summary>
    public sealed record ArrangementWindow(DateOnly Start, DateOnly End, string Label)
    {
        public bool Contains(DateOnly date) => date >= Start && date <= End;
    }

    /// <summary>
    /// The rules for standing arrangements, from plain inputs with no
    /// database, so the payer's page, the month view, quick add and the
    /// report agree, and the tests can feed them fixed figures.
    ///
    /// - Periods: monthly is the pay cycle (the plan's, so payday 1 is the
    ///   calendar month); per term is a third of the calendar year; yearly
    ///   is the calendar year. Case by case has no period: each payment is
    ///   its own request.
    /// - In each period, payments in date order count inside the
    ///   arrangement until the agreed amount is used; the rest is outside.
    ///   Case by case, each payment counts inside up to the agreed amount.
    /// - A payment marked "outside the usual arrangement" counts outside
    ///   in full and uses none of the agreed amount.
    /// </summary>
    public static class ArrangementMath
    {
        /// <summary>The period holding a date. Plan versions decide the pay cycle; with none, the calendar month.</summary>
        public static ArrangementWindow Period(ArrangementFrequency frequency, DateOnly date, IReadOnlyList<Plan> versions)
        {
            switch (frequency)
            {
                case ArrangementFrequency.PerTerm:
                {
                    var (start, end) = Arrangements.Term(date);
                    return new ArrangementWindow(start, end, Arrangements.TermLabel(start));
                }
                case ArrangementFrequency.Yearly:
                    return new ArrangementWindow(new DateOnly(date.Year, 1, 1), new DateOnly(date.Year, 12, 31), date.Year.ToString());
                default:
                {
                    var cycle = PlanMath.CycleOf(versions, date);
                    return new ArrangementWindow(cycle.Start, cycle.End, Window(cycle.Start, cycle.End));
                }
            }
        }

        /// <summary>Every payment split, oldest first. Payments are taken as they come; their order decides what is inside.</summary>
        public static List<ArrangementSplit> Split(ArrangementFrequency frequency, decimal agreed, IEnumerable<ArrangementPayment> payments, IReadOnlyList<Plan> versions)
        {
            var splits = new List<ArrangementSplit>();
            var used = new Dictionary<DateOnly, decimal>();

            foreach (var p in payments.OrderBy(p => p.Date).ThenBy(p => p.Id))
            {
                var period = Period(frequency, p.Date, versions);

                if (p.MarkedOutside)
                {
                    splits.Add(new ArrangementSplit(p.Id, p.Date, p.Amount, 0, p.Amount, period.Start));
                    continue;
                }

                if (frequency == ArrangementFrequency.CaseByCase)
                {
                    var each = Math.Min(p.Amount, agreed);
                    splits.Add(new ArrangementSplit(p.Id, p.Date, p.Amount, each, p.Amount - each, period.Start));
                    continue;
                }

                var left = Math.Max(0, agreed - used.GetValueOrDefault(period.Start));
                var inside = Math.Min(p.Amount, left);

                used[period.Start] = used.GetValueOrDefault(period.Start) + inside;
                splits.Add(new ArrangementSplit(p.Id, p.Date, p.Amount, inside, p.Amount - inside, period.Start));
            }

            return splits;
        }

        /// <summary>One period in short: what was agreed, paid, inside and outside, and what is left inside it.</summary>
        public static ArrangementPeriodResponse Summarise(ArrangementFrequency frequency, decimal agreed, ArrangementWindow window, IEnumerable<ArrangementSplit> splits, DateOnly? upTo = null)
        {
            var mine = splits.Where(s => window.Contains(s.Date) && (upTo == null || s.Date <= upTo)).ToList();
            var paid = mine.Sum(s => s.Amount);
            var inside = mine.Sum(s => s.Inside);
            var outside = mine.Sum(s => s.Outside);

            // Case by case, each request may go up to the agreed amount; otherwise what is not used yet.
            var left = frequency == ArrangementFrequency.CaseByCase ? agreed : Math.Max(0, agreed - inside);

            return new ArrangementPeriodResponse(window.Start, window.End, window.Label, agreed, paid, inside, outside, left);
        }

        /// <summary>The words under a line on the month view: paid against agreed, and anything outside.</summary>
        public static string Text(ArrangementFrequency frequency, Currency currency, ArrangementPeriodResponse p)
        {
            string M(decimal v) => Money.Format(v, currency);

            var when = frequency switch
            {
                ArrangementFrequency.PerTerm => "this term",
                ArrangementFrequency.Yearly => "this year",
                ArrangementFrequency.CaseByCase => "this cycle",
                _ => "this cycle"
            };

            var head = frequency == ArrangementFrequency.CaseByCase
                ? $"{M(p.Paid)} paid {when}, up to {M(p.Agreed)} a request"
                : $"{M(p.Paid)} paid of {M(p.Agreed)} agreed {when}";

            return p.Outside > 0 ? $"{head} · {M(p.Outside)} outside the arrangement" : head;
        }

        public static string Window(DateOnly from, DateOnly to) =>
            from.Year == to.Year ? $"{from:d MMM} – {to:d MMM yyyy}" : $"{from:d MMM yyyy} – {to:d MMM yyyy}";

        /// <summary>
        /// A payment's split in another currency, for reports: the inside
        /// share of <paramref name="amount"/>, rounded, with the outside the
        /// rest, so the two always add up to the whole.
        /// </summary>
        public static (decimal Inside, decimal Outside) Share(ArrangementSplit split, decimal amount)
        {
            if (split.Amount == 0)
                return (0, amount);

            var inside = Money.Round(amount * split.Inside / split.Amount);
            return (inside, amount - inside);
        }
    }
}
