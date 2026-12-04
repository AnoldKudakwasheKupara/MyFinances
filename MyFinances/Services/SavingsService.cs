using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.ViewModels;

namespace MyFinances.Services
{
    /// <summary>
    /// What the goal dates rest on: the currency, planned saving this
    /// cycle, the pace (average saved over the last whole cycles), the
    /// sinking funds' set-aside, every goal's state and its timeline.
    /// </summary>
    public sealed record SavingsOutlook(
        Currency Currency,
        decimal? Planned,
        decimal? Pace,
        int PaceCycles,
        decimal SetAside,
        List<GoalState> States,
        Dictionary<int, GoalTimeline> Timelines,
        List<PlanMonthResponse> Cycles,
        PlanMonthResponse Month,
        decimal Essentials = 0,
        IReadOnlyDictionary<int, decimal>? Drawn = null);

    /// <summary>
    /// The Save view: saving rate and what was saved (this cycle, this
    /// year, in total), the twelve-cycle trend, the goals in order with
    /// their plan and pace dates, the emergency fund, sinking funds,
    /// payday transfers waiting to be confirmed, and extra income to
    /// place. Every figure comes from <see cref="GoalMath"/> and the
    /// plan's own month view, so web, app and reports agree.
    /// </summary>
    /// <remarks>
    /// "Saved" is income received less spending, straight from the
    /// ledger, the same figure as the month view's saving so far.
    /// "Saved so far" counts each amount once: savings accounts, then
    /// investments (investment accounts and investment holdings), then
    /// the goals' money that is not already inside one of those accounts.
    /// Goals never take a savings account's balance on their own: they
    /// grow only from recorded contributions and transfers. A goal held in
    /// an account is an earmark on its balance: the goals held in one
    /// account never come to more than it holds, and the rest shows as
    /// "not set aside".
    ///
    /// The ledger start date: the saving rate, the totals and the goal
    /// pace count from it. Cycles that ended before it are left out of the
    /// trend and this year's totals; the pace uses only whole cycles that
    /// started on or after it.
    /// </remarks>
    public class SavingsService
    {
        private readonly ApplicationDbContext _context;
        private readonly PlanService _plans;
        private readonly GoalService _goals;
        private readonly BalanceService _balances;
        private readonly CurrencyService _currency;

        public SavingsService(ApplicationDbContext context, PlanService plans, GoalService goals, BalanceService balances, CurrencyService currency)
        {
            _context = context;
            _plans = plans;
            _goals = goals;
            _balances = balances;
            _currency = currency;
        }

        public static SavingCycle Cycle(PlanMonthResponse m) => new(
            m.CycleStart, m.CycleEnd, m.Income.Received, m.Spent, m.Saving.SoFar, GoalMath.Rate(m.Saving.SoFar, m.Income.Received), m.IsCurrent);

        /// <summary>A cycle with no entry at all, such as one before the first record; left out of the pace and the trend's start.</summary>
        private static bool Empty(PlanMonthResponse m) => m.Income.Received == 0 && m.Spent == 0;

        public async Task<SavingsOutlook> OutlookAsync(DateOnly today)
        {
            var cycles = await _plans.RecentCyclesAsync(Savings.TrendCycles, today, new DateOnly(today.Year, 1, 1));
            var month = await _plans.MonthAsync(today, today);
            var currency = month.Currency;
            var rates = await _currency.LoadAsync();
            var states = await GoalService.StatesAsync(_context, currency, rates, today);
            var start = (await _context.UserSettings.AsNoTracking().FirstOrDefaultAsync())?.LedgerStartDate;

            var whole = cycles
                .Where(c => c.CycleEnd < today && c.Currency == currency && !Empty(c))
                .Where(c => start == null || c.CycleStart >= start)
                .Select(c => c.Saving.SoFar)
                .ToList();
            var pace = GoalMath.Pace(whole);
            var paceCycles = Math.Min(whole.Count, Savings.PaceCycles);
            var setAside = month.SetAside?.Total ?? 0;
            var planned = month.HasPlan ? month.Saving.Planned : null;

            var timelines = GoalMath.Timelines(states, planned, pace, paceCycles, setAside, currency, today);
            var (essentials, _) = await _plans.EssentialsAsync(today);
            var drawn = await _context.Drawdowns.AsNoTracking()
                .Where(d => d.GoalId != null && d.RepaidOn == null)
                .GroupBy(d => d.GoalId!.Value)
                .Select(g => new { g.Key, Total = g.Sum(d => d.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);

            return new SavingsOutlook(currency, planned, pace, paceCycles, setAside, states, timelines, cycles, month, essentials, drawn);
        }

        /// <summary>A goal as the API sends it, with its timeline and, for a sinking fund, its set-aside.</summary>
        public static GoalResponse Map(GoalProgress p, SavingsOutlook? outlook, DateOnly today, int? paydayBillId)
        {
            var g = p.Goal;
            var state = outlook?.States.FirstOrDefault(s => s.Id == g.Id);
            decimal? setAside = g.Kind == GoalKind.SinkingFund ? GoalMath.SetAside(p.Remaining, g.DueDate, today) : null;

            return new GoalResponse(
                g.Id, g.Name, g.Description, g.Icon, g.TargetAmount, g.Currency, g.TargetDate,
                g.AccountId, g.Account?.Name, g.Status, p.Saved, p.Remaining, p.Percent, p.MonthlyNeeded,
                g.Kind,
                g.Order,
                g.DueDate,
                g.CoverMonths,
                setAside,
                g.Kind == GoalKind.SinkingFund && GoalMath.PastDue(p.Remaining, g.DueDate, today),
                g.ReviewedOn,
                GoalService.NeedsReview(g, today) && p.Remaining > 0,
                state != null && outlook!.Timelines.TryGetValue(state.Id, out var t) ? t : null,
                paydayBillId,
                g.Kind == GoalKind.Emergency && outlook != null && (g.Currency == outlook.Currency) ? GoalMath.MonthsOfCover(p.Saved, outlook.Essentials) : null,
                outlook?.Drawn?.GetValueOrDefault(g.Id) ?? 0);
        }

        /// <summary>Every goal in order, mapped with its timeline.</summary>
        public async Task<List<GoalResponse>> GoalsAsync(DateOnly today, SavingsOutlook? outlook = null)
        {
            outlook ??= await OutlookAsync(today);
            var bills = await _context.Bills.AsNoTracking().Where(b => b.GoalId != null).ToDictionaryAsync(b => b.GoalId!.Value, b => b.Id);

            return (await _goals.ListAsync()).Select(p => Map(p, outlook, today, bills.TryGetValue(p.Goal.Id, out var b) ? b : null)).ToList();
        }

        public async Task<SavingsResponse> SummaryAsync(DateOnly today)
        {
            var outlook = await OutlookAsync(today);
            var currency = outlook.Currency;
            var start = (await _context.UserSettings.AsNoTracking().FirstOrDefaultAsync())?.LedgerStartDate;
            var cycles = outlook.Cycles.Where(c => c.Currency == currency && (start == null || c.CycleEnd >= start)).ToList();
            var running = cycles.LastOrDefault(c => c.IsCurrent) ?? outlook.Month;

            var trend = cycles
                .Where(c => c.CycleEnd >= today.AddMonths(-Savings.TrendCycles))
                .SkipWhile(c => Empty(c) && !c.IsCurrent)
                .TakeLast(Savings.TrendCycles)
                .Select(Cycle)
                .ToList();

            var year = cycles.Where(c => c.CycleStart.Year == today.Year).ToList();
            var savedYear = year.Sum(c => c.Saving.SoFar);
            var incomeYear = year.Sum(c => c.Income.Received);

            var rates = await _currency.LoadAsync();
            var soFar = await SavedSoFarAsync(currency, rates, today);
            var (essentials, _) = await _plans.EssentialsAsync(today);
            var goals = await GoalsAsync(today, outlook);

            // The emergency fund: the first one, its months of cover and the target its cover suggests.
            var fund = goals.FirstOrDefault(g => g.Kind == GoalKind.Emergency && g.Status != GoalStatus.Cancelled);
            var months = fund?.CoverMonths ?? Savings.DefaultCoverMonths;
            decimal? fundSaved = fund == null ? null
                : fund.Currency == currency ? fund.Saved
                : rates.Convert(fund.Saved, fund.Currency, currency, today);
            var emergency = new EmergencyFund(
                fund?.Id, fund?.Name, essentials, months, GoalMath.EmergencyTarget(months, essentials),
                fundSaved, fundSaved is { } fs ? GoalMath.MonthsOfCover(fs, essentials) : null, currency);

            var transfers = await TransfersAsync(today);
            var extra = await ExtraAsync(outlook.Month, outlook.States);

            var review = goals.Where(g => g.NeedsReview).Select(g => g.Name).ToList();
            var missing = outlook.States
                .Where(s => s.Remaining == null && s.Status is GoalStatus.Active or GoalStatus.Paused)
                .Select(s => $"{s.Name} is in {s.Currency}, with no rate to {currency}, so it has no dates.")
                .Concat(soFar.MissingRates)
                .ToList();

            return new SavingsResponse(
                currency,
                Cycle(running),
                savedYear,
                incomeYear,
                GoalMath.Rate(savedYear, incomeYear),
                trend,
                soFar,
                outlook.Planned,
                outlook.Pace,
                outlook.PaceCycles,
                outlook.SetAside,
                outlook.Planned is { } p ? p - outlook.SetAside : null,
                goals,
                emergency,
                transfers,
                extra,
                review,
                missing,
                await GoalService.EarmarksAsync(_context, _balances),
                start,
                Advise(Tips.Situation((await MainIncomeAsync(today))?.Kind ?? IncomeKind.Job),
                    GoalMath.Rate(savedYear, incomeYear) ?? Cycle(running).Rate,
                    GoalMath.Rate(savedYear, incomeYear) != null ? "of income saved this year" : "of income saved this cycle",
                    outlook.Month.HasPlan ? outlook.Month.Income.Expected : null,
                    currency));
        }

        /// <summary>
        /// Saved so far, each amount once. Savings and investment accounts
        /// count in full; a goal whose money is kept in one of them is
        /// already inside that balance, so it is shown as earmarked there
        /// and not added again. Goals kept anywhere else (or nowhere in
        /// particular) are added on their own. Investment holdings (assets
        /// filed as investments) count with investments.
        /// </summary>
        public async Task<SavedSoFar> SavedSoFarAsync(Currency currency, RateBook rates, DateOnly today)
        {
            var missing = new List<string>();

            decimal In(decimal amount, Currency from, string what)
            {
                if (from == currency || amount == 0)
                    return amount;

                if (rates.Convert(amount, from, currency, today) is { } converted)
                    return Money.Round(converted);

                missing.Add($"{what} is in {from}, with no rate to {currency}, so it is left out.");
                return 0;
            }

            var balances = await _balances.BalancesAsync(includeArchived: true);
            var saving = balances.Where(b => b.Account.Type == AccountType.Savings).ToList();
            var investing = balances.Where(b => b.Account.Type == AccountType.Investment).ToList();
            var holders = saving.Concat(investing).ToDictionary(b => b.Account.Id, b => b.Account.Type);

            var goals = await _context.SavingsGoals.AsNoTracking()
                .Where(g => g.Status != GoalStatus.Cancelled)
                .Select(g => new { g.Id, g.Name, g.Currency, g.AccountId, Saved = g.Contributions.Sum(c => (decimal?)c.Amount) ?? 0 })
                .ToListAsync();

            var outside = 0m;
            var earmarked = new Dictionary<AccountType, decimal> { [AccountType.Savings] = 0, [AccountType.Investment] = 0 };

            foreach (var g in goals.Where(g => g.Saved != 0))
            {
                var amount = In(g.Saved, g.Currency, g.Name);

                if (g.AccountId is { } a && holders.TryGetValue(a, out var type))
                    earmarked[type] += amount;
                else
                    outside += amount;
            }

            var savingTotal = saving.Sum(b => In(b.Balance, b.Currency, b.Account.Name));
            var accountsInvested = investing.Sum(b => In(b.Balance, b.Currency, b.Account.Name));

            var holdings = await _context.Holdings.AsNoTracking()
                .Where(h => !h.IsClosed && h.Kind == HoldingKind.Asset && h.Category == HoldingCategory.Investment)
                .Select(h => new
                {
                    h.Name,
                    h.Currency,
                    Latest = h.Valuations.Where(v => v.Date <= today).OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).Select(v => (decimal?)v.Value).FirstOrDefault()
                })
                .ToListAsync();
            var holdingsTotal = holdings.Where(h => h.Latest != null).Sum(h => In(h.Latest!.Value, h.Currency, h.Name));

            string M(decimal v) => Money.Format(v, currency);

            var parts = new List<SavedSoFarPart>
            {
                new(Savings.GoalsPart, "Goals", outside, 0,
                    "Money put towards goals that is not kept in a savings or investment account."),
                new(Savings.SavingsPart, "Savings accounts", savingTotal, earmarked[AccountType.Savings],
                    earmarked[AccountType.Savings] > 0
                        ? $"Of which {M(earmarked[AccountType.Savings])} is set aside for goals, counted here only."
                        : $"{saving.Count} {(saving.Count == 1 ? "account" : "accounts")}."),
                new(Savings.InvestmentsPart, "Investments", accountsInvested + holdingsTotal, earmarked[AccountType.Investment],
                    (earmarked[AccountType.Investment] > 0 ? $"Of which {M(earmarked[AccountType.Investment])} is set aside for goals, counted here only. " : "") +
                    "Investment accounts, and holdings filed as investments at their latest value.")
            };

            return new SavedSoFar(currency, parts.Sum(p => p.Amount), parts, missing);
        }

        /// <summary>Every payday saving transfer that is on, soonest first.</summary>
        public async Task<List<PaydayTransfer>> TransfersAsync(DateOnly today)
        {
            var bills = await _context.Bills.AsNoTracking()
                .Include(b => b.Goal).ThenInclude(g => g!.Account)
                .Include(b => b.Account)
                .Where(b => b.GoalId != null && b.IsActive)
                .OrderBy(b => b.NextDueDate)
                .ToListAsync();

            return bills
                .Where(b => b.Goal != null)
                .Select(b => new PaydayTransfer(
                    b.Id, b.Goal!.Id, b.Goal.Name, b.Amount, b.Currency, b.NextDueDate, b.NextDueDate <= today,
                    b.Account?.Name, b.Goal.Account?.Name, b.Frequency))
                .ToList();
        }

        // ---------- Extra income ----------

        private async Task<ExtraIncomeOffer?> ExtraAsync(PlanMonthResponse month, IReadOnlyList<GoalState> states)
        {
            if (!month.HasPlan || !month.IsCurrent)
                return null;

            var allocations = await AllocationsAsync(month.CycleStart);
            var allocated = allocations.Sum(a => a.Amount);

            if (month.Income.Extra <= 0 && allocations.Count == 0)
                return null;

            var available = Math.Max(0, month.Income.Extra - allocated);
            var first = GoalMath.Queue(states).FirstOrDefault(g => g.Currency == month.Currency);

            return new ExtraIncomeOffer(month.CycleStart, month.Currency, month.Income.Extra, allocated, available, allocations,
                available > 0 ? Split(available, first?.Id, first?.Name) : null);
        }

        /// <summary>
        /// The suggested split of extra money (4.20): half to the first goal,
        /// 30% to the buffer and the rest to spend; with no goal, the goal's
        /// half goes to the buffer too. Every part can be changed.
        /// </summary>
        public static List<SplitPart> Split(decimal available, int? goalId, string? goalName)
        {
            var parts = new List<SplitPart>();
            var goal = goalId == null ? 0 : Money.Round(available * Tips.GoalShare / 100);
            var buffer = Money.Round(available * (Tips.BufferShare + (goalId == null ? Tips.GoalShare : 0)) / 100);
            var spend = available - goal - buffer;
            decimal Share(decimal v) => available <= 0 ? 0 : Math.Round(v / available * 100, 0);

            if (goalId != null)
                parts.Add(new SplitPart("goal", goalId, goalName ?? "Goal", goal, Share(goal)));

            parts.Add(new SplitPart("buffer", null, "Buffer", buffer, Share(buffer)));
            parts.Add(new SplitPart("spend", null, "Spend", spend, Share(spend)));

            return parts;
        }

        /// <summary>
        /// Places extra income in goals and the buffer at once, all or
        /// nothing; whatever is not placed stays free to spend.
        /// </summary>
        public async Task<ServiceResult> SplitAsync(SplitRequest request, DateOnly today)
        {
            var parts = request.Parts.Where(p => p.Amount > 0).ToList();

            if (parts.Count == 0)
                return ServiceResult.Refused("Enter an amount for at least one part.");

            if (parts.Any(p => p.GoalId == null && !p.Buffer))
                return ServiceResult.Refused("Each part goes to a goal or the buffer; what is left stays to spend.");

            var done = new List<string>();

            try
            {
                await _context.InTransactionAsync(async () =>
                {
                    done.Clear();

                    foreach (var part in parts)
                    {
                        var (result, _) = await AllocateAsync(new IncomeAllocationRequest
                        {
                            GoalId = part.Buffer ? null : part.GoalId,
                            Amount = part.Amount,
                            FromAccountId = request.FromAccountId,
                            Date = today
                        }, today);

                        // Refused part way: nothing of the split is kept.
                        if (!result.Succeeded)
                            throw new SplitRefused(result);

                        done.Add(result.Message ?? "");
                    }

                    return true;
                });
            }
            catch (SplitRefused refused)
            {
                _context.ChangeTracker.Clear();
                return refused.Result;
            }

            return ServiceResult.Ok(string.Join(" ", done));
        }

        // ---------- Saving advice (4.20) ----------

        /// <summary>The kind of the plan's biggest income and its payday: what the advice is keyed by.</summary>
        public async Task<(IncomeKind Kind, int PayDay)?> MainIncomeAsync(DateOnly today)
        {
            var versions = await _plans.VersionsAsync();
            var plan = PlanMath.CycleOf(versions, today).Plan ?? versions.LastOrDefault();
            var main = plan?.Incomes.OrderByDescending(i => IncomeKinds.Monthly(i.ExpectedAmount, i.Frequency, true, null)).FirstOrDefault();

            return main == null ? null : (main.Kind, plan!.PayDay);
        }

        /// <summary>The saving rate against the starting point and aim for the person's situation, in words.</summary>
        public static SavingAdvice Advise(SavingSituation situation, decimal? rate, string rateLabel, decimal? income, Currency currency)
        {
            decimal? Of(decimal? percent) => percent is { } p && income is { } i && i > 0 ? Money.Round(i * p / 100) : null;

            string text;

            if (situation.StartPercent == null)
                text = $"For {situation.Name.ToLowerInvariant()}, keeping a buffer matters more than a rate: {situation.Aim}. Emergency fund: {situation.EmergencyFund}.";
            else if (rate is not { } r)
                text = $"Once income is recorded, your saving rate shows here against a common starting point of {situation.Start} and a common aim of {situation.Aim}.";
            else if (r < situation.StartPercent)
                text = $"You saved {r:0.#}% {rateLabel.Replace("of income saved ", "of income ")}. A common starting point for {situation.Name.ToLowerInvariant()} is {situation.Start}, and a common aim {situation.Aim}.";
            else if (r < situation.AimPercent)
                text = $"You saved {r:0.#}%: past the common starting point of {situation.Start}, short of the common aim of {situation.Aim}.";
            else
                text = $"You saved {r:0.#}%, at or above the common aim of {situation.Aim}.";

            return new SavingAdvice(situation, rate, rateLabel, income, Of(situation.StartPercent), Of(situation.AimPercent), text, Tips.Guidance);
        }

        // ---------- "What if I saved more?" ----------

        /// <summary>
        /// The effect of saving <paramref name="extra"/> more a month: each
        /// goal's plan date by the same <see cref="GoalMath.Timelines"/> the
        /// Save view uses, and the plan lines the money could come from.
        /// Changes nothing.
        /// </summary>
        public async Task<WhatIfResponse> WhatIfAsync(decimal extra, DateOnly today)
        {
            extra = Money.Round(Math.Max(0, extra));
            var outlook = await OutlookAsync(today);
            var c = outlook.Currency;
            var month = outlook.Month;
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var appliesFrom = PlanMath.CycleOf(versions, today).End.AddDays(1);

            if (outlook.Planned is not { } planned)
            {
                return new WhatIfResponse(c, extra, null, null, null, null, [], [], extra, appliesFrom,
                    "Set up a plan first: saving more is worked out against your planned saving.");
            }

            var after = GoalMath.Timelines(outlook.States, planned + extra, outlook.Pace, outlook.PaceCycles, outlook.SetAside, c, today);
            var goals = GoalMath.Queue(outlook.States)
                .Select(g =>
                {
                    var was = outlook.Timelines.GetValueOrDefault(g.Id);
                    var now = after.GetValueOrDefault(g.Id);
                    int? sooner = was?.PlanDate is { } w && now?.PlanDate is { } n ? w.DayNumber - n.DayNumber : null;
                    return new WhatIfGoal(g.Id, g.Name, was?.PlanDate, now?.PlanDate, was?.PlanText ?? "No date", now?.PlanText ?? "No date", sooner);
                })
                .ToList();

            var groups = await _context.Categories.AsNoTracking().Select(x => new { x.Id, x.Kind, x.Group, x.Name }).ToListAsync();
            var groupOf = groups.ToDictionary(x => x.Id, x => CategoryGroups.Of(x.Kind, x.Group, x.Name));
            var (trims, notFound) = Trims(
                month.Lines.Where(l => l.LineId != null).Select(l => (l.LineId!.Value, l.Name, ReviewService.GroupOf(l, groupOf), l.Behaviour, l.Planned)),
                extra);

            var expected = month.Income.Expected;
            decimal? Rate(decimal saving) => expected > 0 ? Math.Round(saving / expected * 100, 1) : null;
            string M(decimal v) => Money.Format(v, c);

            var first = goals.FirstOrDefault();
            var text = extra <= 0
                ? $"Planned saving is {M(planned)} a month. Move the slider to see what saving more would do."
                : $"Saving {M(extra)} a month more makes planned saving {M(planned + extra)}." +
                  (first is { DaysSooner: > 0 } f ? $" {f.Name} would be reached about {Savings.Days(f.DaysSooner!.Value)} sooner ({f.NowText.Replace("About ", "about ")})." : "") +
                  (trims.Count > 0 ? $" It could come from {string.Join(" and ", trims.Select(t => $"{t.Name}, {M(t.Trim)}"))}." : "") +
                  (notFound > 0 ? $" {M(notFound)} of it has no wants line to come from." : "");

            return new WhatIfResponse(c, extra, planned, planned + extra, Rate(planned), Rate(planned + extra), goals, trims, notFound, appliesFrom, text);
        }

        /// <summary>
        /// Where extra saving could come from: wants lines first, then other
        /// lines, never fixed costs or needs, each in proportion to its plan
        /// and never below zero. What no line can give is "not found".
        /// </summary>
        public static (List<WhatIfTrim> Trims, decimal NotFound) Trims(
            IEnumerable<(int LineId, string Name, CategoryGroup? Group, PlanLineBehaviour Behaviour, decimal Planned)> lines, decimal extra)
        {
            var all = lines.Where(l => l.Planned > 0 && l.Behaviour != PlanLineBehaviour.Fixed).ToList();
            var trims = new List<WhatIfTrim>();
            var left = Money.Round(extra);

            foreach (var group in new[] { CategoryGroup.Wants, CategoryGroup.Other })
            {
                var pool = all.Where(l => l.Group == group).OrderByDescending(l => l.Planned).ThenBy(l => l.LineId).ToList();
                var room = pool.Sum(l => l.Planned);

                if (left <= 0 || room <= 0)
                    continue;

                var take = Math.Min(left, room);
                var given = 0m;

                for (var i = 0; i < pool.Count; i++)
                {
                    var share = i == pool.Count - 1 ? take - given : Money.Round(take * pool[i].Planned / room);
                    share = Math.Min(share, pool[i].Planned);

                    if (share > 0)
                        trims.Add(new WhatIfTrim(pool[i].LineId, pool[i].Name, pool[i].Planned, share));

                    given += share;
                }

                left -= given;
            }

            return (trims, Math.Max(0, left));
        }

        /// <summary>
        /// Apply: lowers the lines the extra comes from, from the cycle after
        /// the one running today, so planned saving goes up by what they give.
        /// </summary>
        public async Task<(ServiceResult Result, WhatIfResponse? WhatIf)> ApplyWhatIfAsync(decimal extra, DateOnly today)
        {
            var whatIf = await WhatIfAsync(extra, today);

            if (whatIf.PlannedSaving == null)
                return (ServiceResult.Refused(whatIf.Text), null);

            if (whatIf.Trims.Count == 0)
                return (ServiceResult.Refused("No wants line in the plan has room to give it. Change the plan in the editor instead."), null);

            var versions = await _plans.VersionsAsync();
            var plan = PlanMath.CycleOf(versions, today).Plan;
            var amounts = new Dictionary<string, decimal>();

            foreach (var t in whatIf.Trims)
            {
                if (plan?.Lines.FirstOrDefault(l => l.Id == t.LineId) is { } line)
                    amounts[PlanMath.Key(line)] = t.Planned - t.Trim;
            }

            var (result, from) = await _plans.SetFromNextCycleAsync(amounts, today);

            if (!result.Succeeded)
                return (result, null);

            var given = whatIf.Trims.Sum(t => t.Trim);
            var c = whatIf.Currency;

            return (ServiceResult.Ok($"From {from:d MMM yyyy} the plan saves {Money.Format(given, c)} a month more: " +
                $"{string.Join(", ", whatIf.Trims.Select(t => $"{t.Name} goes to {Money.Format(t.Planned - t.Trim, c)}"))}." +
                (whatIf.NotFound > 0 ? $" {Money.Format(whatIf.NotFound, c)} had no line to come from." : "")), whatIf);
        }

        private async Task<List<IncomeAllocationResponse>> AllocationsAsync(DateOnly cycleStart) =>
            (await _context.IncomeAllocations.AsNoTracking()
                .Include(a => a.GoalContribution).ThenInclude(c => c!.Goal)
                .Where(a => a.CycleStart == cycleStart)
                .OrderBy(a => a.CreatedAt)
                .ToListAsync())
            .Select(a => new IncomeAllocationResponse(
                a.Id, a.CycleStart, a.Amount, a.Currency, a.GoalContribution?.GoalId,
                a.GoalContribution?.Goal?.Name ?? "Buffer", a.GoalContributionId, a.CreatedAt))
            .ToList();

        /// <summary>
        /// Places some of this cycle's extra income: towards a goal, as a
        /// contribution (with a transfer into its account when one is
        /// named), or left as buffer. No more than is still to place.
        /// </summary>
        public async Task<(ServiceResult Result, int? Id)> AllocateAsync(IncomeAllocationRequest request, DateOnly today)
        {
            var month = await _plans.MonthAsync(today, today);

            if (!month.HasPlan)
                return (ServiceResult.Refused("Extra income is what comes beyond your plan's income. Set up a plan first."), null);

            var amount = Money.Round(request.Amount);
            string M(decimal v) => Money.Format(v, month.Currency);

            if (amount <= 0)
                return (ServiceResult.Refused("Enter an amount above zero."), null);

            var allocated = await _context.IncomeAllocations.Where(a => a.CycleStart == month.CycleStart).SumAsync(a => (decimal?)a.Amount) ?? 0;
            var available = Math.Max(0, month.Income.Extra - allocated);

            if (amount > available)
            {
                return (ServiceResult.Refused(available <= 0
                    ? "There is no extra income left to place this cycle."
                    : $"{M(available)} of extra income is left to place this cycle, so that is the most."), null);
            }

            var allocation = new IncomeAllocation { CycleStart = month.CycleStart, Amount = amount, Currency = month.Currency };
            string message;

            if (request.GoalId is { } goalId)
            {
                var goal = await _context.SavingsGoals.FirstOrDefaultAsync(g => g.Id == goalId);

                if (goal == null)
                    return (ServiceResult.Refused("Pick one of your goals."), null);

                if (goal.Status is GoalStatus.Cancelled or GoalStatus.Achieved)
                    return (ServiceResult.Refused($"{goal.Name} is not taking money now."), null);

                if (goal.Currency != month.Currency)
                    return (ServiceResult.Refused($"{goal.Name} is in {goal.Currency} and the plan is in {month.Currency}. Put the money towards it from the goal's page instead."), null);

                var (contribution, error) = await _goals.PrepareAsync(goal, new ContributionFormViewModel
                {
                    Date = request.Date ?? today,
                    Amount = amount,
                    OtherAccountId = request.FromAccountId,
                    Notes = "Extra income"
                });

                if (contribution == null)
                    return (ServiceResult.Refused(error!), null);

                allocation.GoalContribution = contribution;
                message = $"{M(amount)} of extra income put towards {goal.Name}." + (goal.Status == GoalStatus.Achieved ? " Goal reached!" : "");
            }
            else
            {
                message = $"{M(amount)} of extra income left as buffer for this cycle.";
            }

            _context.IncomeAllocations.Add(allocation);
            await _context.SaveChangesAsync();

            return (ServiceResult.Ok(message), allocation.Id);
        }

        /// <summary>Takes a placement back while its cycle runs, with the contribution and transfer it made.</summary>
        public async Task<ServiceResult> UndoAllocationAsync(int id, DateOnly today)
        {
            var allocation = await _context.IncomeAllocations
                .Include(a => a.GoalContribution).ThenInclude(c => c!.Transactions)
                .Include(a => a.GoalContribution).ThenInclude(c => c!.Goal)
                .FirstOrDefaultAsync(a => a.Id == id);

            if (allocation == null)
                return ServiceResult.Missing();

            var month = await _plans.MonthAsync(today, today);

            if (month.CycleStart != allocation.CycleStart)
                return ServiceResult.Refused("That cycle has ended, so what was placed then stays as it was.");

            if (allocation.GoalContribution is { } c)
            {
                _context.Transactions.RemoveRange(c.Transactions);
                _context.GoalContributions.Remove(c);

                if (c.Goal is { Status: GoalStatus.Achieved } g && await _goals.SavedAsync(g.Id) - c.Amount < g.TargetAmount)
                    g.Status = GoalStatus.Active;
            }

            _context.IncomeAllocations.Remove(allocation);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok("Undone. The extra income is free to place again.");
        }
    }

    internal sealed class SplitRefused(ServiceResult result) : Exception(result.Message)
    {
        public ServiceResult Result { get; } = result;
    }
}
