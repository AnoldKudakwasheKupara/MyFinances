using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.ViewModels;

namespace MyFinances.Services
{
    /// <summary>
    /// What covered an overspend (section 4.18 of the improvement plan).
    /// When an entry takes a line past its ceiling (or past its plan, with
    /// no ceiling), the person may say what paid for the extra: another
    /// line with room (a move, as in Phase 3), the emergency fund or another
    /// goal (a withdrawal from it, so its balance stays true), the next
    /// cycle's plan (borrowed from that cycle's same line), or nothing at
    /// all ("leave it over"). Each choice but the last is a drawdown. A
    /// drawdown never blocks an entry: it only makes the cover visible. One
    /// from a goal can be put back later, which restores the goal.
    /// </summary>
    public class DrawdownService
    {
        private readonly ApplicationDbContext _context;
        private readonly PlanService _plans;
        private readonly GoalService _goals;
        private readonly CurrencyService _currency;

        public DrawdownService(ApplicationDbContext context, PlanService plans, GoalService goals, CurrencyService currency)
        {
            _context = context;
            _plans = plans;
            _goals = goals;
            _currency = currency;
        }

        // ---------- The offer ----------

        /// <summary>
        /// The note after saving an expense, with the offer to cover its
        /// extra when it took its line past the limit (or the covers it
        /// already has).
        /// </summary>
        public async Task<PlanEntryEffect?> EffectAsync(int? transactionId, Guid? clientId, DateOnly today)
        {
            var effect = await _plans.EffectAsync(transactionId, clientId, today);

            if (effect?.LineId == null)
                return effect;

            var offer = await OfferAsync(effect.TransactionId, null, today);

            return offer != null && (offer.Extra > 0 || offer.Existing.Count > 0) ? effect with { Cover = offer } : effect;
        }

        /// <summary>
        /// "Cover the extra $50.00 from:" for an entry, with the choices it
        /// has. Null for anything but an expense on a line of the plan.
        /// Extra is 0 when nothing is left to cover; Existing lists what
        /// already covers it.
        /// </summary>
        public async Task<CoverOffer?> OfferAsync(int? transactionId, Guid? clientId, DateOnly today)
        {
            if (transactionId == null && clientId == null)
                return null;

            var t = await _context.Transactions
                .AsNoTracking()
                .Include(x => x.Category)
                .FirstOrDefaultAsync(x => transactionId != null ? x.Id == transactionId : x.ClientId == clientId);

            if (t == null || t.Type != TransactionType.Expense)
                return null;

            var versions = await _plans.VersionsAsync();
            var cycle = PlanMath.CycleOf(versions, t.Date);

            if (cycle.Plan == null)
                return null;

            var plan = cycle.Plan;
            var group = t.Category == null ? null : CategoryGroups.Of(t.Category.Kind, t.Category.Group, t.Category.Name);
            var lineId = PlanMath.LineFor(plan, t.CategoryId, group, t.SpenderId, t.CounterpartyId, PlanMath.TextOf(t.Description, t.Category?.Name));

            if (lineId == null)
                return null;

            var month = await _plans.MonthAsync(t.Date, today);
            var line = month.Lines.FirstOrDefault(l => l.LineId == lineId);

            if (line == null)
                return null;

            var currency = month.Currency;
            var rates = await _currency.LoadAsync();
            string M(decimal v) => Money.Format(v, currency);

            var entry = new PlanEntry(t.Id, t.Date, t.Type, t.Amount, t.Currency, t.ReportingCurrency, t.ReportingAmount, t.Description,
                t.CategoryId, group, t.SpenderId, t.CounterpartyId);
            var entryAmount = PlanMath.Convert(entry, currency, rates) ?? 0;
            var running = PlanMath.CycleOf(versions, today).Start;
            var existing = await ListAsync(_context, d => d.TransactionId == t.Id, running);
            var extra = Money.Round(Math.Max(0, Math.Min(entryAmount - existing.Sum(d => d.Amount), PlanMath.Uncovered(line))));

            if (extra <= 0)
            {
                return new CoverOffer(t.Id, lineId, line.Name, 0, currency,
                    existing.Count > 0 ? $"The extra on {line.Name} is covered." : $"{line.Name} is within its limit.",
                    [], null, [], false, null, existing);
            }

            // Another line with room: a move, only while the cycle runs.
            var lines = month.IsCurrent
                ? month.Lines
                    .Where(l => l.LineId != null && l.LineId != lineId && l.Left >= 0.01m)
                    .OrderByDescending(l => l.Left)
                    .Select(l => new CoverLineOption(l.LineId!.Value, l.Name, l.Left))
                    .ToList()
                : [];

            // Goals with money in them, in the plan currency.
            var states = await GoalService.StatesAsync(_context, currency, rates, today);
            var (essentials, _) = await _plans.EssentialsAsync(today);
            var planned = month.Saving.Planned;

            CoverGoalOption Option(GoalState g)
            {
                var covers = Math.Min(extra, g.Saved);
                return new CoverGoalOption(g.Id, g.Name, g.Saved, covers, Savings.DaysOf(covers, planned),
                    g.Kind == GoalKind.Emergency ? GoalMath.MonthsOfCover(g.Saved - covers, essentials) : null);
            }

            var holding = states
                .Where(g => g.Status != GoalStatus.Cancelled && g.Currency == currency && g.Saved > 0)
                .ToList();
            var emergency = holding.FirstOrDefault(g => g.Kind == GoalKind.Emergency);

            // The next cycle's plan, when it has the same line.
            var key = PlanMath.Key(plan.Lines.First(l => l.Id == lineId));
            var next = PlanMath.CycleOf(versions, cycle.End.AddDays(1));
            var canBorrow = month.IsCurrent && next.Plan != null && next.Plan.Lines.Any(l => !PlanMath.IsSubLine(l) && PlanMath.Key(l) == key);

            return new CoverOffer(
                t.Id,
                lineId,
                line.Name,
                extra,
                currency,
                $"Cover the extra {M(extra)} from:",
                lines,
                emergency == null ? null : Option(emergency),
                holding.Where(g => g != emergency).Select(Option).ToList(),
                canBorrow,
                canBorrow ? next.Start : null,
                existing);
        }

        // ---------- Covering ----------

        /// <summary>
        /// Covers some or all of an entry's extra from the choice made. Leave
        /// it over records nothing. Never more than the extra, a line's room
        /// or a goal's balance.
        /// </summary>
        public async Task<(ServiceResult Result, int? Id)> CoverAsync(CoverRequest request, DateOnly today)
        {
            var offer = await OfferAsync(request.TransactionId, request.ClientId, today);

            if (offer == null)
                return (ServiceResult.Refused("This entry is not on a line of the plan, so there is nothing to cover."), null);

            string M(decimal v) => Money.Format(v, offer.Currency);

            if (request.Choice == CoverChoice.LeaveOver)
                return (ServiceResult.Ok(offer.Extra > 0 ? $"Left over. {offer.Line} shows the extra {M(offer.Extra)} as over." : "Nothing was changed."), null);

            if (offer.Extra <= 0)
                return (ServiceResult.Refused($"The extra on {offer.Line} is already covered."), null);

            var amount = Money.Round(request.Amount ?? offer.Extra);

            if (amount <= 0)
                return (ServiceResult.Refused("Enter an amount above zero."), null);

            if (amount > offer.Extra)
                return (ServiceResult.Refused($"The extra is {M(offer.Extra)}, so that is the most to cover."), null);

            var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

            if (reason?.Length > Covers.MaxReason)
                return (ServiceResult.Refused($"Keep the reason to {Covers.MaxReason} characters."), null);

            var t = await _context.Transactions.AsNoTracking().FirstAsync(x => x.Id == offer.TransactionId);
            var versions = await _plans.VersionsAsync();
            var cycle = PlanMath.CycleOf(versions, t.Date);
            var key = PlanMath.Key(cycle.Plan!.Lines.First(l => l.Id == offer.LineId));

            var drawdown = new Drawdown
            {
                TransactionId = t.Id,
                CycleStart = cycle.Start,
                LineKey = key,
                LineName = Clip(offer.Line),
                Amount = amount,
                Currency = offer.Currency,
                Reason = reason
            };

            string message;

            switch (request.Choice)
            {
                case CoverChoice.Line:
                {
                    var from = offer.Lines.FirstOrDefault(l => l.LineId == request.LineId);

                    if (from == null)
                        return (ServiceResult.Refused("Pick a line with room left this cycle."), null);

                    if (amount > from.Room)
                        return (ServiceResult.Refused($"{from.Name} has {M(from.Room)} left this cycle, so that is the most it can give."), null);

                    var (moved, adjustmentId) = await _plans.MoveAsync(new PlanMoveRequest
                    {
                        Date = t.Date,
                        FromLineId = from.LineId,
                        ToLineId = offer.LineId,
                        Amount = amount,
                        Notes = Clip($"Covers {t.Description}", 500)
                    }, today);

                    if (!moved.Succeeded)
                        return (moved, null);

                    drawdown.Source = DrawdownSource.Line;
                    drawdown.AdjustmentId = adjustmentId;
                    drawdown.FromLine = Clip(from.Name);
                    message = $"{M(amount)} moved from {from.Name} to {offer.Line} for this cycle. {offer.Line} is no longer over.";
                    break;
                }

                case CoverChoice.EmergencyFund:
                case CoverChoice.Goal:
                {
                    var option = request.Choice == CoverChoice.EmergencyFund
                        ? offer.Emergency
                        : offer.Goals.Concat(offer.Emergency == null ? Array.Empty<CoverGoalOption>() : new[] { offer.Emergency }).FirstOrDefault(g => g.GoalId == request.GoalId);

                    if (option == null)
                    {
                        return (ServiceResult.Refused(request.Choice == CoverChoice.EmergencyFund
                            ? "There is no money in an emergency fund in the plan's currency to cover this."
                            : "Pick a goal with money in it, in the plan's currency."), null);
                    }

                    if (amount > option.Balance)
                        return (ServiceResult.Refused($"{option.Name} holds {M(option.Balance)}, so that is the most it can cover."), null);

                    var goal = await _context.SavingsGoals.FirstAsync(g => g.Id == option.GoalId);
                    var (withdrawal, error) = await _goals.PrepareAsync(goal, new ContributionFormViewModel
                    {
                        Date = t.Date,
                        Amount = amount,
                        Withdraw = true,
                        Notes = Clip($"Covered {offer.Line}: {t.Description}", 500)
                    });

                    if (withdrawal == null)
                        return (ServiceResult.Refused(error!), null);

                    drawdown.Source = DrawdownSource.Goal;
                    drawdown.Goal = goal;
                    drawdown.GoalContribution = withdrawal;

                    var days = Savings.DaysOf(amount, (await _plans.MonthAsync(today, today)).Saving.Planned);
                    message = $"{M(amount)} taken from {goal.Name} to cover {offer.Line}.";

                    if (days is { } d)
                        message += $" {goal.Name} is now about {Savings.Days(d)} further away (an estimate).";

                    if (goal.Kind == GoalKind.Emergency && option.MonthsOfCoverAfter is { } cover)
                        message += $" It now covers {cover:0.#} {(cover == 1 ? "month" : "months")} of essentials.";

                    break;
                }

                case CoverChoice.NextCycle:
                {
                    if (!offer.CanBorrow || offer.NextCycleStart == null)
                        return (ServiceResult.Refused($"The next cycle's plan has no {offer.Line} line to borrow from."), null);

                    drawdown.Source = DrawdownSource.NextCycle;
                    drawdown.NextCycleStart = offer.NextCycleStart;
                    message = $"{M(amount)} borrowed from next cycle's {offer.Line}. That cycle's {offer.Line} plans {M(amount)} less.";
                    break;
                }

                default:
                    return (ServiceResult.Refused("Pick where the extra came from."), null);
            }

            _context.Drawdowns.Add(drawdown);
            await _context.SaveChangesAsync();

            return (ServiceResult.Ok(message), drawdown.Id);
        }

        /// <summary>Puts money drawn from a goal back ("Put 50 back"): a contribution of the same amount, which restores the goal.</summary>
        public async Task<ServiceResult> RepayAsync(int id, DateOnly today)
        {
            var drawdown = await _context.Drawdowns.Include(d => d.Goal).FirstOrDefaultAsync(d => d.Id == id);

            if (drawdown == null)
                return ServiceResult.Missing();

            if (drawdown.Source != DrawdownSource.Goal || drawdown.Goal == null)
                return ServiceResult.Refused("Only money taken from a goal is put back. A move or a borrow is taken back instead.");

            if (drawdown.RepaidOn is { } on)
                return ServiceResult.Refused($"This was put back on {on:d MMM yyyy}.");

            if (drawdown.Goal.Status == GoalStatus.Cancelled)
                return ServiceResult.Refused($"{drawdown.Goal.Name} is cancelled, so nothing goes back into it.");

            var (contribution, error) = await _goals.PrepareAsync(drawdown.Goal, new ContributionFormViewModel
            {
                Date = today,
                Amount = drawdown.Amount,
                Notes = Clip($"Put back: {drawdown.LineName}", 500)
            });

            if (contribution == null)
                return ServiceResult.Refused(error!);

            drawdown.RepaidOn = today;
            drawdown.RepaidContribution = contribution;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{Money.Format(drawdown.Amount, drawdown.Currency)} put back into {drawdown.Goal.Name}.");
        }

        /// <summary>
        /// Takes a cover back: a goal gets its money back (the withdrawal, and
        /// any put-back, go), a move is undone and a borrow returned, these two
        /// only while the entry's cycle runs. The line shows the extra again.
        /// </summary>
        public async Task<ServiceResult> UndoAsync(int id, DateOnly today)
        {
            var drawdown = await _context.Drawdowns
                .Include(d => d.GoalContribution)
                .Include(d => d.RepaidContribution)
                .Include(d => d.Adjustment)
                .Include(d => d.Goal)
                .FirstOrDefaultAsync(d => d.Id == id);

            if (drawdown == null)
                return ServiceResult.Missing();

            if (drawdown.Source != DrawdownSource.Goal)
            {
                var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();

                if (PlanMath.CycleOf(versions, today).Start != drawdown.CycleStart)
                    return ServiceResult.Refused("That cycle has ended, so what covered it stays as it was.");

                if (drawdown.Adjustment != null)
                    _context.PlanAdjustments.Remove(drawdown.Adjustment);
            }

            if (drawdown.RepaidContribution != null)
                _context.GoalContributions.Remove(drawdown.RepaidContribution);

            if (drawdown.GoalContribution != null)
                _context.GoalContributions.Remove(drawdown.GoalContribution);

            _context.Drawdowns.Remove(drawdown);
            await _context.SaveChangesAsync();

            if (drawdown.Goal is { Status: GoalStatus.Active } goal && await _goals.SavedAsync(goal.Id) >= goal.TargetAmount && goal.TargetAmount > 0)
            {
                goal.Status = GoalStatus.Achieved;
                await _context.SaveChangesAsync();
            }

            return ServiceResult.Ok($"Taken back. {drawdown.LineName} shows the extra as over again.");
        }

        // ---------- Lists ----------

        public async Task<List<DrawdownResponse>> ForGoalAsync(int goalId) =>
            await ListAsync(_context, d => d.GoalId == goalId, await RunningStartAsync());

        public async Task<List<DrawdownResponse>> ForTransactionAsync(int transactionId) =>
            await ListAsync(_context, d => d.TransactionId == transactionId, await RunningStartAsync());

        private async Task<DateOnly> RunningStartAsync()
        {
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            return PlanMath.CycleOf(versions, UserPreferences.Today).Start;
        }

        /// <summary>Drawdowns matching a filter, newest first, in words. <paramref name="running"/> is the start of the cycle running today.</summary>
        public static async Task<List<DrawdownResponse>> ListAsync(ApplicationDbContext context, System.Linq.Expressions.Expression<Func<Drawdown, bool>> filter, DateOnly running)
        {
            var rows = await context.Drawdowns
                .AsNoTracking()
                .Where(filter)
                .Select(d => new
                {
                    d.Id,
                    Date = d.Transaction!.Date,
                    d.TransactionId,
                    Entry = d.Transaction.Description,
                    d.Source,
                    d.LineName,
                    d.FromLine,
                    d.GoalId,
                    Goal = d.Goal != null ? d.Goal.Name : null,
                    d.Amount,
                    d.Currency,
                    d.Reason,
                    d.RepaidOn,
                    d.GoalContributionId,
                    d.CycleStart
                })
                .OrderByDescending(d => d.Date)
                .ThenByDescending(d => d.Id)
                .ToListAsync();

            return rows.Select(d =>
            {
                var amount = Money.Format(d.Amount, d.Currency);
                var from = d.Source switch
                {
                    DrawdownSource.Goal => d.Goal ?? "A goal",
                    DrawdownSource.NextCycle => "Next cycle's plan",
                    _ => d.FromLine ?? "Another line"
                };
                var text = d.Source switch
                {
                    DrawdownSource.Goal => $"{amount} from {from} covered {d.LineName}" + (d.RepaidOn is { } r ? $"; put back {r:d MMM yyyy}." : "."),
                    DrawdownSource.NextCycle => $"{amount} borrowed from next cycle's {d.LineName}.",
                    _ => $"{amount} moved from {from} to {d.LineName}."
                };

                return new DrawdownResponse(
                    d.Id, d.Date, d.TransactionId, d.Entry, d.Source, d.LineName, from, d.GoalId, d.Amount, d.Currency, d.Reason, d.RepaidOn,
                    d.Source == DrawdownSource.Goal && d.RepaidOn == null && d.GoalContributionId != null,
                    d.Source == DrawdownSource.Goal || d.CycleStart == running,
                    text);
            }).ToList();
        }

        // ---------- For the watch list (Phase 7) ----------

        /// <summary>
        /// Savings used to cover spending, per cycle for the last
        /// <paramref name="cycles"/> cycles up to today (oldest first), how
        /// many cycles in a row up to now had a drawdown from a goal, the
        /// total drawn this year, and the emergency fund's months of cover.
        /// </summary>
        public async Task<SavingsWatchData> WatchAsync(DateOnly today, int cycles = 12)
        {
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var list = new List<PlanCycle>();
            var cycle = PlanMath.CycleOf(versions, today);

            for (var i = 0; i < cycles; i++)
            {
                list.Insert(0, cycle);
                cycle = PlanMath.CycleOf(versions, cycle.Start.AddDays(-1));
            }

            var currency = PlanMath.CycleOf(versions, today).Plan?.Currency
                ?? (await _context.UserSettings.AsNoTracking().FirstOrDefaultAsync())?.ReportingCurrency
                ?? Currency.USD;

            var drawn = await _context.Drawdowns.AsNoTracking()
                .Where(d => d.Source == DrawdownSource.Goal)
                .Select(d => new { d.CycleStart, d.Amount, d.Currency, d.RepaidOn })
                .ToListAsync();

            var perCycle = list
                .Select(c =>
                {
                    var mine = drawn.Where(d => d.CycleStart >= c.Start && d.CycleStart <= c.End && d.Currency == currency).ToList();
                    return new DrawdownCycle(c.Start, c.End, mine.Count, mine.Sum(d => d.Amount), mine.Where(d => d.RepaidOn != null).Sum(d => d.Amount));
                })
                .ToList();

            var inARow = 0;

            for (var i = perCycle.Count - 1; i >= 0 && perCycle[i].Count > 0; i--)
                inARow++;

            var rates = await _currency.LoadAsync();
            var states = await GoalService.StatesAsync(_context, currency, rates, today);
            var fund = states.FirstOrDefault(g => g.Kind == GoalKind.Emergency && g.Status != GoalStatus.Cancelled);
            var coverMonths = fund == null ? Savings.DefaultCoverMonths
                : await _context.SavingsGoals.Where(g => g.Id == fund.Id).Select(g => g.CoverMonths).FirstOrDefaultAsync() ?? Savings.DefaultCoverMonths;
            var (essentials, _) = await _plans.EssentialsAsync(today);
            decimal? saved = fund == null ? null : fund.Currency == currency ? fund.Saved : rates.Convert(fund.Saved, fund.Currency, currency, today);

            return new SavingsWatchData(
                currency,
                perCycle,
                inARow,
                drawn.Where(d => d.CycleStart.Year == today.Year && d.Currency == currency).Sum(d => d.Amount),
                saved is { } s ? GoalMath.MonthsOfCover(s, essentials) : null,
                coverMonths);
        }

        private static string Clip(string text, int max = 120) => text.Length <= max ? text : text[..max];
    }
}
