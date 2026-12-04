using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services.Reporting;

namespace MyFinances.Services
{
    /// <summary>
    /// The watch list (4.11, with the 4.17 and 4.18 items): what needs
    /// attention, each with the numbers it rests on and one action, at most
    /// five, ranked. Every rule reads figures other services already work
    /// out (the month view, the saving cycles, drawdowns, habits, debts,
    /// bills, goals, the flows and the reviews) and only compares them with
    /// the person's thresholds. Facts, never judgement.
    /// </summary>
    public class WatchService
    {
        private readonly ApplicationDbContext _context;
        private readonly PlanService _plans;
        private readonly DrawdownService _drawdowns;
        private readonly HabitService _habits;
        private readonly DebtService _debts;
        private readonly BalanceService _balances;
        private readonly CurrencyService _currency;
        private readonly Analytics _analytics;
        private readonly ReviewService _reviews;
        private readonly UserPreferences _preferences;

        public WatchService(
            ApplicationDbContext context,
            PlanService plans,
            DrawdownService drawdowns,
            HabitService habits,
            DebtService debts,
            BalanceService balances,
            CurrencyService currency,
            Analytics analytics,
            ReviewService reviews,
            UserPreferences preferences)
        {
            _context = context;
            _plans = plans;
            _drawdowns = drawdowns;
            _habits = habits;
            _debts = debts;
            _balances = balances;
            _currency = currency;
            _analytics = analytics;
            _reviews = reviews;
            _preferences = preferences;
        }

        private sealed record Candidate(WatchItemResponse Item, decimal Size);

        // ---------- Settings ----------

        public async Task<List<WatchRuleResponse>> RulesAsync()
        {
            var stored = await _context.WatchSettings.AsNoTracking().ToDictionaryAsync(w => w.Rule);

            return Watch.Rules
                .Select(r =>
                {
                    stored.TryGetValue(r.Rule, out var s);
                    return new WatchRuleResponse(r.Rule, r.Name, r.Description, s?.IsMuted == true,
                        r.DefaultThreshold == null ? null : s?.Threshold ?? r.DefaultThreshold, r.DefaultThreshold, r.ThresholdLabel, r.Min, r.Max);
                })
                .ToList();
        }

        /// <summary>Mutes or turns on a rule and sets its threshold; an empty threshold goes back to the default.</summary>
        public async Task<ServiceResult> SetAsync(string rule, WatchRuleRequest request)
        {
            var definition = Watch.Find(rule);

            if (definition == null)
                return ServiceResult.Missing();

            var threshold = definition.DefaultThreshold == null ? null : request.Threshold;

            if (threshold is { } t)
            {
                if (definition.Min is { } min && t < min || definition.Max is { } max && t > max)
                {
                    return ServiceResult.Refused(definition.Max is { } top
                        ? $"Pick a number from {definition.Min:0.##} to {top:0.##}."
                        : $"Pick a number of {definition.Min:0.##} or more.");
                }

                if (t == definition.DefaultThreshold)
                    threshold = null;
            }

            var setting = await _context.WatchSettings.FirstOrDefaultAsync(w => w.Rule == definition.Rule);

            if (setting == null)
            {
                setting = new WatchSetting { Rule = definition.Rule };
                _context.WatchSettings.Add(setting);
            }

            setting.IsMuted = request.Muted;
            setting.Threshold = threshold;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok(request.Muted
                ? $"\"{definition.Name}\" is muted. Turn it back on under Settings › Watch list."
                : $"\"{definition.Name}\" is on.");
        }

        /// <summary>Muting an item from the list mutes its rule; its threshold stays.</summary>
        public async Task<ServiceResult> MuteAsync(string rule)
        {
            var definition = Watch.Find(rule);

            if (definition == null)
                return ServiceResult.Missing();

            var threshold = await _context.WatchSettings.Where(w => w.Rule == definition.Rule).Select(w => w.Threshold).FirstOrDefaultAsync();

            return await SetAsync(definition.Rule, new WatchRuleRequest { Muted = true, Threshold = threshold });
        }

        // ---------- The list ----------

        /// <summary>Every item that fires, ranked: level, then the rule's place, then size. At most <paramref name="max"/>.</summary>
        public async Task<WatchListResponse> ListAsync(DateOnly today, int max = Watch.MaxItems)
        {
            var all = await AllAsync(today);
            var muted = await _context.WatchSettings.CountAsync(w => w.IsMuted);

            return new WatchListResponse(all.Take(max).ToList(), Math.Max(0, all.Count - max), muted);
        }

        public async Task<List<WatchItemResponse>> AllAsync(DateOnly today)
        {
            var settings = await _context.WatchSettings.AsNoTracking().ToDictionaryAsync(w => w.Rule);
            var found = new List<Candidate>();

            bool On(string rule) => !(settings.TryGetValue(rule, out var s) && s.IsMuted);
            decimal T(string rule) => settings.TryGetValue(rule, out var s) && s.Threshold is { } t ? t : Watch.Find(rule)!.DefaultThreshold ?? 0;

            var month = await _plans.CurrentMonthAsync(today);
            var groups = await _reviews.GroupsAsync();

            if (On(Watch.DebtOverdue)) found.AddRange(await DebtsAsync(today, T(Watch.DebtOverdue)));
            if (month != null && On(Watch.LineRunsOut)) found.AddRange(LinesRunningOut(month, today, T(Watch.LineRunsOut), groups));
            if (On(Watch.NotSetAside)) found.AddRange(await NotSetAsideAsync(today, (int)T(Watch.NotSetAside)));
            if (month != null && On(Watch.IncomeLate)) found.AddRange(IncomeLate(month, today, (int)T(Watch.IncomeLate)));
            if (month != null && On(Watch.FamilySupportOver)) found.AddRange(FamilySupport(month, groups));
            if (month != null && On(Watch.AllowanceUsed)) found.AddRange(await AllowancesAsync(month, (int)T(Watch.AllowanceUsed)));

            // The last few whole months of flows serve the habit, intent and member rules.
            var monthsBack = new List<DateRange>();
            var current = Periods.Month(today);

            for (var i = 0; i < 13; i++)
            {
                monthsBack.Insert(0, current);
                current = Periods.Previous(current);
            }

            var reporting = (await _preferences.GetAsync()).ReportingCurrency;
            FlowSet? flows = null;

            async Task<FlowSet> FlowsAsync() => flows ??= await _analytics.FlowsAsync(new DateRange(monthsBack[0].Start, monthsBack[^1].End));

            if (On(Watch.HabitOver)) found.AddRange(await HabitsAsync(today, (int)T(Watch.HabitOver), monthsBack, await FlowsAsync(), reporting));

            if (On(Watch.SavingsCovering) || On(Watch.EmergencyLow) || On(Watch.DrawdownsThisYear))
            {
                var watch = await _drawdowns.WatchAsync(today);

                if (On(Watch.SavingsCovering)) found.AddRange(Covering(watch, (int)T(Watch.SavingsCovering)));
                if (On(Watch.EmergencyLow)) found.AddRange(Emergency(watch, T(Watch.EmergencyLow)));
                if (On(Watch.DrawdownsThisYear)) found.AddRange(Drawn(watch, T(Watch.DrawdownsThisYear)));
            }

            if (On(Watch.SavingRateFalling)) found.AddRange(await RateFallingAsync(today, (int)T(Watch.SavingRateFalling)));
            if (On(Watch.UnplannedGrowing)) found.AddRange(Unplanned(monthsBack, await FlowsAsync(), T(Watch.UnplannedGrowing), reporting));
            if (On(Watch.MemberShareGrowing)) found.AddRange(MemberShare(monthsBack, await FlowsAsync(), T(Watch.MemberShareGrowing)));
            if (On(Watch.NoEntries)) found.AddRange(await NoEntriesAsync(today, (int)T(Watch.NoEntries)));
            if (On(Watch.PlanNotReviewed)) found.AddRange(await NotReviewedAsync(today, (int)T(Watch.PlanNotReviewed)));

            int Place(string rule) => Watch.Rules.ToList().FindIndex(r => r.Rule == rule);

            return found
                .OrderByDescending(c => c.Item.Level)
                .ThenBy(c => Place(c.Item.Rule))
                .ThenByDescending(c => c.Size)
                .Select(c => c.Item)
                .ToList();
        }

        // ---------- Helpers ----------

        private static Candidate Item(string rule, string key, WatchLevel level, string icon, string title, string reason,
            IReadOnlyList<WatchFigure> figures, string actionText, WatchAction action, int? id, string link, decimal size) =>
            new(new WatchItemResponse($"{rule}:{key}", rule, level, icon, title, reason, figures, actionText, action, id, link), size);

        private static WatchFigure F(string label, string value) => new(label, value);

        private static string Days(int n) => $"{n} {(n == 1 ? "day" : "days")}";

        // ---------- Rules ----------

        /// <summary>A debt overdue either way: one item for one, a single item for several.</summary>
        private async Task<List<Candidate>> DebtsAsync(DateOnly today, decimal days)
        {
            var overdue = (await _debts.ListAsync())
                .Where(d => d.Debt.Status == DebtStatus.Active && d.Outstanding > 0 && d.Debt.DueDate is { } due && today.DayNumber - due.DayNumber >= Math.Max(1, days))
                .OrderBy(d => d.Debt.DueDate)
                .ToList();

            if (overdue.Count == 0)
                return [];

            if (overdue.Count == 1)
            {
                var d = overdue[0];
                var debt = d.Debt;
                var who = debt.Counterparty ?? debt.Description;
                var late = today.DayNumber - debt.DueDate!.Value.DayNumber;
                var amount = Money.Format(d.Outstanding, debt.Currency);
                var title = debt.Direction == DebtDirection.OwedToMe
                    ? $"{who} was due to repay {amount} on {debt.DueDate:d MMM}"
                    : $"{amount} to {who} was due on {debt.DueDate:d MMM}";

                return
                [
                    Item(Watch.DebtOverdue, $"debt-{debt.Id}", WatchLevel.Urgent, "cash-coin", title,
                        $"That was {Days(late)} ago, and {amount} is still outstanding.",
                        [F("Outstanding", amount), F("Due", $"{debt.DueDate:d MMM yyyy}"), F("Days past due", late.ToString())],
                        debt.CounterpartyId != null ? "Open their page" : "Open the debt",
                        debt.CounterpartyId != null ? WatchAction.Person : WatchAction.Debt,
                        debt.CounterpartyId ?? debt.Id,
                        debt.CounterpartyId is { } p ? $"/People/Details/{p}" : $"/Debts/Details/{debt.Id}",
                        late)
                ];
            }

            var owedToMe = overdue.Count(d => d.Debt.Direction == DebtDirection.OwedToMe);

            return
            [
                Item(Watch.DebtOverdue, "debts", WatchLevel.Urgent, "cash-coin", $"{overdue.Count} debts are past their due date",
                    owedToMe == overdue.Count ? "All of them are money owed to you."
                    : owedToMe == 0 ? "All of them are money you owe."
                    : $"{owedToMe} owed to you and {overdue.Count - owedToMe} you owe.",
                    overdue.Take(3).Select(d => F(d.Debt.Counterparty ?? d.Debt.Description, $"{Money.Format(d.Outstanding, d.Debt.Currency)}, due {d.Debt.DueDate:d MMM}")).ToList(),
                    "Open People", WatchAction.Person, null, "/People", overdue.Count)
            ];
        }

        /// <summary>
        /// A line over its plan now, or heading past it at this pace, by at
        /// least the threshold percent. Family support and personal
        /// allowances have rules of their own.
        /// </summary>
        private static List<Candidate> LinesRunningOut(PlanMonthResponse month, DateOnly today, decimal percent, IReadOnlyDictionary<int, CategoryGroup?> groups)
        {
            var list = new List<Candidate>();
            var c = month.Currency;
            string M(decimal v) => Money.Format(v, c);
            var elapsed = Math.Max(1, today.DayNumber - month.CycleStart.DayNumber + 1);

            foreach (var l in month.Lines.Where(l => l.LineId != null && l.Amount > 0 && l.MemberId == null))
            {
                if (ReviewService.GroupOf(l, groups) == CategoryGroup.FamilySupport)
                    continue;

                var limit = l.Amount * (1 + percent / 100);
                var cost = l.Cost is { } k ? $" {k.Text}" : "";

                if (l.Spent > limit)
                {
                    var above = Math.Round((l.Spent - l.Amount) / l.Amount * 100, 0);
                    var over = l.Status == PlanLineStatus.Over;

                    list.Add(Item(Watch.LineRunsOut, $"line-{l.LineId}", over ? WatchLevel.Urgent : WatchLevel.Warning, "exclamation-octagon",
                        $"{l.Name} is {above:0}% above plan this cycle",
                        $"{M(l.Spent)} spent against {M(l.Amount)} planned.{cost}",
                        [F("Planned", M(l.Amount)), .. l.Ceiling is { } ceiling ? [F("May stretch to", M(ceiling))] : Array.Empty<WatchFigure>(), F("Spent", M(l.Spent)), F("Days left", month.DaysLeft.ToString())],
                        "Open the plan", WatchAction.Plan, null, "/Plan", l.Spent - l.Amount));
                }
                else if (l.Projected is { } projected && projected > limit && month.DaysLeft > 0 && l.Spent > 0 && l.Spent < l.Amount)
                {
                    var perDay = l.Spent / elapsed;
                    var runsOut = month.CycleStart.AddDays((int)Math.Ceiling(l.Amount / perDay) - 1);
                    var early = month.CycleEnd.DayNumber - runsOut.DayNumber;

                    if (early <= 0)
                        continue;

                    var move = month.Suggestions?.FirstOrDefault(s => s.ToLineId == l.LineId);

                    list.Add(Item(Watch.LineRunsOut, $"line-{l.LineId}", WatchLevel.Warning, "hourglass-split",
                        $"At this pace {l.Name} runs out around {runsOut:d MMM}",
                        $"That is {Days(early)} before the cycle ends. At this pace it finishes near {M(projected)} against {M(l.Amount)} planned (an estimate).{cost}",
                        [F("Planned", M(l.Amount)), F("Spent so far", M(l.Spent)), F("At this pace (estimate)", M(projected)), F("Days left", month.DaysLeft.ToString())],
                        move != null ? $"Move {M(move.Amount)} from {move.From}" : "Open the plan", WatchAction.Plan, null, "/Plan", projected - l.Amount));
                }
            }

            return list;
        }

        /// <summary>A bill due soon whose account holds less than it, and a sinking fund due soon that is not full.</summary>
        private async Task<List<Candidate>> NotSetAsideAsync(DateOnly today, int days)
        {
            var list = new List<Candidate>();
            var until = today.AddDays(days);

            var bills = await _context.Bills.AsNoTracking()
                .Include(b => b.Account)
                .Where(b => b.IsActive && b.GoalId == null && b.AccountId != null && b.NextDueDate >= today && b.NextDueDate <= until)
                .OrderBy(b => b.NextDueDate)
                .ToListAsync();

            foreach (var b in bills)
            {
                if (b.Account == null || b.Account.Currency != b.Currency)
                    continue;

                var balance = await _balances.BalanceAsync(b.Account.Id) ?? 0;

                if (balance >= b.Amount)
                    continue;

                var due = b.NextDueDate.DayNumber - today.DayNumber;
                var M = (decimal v) => Money.Format(v, b.Currency);

                list.Add(Item(Watch.NotSetAside, $"bill-{b.Id}", due <= 3 ? WatchLevel.Urgent : WatchLevel.Warning, "calendar-day",
                    due == 0 ? $"{b.Name} is due today" : $"{b.Name} is due in {Days(due)}",
                    $"{b.Account.Name} holds {M(Math.Max(0, balance))}, {M(b.Amount - Math.Max(0, balance))} short of the {M(b.Amount)} due on {b.NextDueDate:d MMM}.",
                    [F("Due", M(b.Amount)), F("In " + b.Account.Name, M(balance)), F("Due on", $"{b.NextDueDate:d MMM yyyy}")],
                    "Open the bill", WatchAction.Bill, b.Id, $"/Bills/Details/{b.Id}", b.Amount - balance));
            }

            var reporting = (await _preferences.GetAsync()).ReportingCurrency;
            var states = await GoalService.StatesAsync(_context, reporting, await _currency.LoadAsync(), today);

            foreach (var g in states.Where(g => g.Kind == GoalKind.SinkingFund && g.Status == GoalStatus.Active && g.DueDate is { } d && d >= today && d <= until && g.RemainingOwn > 0))
            {
                var M = (decimal v) => Money.Format(v, g.Currency);
                var due = g.DueDate!.Value.DayNumber - today.DayNumber;

                list.Add(Item(Watch.NotSetAside, $"fund-{g.Id}", WatchLevel.Warning, "safe2",
                    $"{g.Name} is due {g.DueDate:d MMM} and {M(g.RemainingOwn)} is still to set aside",
                    $"{M(g.Saved)} of {M(g.Target)} is set aside, with {Days(due)} to go.",
                    [F("Target", M(g.Target)), F("Set aside", M(g.Saved)), F("Due on", $"{g.DueDate:d MMM yyyy}")],
                    "Open the fund", WatchAction.Goal, g.Id, $"/Goals/Details/{g.Id}", g.RemainingOwn));
            }

            return list;
        }

        /// <summary>Income the plan counts on that has not all come in, some days into the cycle.</summary>
        private static List<Candidate> IncomeLate(PlanMonthResponse month, DateOnly today, int days)
        {
            var into = today.DayNumber - month.CycleStart.DayNumber + 1;

            if (into < days)
                return [];

            var c = month.Currency;
            string M(decimal v) => Money.Format(v, c);

            return month.Income.Sources
                .Where(s => s.IsGuaranteed && s.Expected > 0 && s.Received < s.Expected)
                .Select(s => Item(Watch.IncomeLate, $"income-{s.PlanIncomeId}", WatchLevel.Warning, "arrow-down-left",
                    s.Received == 0 ? $"{s.Source}: nothing of the {M(s.Expected)} expected has come in" : $"{s.Source}: {M(s.Received)} of {M(s.Expected)} expected has come in",
                    $"The cycle started {Days(into)} ago, on {month.CycleStart:d MMM}. The plan counts on this income.",
                    [F("Expected", M(s.Expected)), F("Received", M(s.Received)), F("Still expected", M(s.StillExpected))],
                    "Open the plan", WatchAction.Plan, null, "/Plan", s.StillExpected))
                .ToList();
        }

        /// <summary>Family support above its allowance (or its ceiling), with what it costs the first goal.</summary>
        private static List<Candidate> FamilySupport(PlanMonthResponse month, IReadOnlyDictionary<int, CategoryGroup?> groups)
        {
            var c = month.Currency;
            string M(decimal v) => Money.Format(v, c);

            return month.Lines
                .Where(l => l.LineId != null && ReviewService.GroupOf(l, groups) == CategoryGroup.FamilySupport && l.Spent > l.Amount)
                .Select(l =>
                {
                    var overCeiling = l.Ceiling is { } ceiling && l.Spent > ceiling;
                    var above = overCeiling ? l.Spent - l.Ceiling!.Value : l.Spent - l.Amount;
                    var delay = l.Cost is { Days: { } d, Goal: { } goal } ? $" by an amount that delays {goal} by {Savings.Days(d)}" : "";

                    return Item(Watch.FamilySupportOver, $"family-{l.LineId}", overCeiling ? WatchLevel.Urgent : WatchLevel.Warning, "heart",
                        $"{l.Name} is above its {(overCeiling ? "ceiling" : "allowance")}{delay}",
                        $"{M(l.Spent)} so far this cycle: {M(above)} above the {(overCeiling ? "ceiling" : "allowance")}.",
                        [F("Allowance", M(l.Amount)), .. l.Ceiling is { } top ? [F("May stretch to", M(top))] : Array.Empty<WatchFigure>(), F("Spent", M(l.Spent))],
                        "Open the plan", WatchAction.Plan, null, "/Plan", above);
                })
                .ToList();
        }

        /// <summary>A household member's personal allowance used up with days of the cycle still to go.</summary>
        private async Task<List<Candidate>> AllowancesAsync(PlanMonthResponse month, int daysLeft)
        {
            if (month.DaysLeft < daysLeft)
                return [];

            var lines = month.Lines.Where(l => l.LineId != null && l.MemberId != null && l.Amount > 0 && l.Spent >= l.Amount).ToList();

            if (lines.Count == 0)
                return [];

            var ids = lines.Select(l => l.MemberId!.Value).ToList();
            var names = await _context.HouseholdMembers.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name);
            var c = month.Currency;
            string M(decimal v) => Money.Format(v, c);

            return lines
                .Select(l =>
                {
                    var who = names.GetValueOrDefault(l.MemberId!.Value, l.Name);
                    var over = l.Spent - l.Amount;

                    return Item(Watch.AllowanceUsed, $"member-{l.LineId}", WatchLevel.Warning, "person",
                        $"Personal spending for {who} has used its {M(l.Amount)} allowance",
                        (over > 0 ? $"It is {M(over)} above it" : "It is used up") + $", with {Days(month.DaysLeft)} of the cycle left.",
                        [F("Allowance", M(l.Amount)), F("Spent", M(l.Spent)), F("Days left", month.DaysLeft.ToString())],
                        "Open the plan", WatchAction.Plan, null, "/Plan", l.Spent);
                })
                .ToList();
        }

        /// <summary>A habit over its limit this month, or higher each month for the last few whole months.</summary>
        private async Task<List<Candidate>> HabitsAsync(DateOnly today, int months, IReadOnlyList<DateRange> monthsBack, FlowSet flows, Currency c)
        {
            var list = new List<Candidate>();
            string M(decimal v) => Money.Format(v, c);

            foreach (var h in await _habits.ThisMonthAsync(today))
            {
                if (h.MonthlyLimit is { } limit && h.ThisMonth > limit)
                {
                    list.Add(Item(Watch.HabitOver, $"habit-{h.CategoryId}", WatchLevel.Warning, "cup-hot",
                        $"{h.Name} came to {M(h.ThisMonth)} this month against a limit of {M(limit)}",
                        $"Over a year that is {M(h.ThisMonth * 12)}.",
                        [F("This month", M(h.ThisMonth)), F("Monthly limit", M(limit)), F("So far this year", M(h.YearToDate))],
                        "See habit spending", WatchAction.Report, null, "/Reports/Show/habit-spending", h.ThisMonth - limit));
                    continue;
                }

                // Whole months only: the last N, each higher than the one before.
                var whole = monthsBack.Take(monthsBack.Count - 1).TakeLast(months + 1)
                    .Select(m => (Month: m, Amount: flows.Of(TransactionType.Expense).Where(f => f.CategoryId == h.CategoryId && m.Contains(f.Date)).Sum(f => f.Amount)))
                    .ToList();

                if (whole.Count == months + 1 && whole[0].Amount > 0 && whole.Zip(whole.Skip(1)).All(p => p.Second.Amount > p.First.Amount))
                {
                    list.Add(Item(Watch.HabitOver, $"habit-{h.CategoryId}", WatchLevel.Info, "cup-hot",
                        $"{h.Name} has risen {months} months in a row",
                        string.Join(", ", whole.Select(w => $"{w.Month.Start:MMM} {M(w.Amount)}")) + ".",
                        whole.Select(w => F(w.Month.Start.ToString("MMMM"), M(w.Amount))).ToList(),
                        "See habit spending", WatchAction.Report, null, "/Reports/Show/habit-spending", whole[^1].Amount));
                }
            }

            return list;
        }

        private static List<Candidate> Covering(SavingsWatchData watch, int cycles)
        {
            if (watch.CyclesInARow < cycles)
                return [];

            var recent = watch.Cycles.TakeLast(watch.CyclesInARow).ToList();
            string M(decimal v) => Money.Format(v, watch.Currency);

            return
            [
                Item(Watch.SavingsCovering, "covering", WatchLevel.Warning, "piggy-bank",
                    $"Savings were used to cover spending {watch.CyclesInARow} cycles in a row",
                    $"{M(recent.Sum(r => r.Amount))} in all over those cycles, {M(recent.Sum(r => r.Repaid))} of it put back.",
                    recent.Select(r => F($"Cycle from {r.Start:d MMM}", M(r.Amount))).ToList(),
                    "Open the Save view", WatchAction.Savings, null, "/Goals", watch.CyclesInARow)
            ];
        }

        private static List<Candidate> Emergency(SavingsWatchData watch, decimal months)
        {
            if (watch.MonthsOfCover is not { } cover || cover >= months)
                return [];

            return
            [
                Item(Watch.EmergencyLow, "emergency", WatchLevel.Info, "shield-check",
                    $"The emergency fund covers {cover:0.#} months of essentials",
                    $"That is below {months:0.#} months. The fund aims for {watch.CoverMonths}.",
                    [F("Months of cover", cover.ToString("0.#")), F("Watched below", months.ToString("0.#")), F("The fund aims for", watch.CoverMonths.ToString())],
                    "Open the Save view", WatchAction.Savings, null, "/Goals", months - cover)
            ];
        }

        private static List<Candidate> Drawn(SavingsWatchData watch, decimal above)
        {
            if (watch.DrawnThisYear <= 0 || watch.DrawnThisYear <= above)
                return [];

            string M(decimal v) => Money.Format(v, watch.Currency);
            var count = watch.Cycles.Sum(c => c.Count);

            return
            [
                Item(Watch.DrawdownsThisYear, "drawn-year", WatchLevel.Info, "piggy-bank",
                    $"Drawdowns from savings this year total {M(watch.DrawnThisYear)}",
                    "Money taken from goals to cover spending since 1 January.",
                    [F("This year", M(watch.DrawnThisYear)), F("Drawdowns, last 12 cycles", count.ToString())],
                    "Open the Save view", WatchAction.Savings, null, "/Goals", watch.DrawnThisYear)
            ];
        }

        /// <summary>The saving rate lower in each of the last N whole cycles than the one before.</summary>
        private async Task<List<Candidate>> RateFallingAsync(DateOnly today, int cycles)
        {
            var recent = (await _plans.RecentCyclesAsync(cycles + 2, today))
                .Where(m => m.CycleEnd < today && m.Income.Received > 0)
                .Select(SavingsService.Cycle)
                .TakeLast(cycles + 1)
                .ToList();

            if (recent.Count < cycles + 1 || recent.Any(r => r.Rate == null) || !recent.Zip(recent.Skip(1)).All(p => p.Second.Rate < p.First.Rate))
                return [];

            return
            [
                Item(Watch.SavingRateFalling, "rate", WatchLevel.Info, "percent",
                    $"The saving rate fell {cycles} cycles in a row",
                    string.Join(", then ", recent.Select(r => $"{r.Rate:0.#}%")) + ".",
                    recent.Select(r => F($"Cycle from {r.Start:d MMM}", $"{r.Rate:0.#}%")).ToList(),
                    "Open the Save view", WatchAction.Savings, null, "/Goals", recent[0].Rate!.Value - recent[^1].Rate!.Value)
            ];
        }

        /// <summary>Unplanned and impulse spending last month against the average of the two months before.</summary>
        private static List<Candidate> Unplanned(IReadOnlyList<DateRange> monthsBack, FlowSet flows, decimal percent, Currency c)
        {
            var whole = monthsBack.Take(monthsBack.Count - 1).TakeLast(3).ToList();
            decimal Of(DateRange m)
            {
                var split = Analytics.ByIntent(flows.Rows.Where(f => m.Contains(f.Date)), c, "");
                return split.Unplanned + split.Impulse;
            }

            var before = (Of(whole[0]) + Of(whole[1])) / 2;
            var last = Of(whole[2]);

            if (before <= 0 || last < before * (1 + percent / 100))
                return [];

            string M(decimal v) => Money.Format(v, c);

            return
            [
                Item(Watch.UnplannedGrowing, "unplanned", WatchLevel.Info, "lightning-charge",
                    $"Unplanned and impulse spending came to {M(last)} in {whole[2].Start:MMMM}",
                    $"Up from an average of {M(Money.Round(before))} in the two months before.",
                    [F(whole[0].Start.ToString("MMMM"), M(Of(whole[0]))), F(whole[1].Start.ToString("MMMM"), M(Of(whole[1]))), F(whole[2].Start.ToString("MMMM"), M(last))],
                    "See the intent report", WatchAction.Report, null, "/Reports/Show/intent", last - before)
            ];
        }

        /// <summary>One member's share of recorded household spending last month, against the two months before.</summary>
        private static List<Candidate> MemberShare(IReadOnlyList<DateRange> monthsBack, FlowSet flows, decimal points)
        {
            var whole = monthsBack.Take(monthsBack.Count - 1).TakeLast(3).ToList();
            var list = new List<Candidate>();

            Dictionary<int, (string Name, decimal Share)> Shares(DateRange m)
            {
                var spent = flows.Of(TransactionType.Expense).Where(f => m.Contains(f.Date) && f.SpenderId != null).ToList();
                var total = spent.Sum(f => f.Amount);

                return total <= 0 ? [] : spent.GroupBy(f => f.SpenderId!.Value)
                    .ToDictionary(g => g.Key, g => (g.First().Spender ?? "Someone", Math.Round(g.Sum(f => f.Amount) / total * 100, 1)));
            }

            var last = Shares(whole[2]);

            if (last.Count < 2)
                return [];

            var a = Shares(whole[0]);
            var b = Shares(whole[1]);

            foreach (var (id, (name, share)) in last)
            {
                var earlier = new[] { a, b }.Where(x => x.Count > 0).Select(x => x.GetValueOrDefault(id).Share).ToList();

                if (earlier.Count == 0)
                    continue;

                var before = Math.Round(earlier.Average(), 1);

                if (share - before < points)
                    continue;

                list.Add(Item(Watch.MemberShareGrowing, $"share-{id}", WatchLevel.Info, "people",
                    $"{name}'s share of household spending was {share:0}% in {whole[2].Start:MMMM}",
                    $"Up from {before:0}% on average in the two months before. Spending with no one recorded is left out.",
                    [F(whole[2].Start.ToString("MMMM"), $"{share:0}%"), F("Two months before", $"{before:0}%")],
                    "See spending by member", WatchAction.Report, null, "/Reports/Show/spending-by-member", share - before));
            }

            return list;
        }

        /// <summary>Nothing recorded for some days, so the figures may be incomplete.</summary>
        private async Task<List<Candidate>> NoEntriesAsync(DateOnly today, int days)
        {
            var entries = _context.Transactions.AsNoTracking().Where(t => t.Date <= today);

            if (!await entries.AnyAsync())
                return [];

            var lastDate = await entries.MaxAsync(t => t.Date);
            var lastMade = DateOnly.FromDateTime(Clock.ToLocal(await entries.MaxAsync(t => t.CreatedAt)));
            var last = lastMade > lastDate ? lastMade : lastDate;
            var gap = today.DayNumber - last.DayNumber;

            if (gap < days)
                return [];

            return
            [
                Item(Watch.NoEntries, "no-entries", WatchLevel.Info, "calendar-check",
                    $"Nothing recorded for {Days(gap)}",
                    $"The last entry was made on {last:d MMM}, so the figures may be incomplete.",
                    [F("Last entry", $"{last:d MMM yyyy}"), F("Days since", gap.ToString())],
                    "Add an entry", WatchAction.QuickAdd, null, "/Transactions/Create", gap)
            ];
        }

        /// <summary>Cycles that ended without a review since the last one.</summary>
        private async Task<List<Candidate>> NotReviewedAsync(DateOnly today, int cycles)
        {
            var unreviewed = await _reviews.UnreviewedAsync(today);

            if (unreviewed.Count < cycles)
                return [];

            var last = await _context.Reviews.AsNoTracking().OrderByDescending(r => r.CycleStart).Select(r => (DateTime?)r.DoneAt).FirstOrDefaultAsync();
            var newest = unreviewed[0];

            return
            [
                Item(Watch.PlanNotReviewed, "review", WatchLevel.Info, "list-check",
                    $"{unreviewed.Count} cycles have ended without a review",
                    last is { } done
                        ? $"The plan was last reviewed on {Clock.ToLocal(done):d MMM yyyy}."
                        : "The plan has not been reviewed yet. A review takes a few minutes: plan against actual, and a decision for the biggest overruns.",
                    [F("Cycles not reviewed", unreviewed.Count.ToString()), F("Latest", $"{newest.Start:d MMM} to {newest.End:d MMM}")],
                    "Review the last cycle", WatchAction.Review, null, $"/Reviews/Month?date={newest.Start:yyyy-MM-dd}", unreviewed.Count)
            ];
        }
    }
}
