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
            var extra = await ExtraAsync(outlook.Month);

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
                start);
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

        private async Task<ExtraIncomeOffer?> ExtraAsync(PlanMonthResponse month)
        {
            if (!month.HasPlan || !month.IsCurrent)
                return null;

            var allocations = await AllocationsAsync(month.CycleStart);
            var allocated = allocations.Sum(a => a.Amount);

            if (month.Income.Extra <= 0 && allocations.Count == 0)
                return null;

            return new ExtraIncomeOffer(month.CycleStart, month.Currency, month.Income.Extra, allocated, Math.Max(0, month.Income.Extra - allocated), allocations);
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
}
