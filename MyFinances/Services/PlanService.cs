using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// The monthly plan: its versions, saving a change from this cycle or
    /// the next, a first plan made from budgets, and the month view.
    /// Every figure comes from <see cref="PlanMath"/>, so the website,
    /// the app and the reports show the same numbers.
    /// </summary>
    public class PlanService
    {
        /// <summary>How many cycles back a rollover is followed.</summary>
        public const int RolloverDepth = 12;

        private const string FromBudgetsNote = "Made from your budgets.";

        private readonly ApplicationDbContext _context;
        private readonly CurrencyService _currency;
        private readonly UserPreferences _preferences;
        private readonly CounterpartyService _counterparties;
        private readonly ArrangementService _arrangements;

        public PlanService(
            ApplicationDbContext context,
            CurrencyService currency,
            UserPreferences preferences,
            CounterpartyService counterparties,
            ArrangementService arrangements)
        {
            _context = context;
            _currency = currency;
            _preferences = preferences;
            _counterparties = counterparties;
            _arrangements = arrangements;
        }

        // ---------- Versions ----------

        /// <summary>Every version with its incomes and lines, oldest first.</summary>
        public Task<List<Plan>> VersionsAsync() =>
            _context.Plans
                .AsNoTracking()
                .AsSplitQuery()
                .Include(p => p.Incomes).ThenInclude(i => i.Source)
                .Include(p => p.Lines).ThenInclude(l => l.Category)
                .Include(p => p.Lines).ThenInclude(l => l.Member)
                .Include(p => p.Lines).ThenInclude(l => l.Counterparty)
                .OrderBy(p => p.EffectiveFrom)
                .ToListAsync();

        public async Task<PlansResponse> OverviewAsync(DateOnly today)
        {
            var versions = await VersionsAsync();
            var rates = await _currency.LoadAsync();
            var cycle = PlanMath.CycleOf(versions, today);
            var nextStart = cycle.End.AddDays(1);

            var current = cycle.Plan ?? versions.FirstOrDefault(v => v.EffectiveFrom > today);

            return new PlansResponse(
                current == null ? null : Map(current, versions, rates, today),
                versions
                    .OrderByDescending(v => v.EffectiveFrom)
                    .Select(v => new PlanVersionResponse(
                        v.Id, v.Name, v.EffectiveFrom, EndOf(v, versions), v == cycle.Plan, v.EffectiveFrom >= cycle.Start))
                    .ToList(),
                cycle.Start,
                cycle.End,
                nextStart,
                await _context.Budgets.AnyAsync());
        }

        public async Task<PlanResponse?> GetAsync(int id, DateOnly today)
        {
            var versions = await VersionsAsync();
            var plan = versions.FirstOrDefault(v => v.Id == id);

            return plan == null ? null : Map(plan, versions, await _currency.LoadAsync(), today);
        }

        private static DateOnly? EndOf(Plan plan, IReadOnlyList<Plan> versions) =>
            versions.FirstOrDefault(v => v.EffectiveFrom > plan.EffectiveFrom)?.EffectiveFrom.AddDays(-1);

        private static PlanResponse Map(Plan plan, IReadOnlyList<Plan> versions, RateBook rates, DateOnly today)
        {
            var on = plan.EffectiveFrom > today ? plan.EffectiveFrom : today;
            var (perIncome, guaranteed) = PlanMath.Incomes(plan, rates, on);
            var incomes = plan.Incomes.OrderBy(i => i.SortOrder).ToList();

            var lines = plan.Lines
                .OrderBy(l => l.SortOrder)
                .Select(l => new PlanLineResponse(
                    l.Id,
                    PlanMath.Name(l),
                    PlanMath.Icon(l),
                    l.CategoryId,
                    l.Group,
                    l.MemberId,
                    l.Mode,
                    l.Value,
                    l.PlanIncomeId?.ToString(),
                    l.Behaviour,
                    l.Rollover,
                    l.Ceiling,
                    l.Notes,
                    l.SortOrder,
                    PlanMath.IsSubLine(l) ? Money.Round(l.Value) : PlanMath.Amount(l, plan, perIncome, guaranteed),
                    l.Name,
                    l.Id.ToString(),
                    l.ParentId?.ToString(),
                    l.CounterpartyId,
                    l.Counterparty?.Name))
                .ToList();

            // Sub-lines share their parent's amount: only the parents count.
            var total = lines.Where(l => l.ParentKey == null).Sum(l => l.Amount);

            return new PlanResponse(
                plan.Id,
                plan.Name,
                plan.EffectiveFrom,
                EndOf(plan, versions),
                plan.PayDay,
                plan.Currency,
                plan.Notes,
                incomes.Select(i => new PlanIncomeResponse(
                    i.Id,
                    i.Id.ToString(),
                    i.CounterpartyId,
                    i.Source?.Name ?? "A source",
                    i.ExpectedAmount,
                    i.Currency,
                    IncomeKinds.Legacy(i.Frequency),
                    i.IsGuaranteed,
                    IncomeKinds.Monthly(i.ExpectedAmount, i.Frequency, i.IsGuaranteed, i.LowestUsualAmount),
                    i.Kind,
                    i.Frequency,
                    i.LowestUsualAmount,
                    IncomeKinds.IsCounted(i.IsGuaranteed, i.Frequency))).ToList(),
                lines,
                guaranteed,
                total,
                plan.Incomes.Any(i => IncomeKinds.IsCounted(i.IsGuaranteed, i.Frequency)) ? guaranteed - total : null,
                perIncome
                    .Where(p => p.Value == null)
                    .Select(p => $"{p.Key.Source?.Name ?? "An income"} is in {p.Key.Currency}, with no rate to {plan.Currency}, so it is left out.")
                    .ToList(),
                plan.FirstCycleEnd);
        }

        // ---------- Saving ----------

        /// <summary>
        /// Saves the plan from the cycle running today or the next one. A
        /// version already starting then is changed; otherwise a new one
        /// starts there and the one before stops the day before.
        /// </summary>
        public async Task<(ServiceResult Result, int? Id)> SaveAsync(PlanRequest request, DateOnly today)
        {
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var payDay = request.PayDay;

            DateOnly from;

            if (request.From == PlanStart.OnDate)
            {
                if (request.StartDate is not { } chosen)
                    return (ServiceResult.Refused("Pick the date the plan starts."), null);

                // Cycles already running or gone keep the plan they had, so a date can start no earlier than this cycle.
                var floor = versions.Count == 0 ? today.AddYears(-1) : PlanMath.CycleOf(versions, today).Start;

                if (chosen < floor)
                    return (ServiceResult.Refused($"The plan cannot start before {floor:d MMM yyyy}: earlier cycles keep the plan they had."), null);

                if (chosen > today.AddYears(1))
                    return (ServiceResult.Refused("Pick a start date within the next year."), null);

                from = chosen;
            }
            else if (versions.Count == 0)
            {
                var (start, end) = Plans.Cycle(today, payDay);
                from = request.From == PlanStart.NextCycle ? end.AddDays(1) : start;
            }
            else
            {
                var cycle = PlanMath.CycleOf(versions, today);
                from = request.From == PlanStart.NextCycle ? cycle.End.AddDays(1) : cycle.Start;
            }

            // A custom end belongs to a plan that starts now or on a chosen day, not to the next cycle.
            var firstEnd = request.From == PlanStart.NextCycle ? null : request.FirstCycleEnd;

            if (firstEnd is { } last)
            {
                if (last < from)
                    return (ServiceResult.Refused($"The cycle cannot end before it starts on {from:d MMM yyyy}."), null);

                if (last > from.AddDays(92))
                    return (ServiceResult.Refused("A cycle can run for up to about three months. Pick an earlier end date."), null);
            }

            // A later version that starts inside this cycle would cut it short: it moves to start the day after the cycle ends.
            var inside = firstEnd is { } stop
                ? versions.Where(v => v.EffectiveFrom > from && v.EffectiveFrom <= stop).ToList()
                : [];

            if (inside.Count > 1)
                return (ServiceResult.Refused("More than one later version starts inside this cycle. Remove the extra ones first, or pick an earlier end date."), null);

            if (inside.Count == 1 && versions.Any(v => v.EffectiveFrom == firstEnd!.Value.AddDays(1)))
                return (ServiceResult.Refused($"Another version already starts on {firstEnd!.Value.AddDays(1):d MMM yyyy}. Remove it first, or pick another end date."), null);

            var existing = versions.FirstOrDefault(v => v.EffectiveFrom == from);
            var written = await WriteAsync(existing?.Id, from, request, firstEnd);

            if (written.Result.Succeeded && inside.Count == 1)
            {
                var later = await _context.Plans.FirstAsync(p => p.Id == inside[0].Id);
                later.EffectiveFrom = firstEnd!.Value.AddDays(1);
                await _context.SaveChangesAsync();
            }

            return written;
        }

        /// <summary>
        /// Changes one version as it is. Only a version that has not run a
        /// cycle before this one may change: past cycles never do.
        /// </summary>
        public async Task<(ServiceResult Result, int? Id)> UpdateAsync(int id, PlanRequest request, DateOnly today)
        {
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var plan = versions.FirstOrDefault(v => v.Id == id);

            if (plan == null)
                return (ServiceResult.Missing(), null);

            var cycle = PlanMath.CycleOf(versions, today);

            if (plan.EffectiveFrom < cycle.Start)
                return (ServiceResult.Refused("This version has already planned past cycles, which stay as they were. Save your changes from this cycle or the next instead."), null);

            return await WriteAsync(id, plan.EffectiveFrom, request, request.FirstCycleEnd is { } e && e >= plan.EffectiveFrom ? e : null);
        }

        /// <summary>Removes a version that has not run a cycle before this one; the one before carries on.</summary>
        public async Task<ServiceResult> DeleteAsync(int id, DateOnly today)
        {
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var plan = versions.FirstOrDefault(v => v.Id == id);

            if (plan == null)
                return ServiceResult.Missing();

            var cycle = PlanMath.CycleOf(versions, today);

            if (plan.EffectiveFrom < cycle.Start)
                return ServiceResult.Refused("This version planned past cycles, which stay as they were. Save a new version from this cycle or the next instead.");

            var tracked = await _context.Plans.Include(p => p.Lines).Include(p => p.Incomes).FirstAsync(p => p.Id == id);

            // Lines first: a percent line points at an income of the same plan.
            _context.PlanLines.RemoveRange(tracked.Lines);
            await _context.SaveChangesAsync();
            _context.Plans.Remove(tracked);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"The plan starting {plan.EffectiveFrom:d MMM yyyy} was removed.");
        }

        private async Task<(ServiceResult Result, int? Id)> WriteAsync(int? id, DateOnly from, PlanRequest request, DateOnly? firstCycleEnd = null)
        {
            var settings = await _preferences.GetAsync();
            var name = Counterparties.Clean(request.Name);

            if (name.Length == 0)
                name = "My plan";

            if (name.Length > Plans.MaxName)
                return (ServiceResult.Refused($"Keep the name to {Plans.MaxName} characters."), null);

            if (request.PayDay is < 1 or > 28)
                return (ServiceResult.Refused("Pick a payday from the 1st to the 28th."), null);

            if (request.Incomes.Count > Plans.MaxIncomes)
                return (ServiceResult.Refused($"A plan can have up to {Plans.MaxIncomes} incomes."), null);

            if (request.Lines.Count > Plans.MaxLines)
                return (ServiceResult.Refused($"A plan can have up to {Plans.MaxLines} lines."), null);

            var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

            if (notes?.Length > 500)
                return (ServiceResult.Refused("Keep the notes to 500 characters."), null);

            // Incomes. An older app sends no kind, real frequency or lowest
            // amount: each income keeps what the plan had for the same payer.
            var stored = await StoredIncomesAsync(id, from);
            var incomes = new List<PlanIncome>();
            var byKey = new Dictionary<string, PlanIncome>(StringComparer.Ordinal);

            for (var i = 0; i < request.Incomes.Count; i++)
            {
                var r = request.Incomes[i];

                if (r.ExpectedAmount < 0)
                    return (ServiceResult.Refused("Expected income cannot be below zero."), null);

                if (r.LowestUsualAmount < 0)
                    return (ServiceResult.Refused("The lowest usual amount cannot be below zero."), null);

                var (party, error) = await _counterparties.ResolveAsync(r.CounterpartyId, r.Source);

                if (error != null)
                    return (ServiceResult.Refused(error), null);

                if (party == null)
                    return (ServiceResult.Refused("Say who each income comes from."), null);

                var old = party.Id == 0 ? null : stored.FirstOrDefault(s => s.CounterpartyId == party.Id);

                if (old != null)
                    stored.Remove(old);

                var howOften = r.HowOften
                    ?? (old != null && IncomeKinds.Legacy(old.Frequency) == r.Frequency ? old.Frequency : IncomeKinds.From(r.Frequency));
                var kind = r.Kind ?? old?.Kind ?? IncomeKinds.Guess(party.Kind);
                var lowest = r.Kind == null ? old?.LowestUsualAmount : r.LowestUsualAmount is > 0 ? Money.Round(r.LowestUsualAmount.Value) : null;
                // Money that comes whenever has no amount to count on.
                var guaranteed = r.IsGuaranteed && howOften != IncomeFrequency.Irregular;

                if (guaranteed && r.ExpectedAmount == 0 && lowest == null)
                    return (ServiceResult.Refused("Income you can count on needs an amount."), null);

                if (lowest != null && r.ExpectedAmount > 0 && lowest > r.ExpectedAmount)
                    return (ServiceResult.Refused("The lowest usual amount is at most the usual amount. Lower it, or raise the usual amount."), null);

                var income = new PlanIncome
                {
                    Source = party,
                    ExpectedAmount = Money.Round(r.ExpectedAmount),
                    Currency = r.Currency,
                    Frequency = howOften,
                    IsGuaranteed = guaranteed,
                    Kind = kind,
                    LowestUsualAmount = lowest,
                    SortOrder = i
                };

                if (party.Id != 0)
                    income.CounterpartyId = party.Id;

                incomes.Add(income);

                var key = string.IsNullOrWhiteSpace(r.Key) ? null : r.Key.Trim();

                if (key != null && !byKey.TryAdd(key, income))
                    return (ServiceResult.Refused("Two incomes have the same key."), null);
            }

            // Lines, and the sub-lines under them (one level deep).
            var categories = await _context.Categories.AsNoTracking().Where(c => c.Kind == CategoryKind.Expense).ToDictionaryAsync(c => c.Id);
            var members = await _context.HouseholdMembers.AsNoTracking().ToDictionaryAsync(m => m.Id);
            var lines = new List<PlanLine>();
            var targets = new HashSet<string>();
            var lineKeys = new Dictionary<string, int>(StringComparer.Ordinal);

            string? KeyOf(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();

            for (var i = 0; i < request.Lines.Count; i++)
            {
                if (KeyOf(request.Lines[i].Key) is { } key && !lineKeys.TryAdd(key, i))
                    return (ServiceResult.Refused("Two lines have the same key."), null);
            }

            for (var i = 0; i < request.Lines.Count; i++)
            {
                var r = request.Lines[i];
                var label = string.IsNullOrWhiteSpace(r.Name) ? null : Counterparties.Clean(r.Name);
                var parentKey = KeyOf(r.ParentKey);
                var isSub = parentKey != null;
                var hasSubs = KeyOf(r.Key) is { } own && request.Lines.Any(x => KeyOf(x.ParentKey) == own);
                var namesPayee = r.CounterpartyId != null || !string.IsNullOrWhiteSpace(r.Counterparty);

                if (label?.Length > Plans.MaxName)
                    return (ServiceResult.Refused($"Keep line names to {Plans.MaxName} characters."), null);

                if (r.Value < 0)
                    return (ServiceResult.Refused("A planned amount cannot be below zero."), null);

                if (r.Notes?.Trim().Length > 500)
                    return (ServiceResult.Refused("Keep line notes to 500 characters."), null);

                if (r.CategoryId is { } categoryId && !categories.ContainsKey(categoryId))
                    return (ServiceResult.Refused("Plan lines are for expense categories."), null);

                var line = new PlanLine
                {
                    Name = label,
                    CategoryId = r.CategoryId,
                    Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim(),
                    SortOrder = i
                };

                if (isSub)
                {
                    if (!lineKeys.TryGetValue(parentKey!, out var parentIndex) || parentIndex == i)
                        return (ServiceResult.Refused("A sub-line points at a line that is not in the plan."), null);

                    if (KeyOf(request.Lines[parentIndex].ParentKey) != null)
                        return (ServiceResult.Refused("Sub-lines go one level deep: a sub-line cannot have sub-lines of its own."), null);

                    if (hasSubs)
                        return (ServiceResult.Refused("Sub-lines go one level deep: a sub-line cannot have sub-lines of its own."), null);

                    if (r.Group != null || r.MemberId != null)
                        return (ServiceResult.Refused("A sub-line is for a category or a payee, not a group or a person in the household."), null);

                    if ((r.CategoryId == null) == !namesPayee)
                        return (ServiceResult.Refused("Each sub-line needs a category or a payee: one of the two."), null);

                    if (r.Mode != PlanLineMode.Fixed)
                        return (ServiceResult.Refused("A sub-line's share of its line is an amount, not a percent."), null);

                    if (namesPayee)
                    {
                        var (party, error) = await _counterparties.ResolveAsync(r.CounterpartyId, r.Counterparty);

                        if (error != null)
                            return (ServiceResult.Refused(error), null);

                        line.Counterparty = party;

                        if (party!.Id != 0)
                            line.CounterpartyId = party.Id;
                    }

                    line.Mode = PlanLineMode.Fixed;
                    line.Value = Money.Round(r.Value);
                    line.Behaviour = PlanLineBehaviour.Variable;
                }
                else
                {
                    if (namesPayee)
                        return (ServiceResult.Refused("Only a sub-line is for a payee. Put it under a line, such as Giving."), null);

                    // A category, group or household member is optional: it is only what
                    // spending is counted against. A line with none of them is a planned
                    // amount of its own and is told apart by its name.
                    if (r.CategoryId == null && r.Group == null && r.MemberId == null && label == null)
                        return (ServiceResult.Refused(hasSubs
                            ? "A line with only sub-lines needs a name, such as Giving."
                            : "A line with no category, group or person needs a name, such as Rent."), null);

                    if (r.CategoryId != null && r.Group != null)
                        return (ServiceResult.Refused("A line is for a category or a whole group, not both."), null);

                    if (r.MemberId is { } memberId && !members.ContainsKey(memberId))
                        return (ServiceResult.Refused("Pick someone in your household."), null);

                    if (r.Mode == PlanLineMode.PercentOfIncome && r.Value > 100)
                        return (ServiceResult.Refused("A percent line can be at most 100%."), null);

                    if (r.Ceiling is <= 0)
                        return (ServiceResult.Refused("Leave the ceiling empty, or make it more than zero."), null);

                    if (r.Mode == PlanLineMode.Fixed && r.Ceiling is { } ceiling && ceiling <= r.Value)
                        return (ServiceResult.Refused("A ceiling is the most a line may stretch to, so it is more than the planned amount."), null);

                    PlanIncome? source = null;

                    if (r.Mode == PlanLineMode.PercentOfIncome && !string.IsNullOrWhiteSpace(r.SourceKey))
                    {
                        if (!byKey.TryGetValue(r.SourceKey.Trim(), out source))
                            return (ServiceResult.Refused("A percent line points at an income that is not in the plan."), null);
                    }

                    line.Group = r.Group;
                    line.MemberId = r.MemberId;
                    line.Mode = r.Mode;
                    line.Value = r.Mode == PlanLineMode.Fixed ? Money.Round(r.Value) : Math.Round(r.Value, 2);
                    line.PlanIncome = source;
                    line.Behaviour = r.Behaviour;
                    line.Rollover = r.Rollover;
                    line.Ceiling = r.Ceiling == null ? null : Money.Round(r.Ceiling.Value);
                }

                if (!targets.Add(PlanMath.Key(line)))
                {
                    line.Category = r.CategoryId is { } c ? categories[c] : null;
                    line.Member = r.MemberId is { } m ? members[m] : null;
                    return (ServiceResult.Refused($"{PlanMath.Name(line)} is in the plan twice. Put it on one line."), null);
                }

                lines.Add(line);
            }

            // Each sub-line under its parent, and the parent's share kept whole.
            for (var i = 0; i < request.Lines.Count; i++)
            {
                if (KeyOf(request.Lines[i].ParentKey) is { } parentKey)
                    lines[i].Parent = lines[lineKeys[parentKey]];
            }

            foreach (var parent in lines.Where(l => l.Parent == null))
            {
                var children = lines.Where(l => l.Parent == parent).ToList();

                if (children.Count > Plans.MaxSubLines)
                    return (ServiceResult.Refused($"A line can have up to {Plans.MaxSubLines} sub-lines."), null);

                if (parent.Mode == PlanLineMode.Fixed && children.Sum(c => c.Value) > parent.Value)
                {
                    parent.Category = parent.CategoryId is { } c ? categories[c] : null;
                    return (ServiceResult.Refused($"The sub-lines of {PlanMath.Name(parent)} come to more than its own amount. They share it, so lower one of them."), null);
                }
            }

            // What the owner shared stays shared on the same line (Settings › Sharing).
            var sharing = await StoredSharingAsync(id, from);

            foreach (var line in lines)
            {
                if (sharing.TryGetValue(PlanMath.Key(line), out var shared))
                {
                    line.Visibility = shared.Visibility;
                    line.IsPrivateAllowance = shared.IsPrivateAllowance && line.MemberId != null && line.CategoryId == null && line.Group == null;
                }
            }

            Plan plan;

            try
            {
                plan = await _context.InTransactionAsync(async () =>
                {
                    Plan target;

                    // Moves in the cycles this save covers follow the lines they named.
                    var moves = await _context.PlanAdjustments.Where(a => a.CycleStart >= from).ToListAsync();
                    var named = moves.SelectMany(a => new[] { a.FromLineId, a.ToLineId }).OfType<int>().Distinct().ToList();
                    var keyOf = (await _context.PlanLines.AsNoTracking().Include(l => l.Counterparty).Where(l => named.Contains(l.Id)).ToListAsync())
                        .ToDictionary(l => l.Id, PlanMath.Key);
                    var kept = moves.Select(a => new
                    {
                        a.CycleStart,
                        From = a.FromLineId is { } f ? keyOf.GetValueOrDefault(f) ?? "" : null,
                        To = a.ToLineId is { } t ? keyOf.GetValueOrDefault(t) ?? "" : null,
                        a.Amount,
                        a.Notes
                    }).ToList();
                    _context.PlanAdjustments.RemoveRange(moves);

                    if (id == null)
                    {
                        target = new Plan { EffectiveFrom = from };
                        _context.Plans.Add(target);
                    }
                    else
                    {
                        target = await _context.Plans.Include(p => p.Lines).Include(p => p.Incomes).FirstAsync(p => p.Id == id);

                        // The old lines go first: a percent line points at an old income.
                        _context.PlanLines.RemoveRange(target.Lines);
                        await _context.SaveChangesAsync();
                        _context.PlanIncomes.RemoveRange(target.Incomes);
                    }

                    target.Name = name;
                    target.PayDay = request.PayDay;
                    target.FirstCycleEnd = firstCycleEnd;
                    target.Currency = request.Currency ?? settings.ReportingCurrency;
                    target.Notes = notes;

                    foreach (var income in incomes)
                        target.Incomes.Add(income);

                    foreach (var line in lines)
                        target.Lines.Add(line);

                    await _context.SaveChangesAsync();

                    // A move whose line is gone is dropped; the rest point at the new lines.
                    var mains = lines.Where(l => !PlanMath.IsSubLine(l)).ToList();

                    foreach (var m in kept)
                    {
                        var fromLine = m.From == null ? null : mains.FirstOrDefault(l => PlanMath.Key(l) == m.From);
                        var toLine = m.To == null ? null : mains.FirstOrDefault(l => PlanMath.Key(l) == m.To);

                        if ((m.From != null && fromLine == null) || (m.To != null && toLine == null))
                            continue;

                        _context.PlanAdjustments.Add(new PlanAdjustment
                        {
                            PlanId = target.Id,
                            CycleStart = m.CycleStart,
                            FromLineId = fromLine?.Id,
                            ToLineId = toLine?.Id,
                            Amount = m.Amount,
                            Notes = m.Notes
                        });
                    }

                    await _context.SaveChangesAsync();

                    return target;
                });
            }
            catch (Exception ex) when (DbErrors.IsDuplicateKey(ex))
            {
                _context.ChangeTracker.Clear();
                return (ServiceResult.Refused("The plan was changed somewhere else at the same time. Open it again and save once more."), null);
            }

            var when = from.ToString("d MMM yyyy");

            return (ServiceResult.Ok(id == null ? $"Your plan was saved. It runs from {when}." : $"Your plan from {when} was updated."), plan.Id);
        }

        /// <summary>
        /// The incomes a save replaces or follows: the version being changed,
        /// else the one running just before the new one starts.
        /// </summary>
        private async Task<Dictionary<string, (ShareVisibility Visibility, bool IsPrivateAllowance)>> StoredSharingAsync(int? id, DateOnly from)
        {
            var planId = id ?? await _context.Plans
                .Where(p => p.EffectiveFrom <= from)
                .OrderByDescending(p => p.EffectiveFrom)
                .Select(p => (int?)p.Id)
                .FirstOrDefaultAsync();

            if (planId == null)
                return [];

            var stored = await _context.PlanLines.AsNoTracking().Include(l => l.Counterparty).Where(l => l.PlanId == planId).ToListAsync();

            return stored
                .GroupBy(PlanMath.Key)
                .ToDictionary(g => g.Key, g => (g.First().Visibility, g.First().IsPrivateAllowance));
        }

        private async Task<List<PlanIncome>> StoredIncomesAsync(int? id, DateOnly from)
        {
            var planId = id ?? await _context.Plans
                .Where(p => p.EffectiveFrom <= from)
                .OrderByDescending(p => p.EffectiveFrom)
                .Select(p => (int?)p.Id)
                .FirstOrDefaultAsync();

            return planId == null
                ? []
                : await _context.PlanIncomes.AsNoTracking().Where(i => i.PlanId == planId).OrderBy(i => i.SortOrder).ToListAsync();
        }

        /// <summary>
        /// Lines for a learner on an allowance: data and airtime, transport,
        /// lunch and snacks, supplies and fun, each on an expense category
        /// found by name or added. The saving jar is what is left: the plan's
        /// saving (a goal called "Saving jar" takes it, if there is one). The
        /// lines are only offered: nothing changes in the plan until it is
        /// saved.
        /// </summary>
        public async Task<PlanTemplateResponse> LearnerTemplateAsync()
        {
            var categories = await _context.Categories.Where(c => c.Kind == CategoryKind.Expense).ToListAsync();
            var lines = new List<(string Name, string Icon, CategoryGroup Group, PlanLineBehaviour Behaviour, Category Category)>();

            foreach (var t in IncomeKinds.LearnerLines)
            {
                var category = t.Categories
                    .Select(n => categories.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)))
                    .FirstOrDefault(c => c != null);

                if (category == null)
                {
                    category = new Category { Kind = CategoryKind.Expense, Name = t.Categories[0], Icon = t.Icon, Group = t.Group };
                    _context.Categories.Add(category);
                    categories.Add(category);
                }
                else if (!category.IsActive)
                {
                    category.IsActive = true;
                }

                lines.Add((t.Name, t.Icon, t.Group, t.Behaviour, category));
            }

            // The saving jar is what is left after the lines: the plan's own saving. A goal of that name, if there is one, takes it.
            var jar = await _context.SavingsGoals.AsNoTracking()
                .Where(g => g.Name == IncomeKinds.SavingJar && g.Status != GoalStatus.Cancelled)
                .Select(g => (int?)g.Id)
                .FirstOrDefaultAsync();

            await _context.SaveChangesAsync();

            return new PlanTemplateResponse(
                IncomeKinds.LearnerKey,
                "Learner",
                "Lines for school or university life. Put an amount on each, or remove the ones you do not need. What is left goes to your saving jar.",
                lines.Select(l => new PlanLineTemplate(l.Name, l.Icon, l.Category.Id, l.Category.Group ?? l.Group, l.Behaviour, 0)).ToList(),
                jar,
                IncomeKinds.SavingJar);
        }

        /// <summary>
        /// A first plan from the budgets running today, from this cycle,
        /// by the same rules as the migration: monthly budgets as they are,
        /// quarterly ones a third and yearly ones a twelfth, with a note.
        /// Only for someone with no plan yet.
        /// </summary>
        public async Task<(ServiceResult Result, int? Id)> FromBudgetsAsync(DateOnly today)
        {
            if (await _context.Plans.AnyAsync())
                return (ServiceResult.Refused("You already have a plan. Change it in the plan editor."), null);

            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();
            var currency = settings.ReportingCurrency;

            var budgets = await _context.Budgets
                .AsNoTracking()
                .Include(b => b.Category)
                .Where(b => b.StartDate <= today && (b.EndDate == null || b.EndDate >= today))
                .ToListAsync();

            if (budgets.Count == 0)
                return (ServiceResult.Refused("There are no budgets running now to start from. Start from scratch instead."), null);

            var lines = budgets
                .GroupBy(b => b.CategoryId)
                .OrderBy(g => g.First().Category?.Name)
                .Select(g =>
                {
                    var value = 0m;
                    var notes = new List<string>();

                    foreach (var b in g.OrderBy(b => b.Name))
                    {
                        var months = Periods.MonthsIn(b.Period);
                        var monthly = b.Amount / months;
                        var amount = b.Currency == currency ? monthly : rates.Find(b.Currency, currency, today) is { } q ? monthly * q.Rate : (decimal?)null;
                        var whole = Money.Format(b.Amount, b.Currency);

                        if (amount == null)
                            notes.Add($"The {b.Period.ToString().ToLowerInvariant()} budget \"{b.Name}\" is in {b.Currency} and there is no rate to {currency}, so it is not counted. Enter the amount.");
                        else if (months == 3)
                            notes.Add($"From the quarterly budget \"{b.Name}\" of {whole}, divided by 3.");
                        else if (months == 12)
                            notes.Add($"From the yearly budget \"{b.Name}\" of {whole}, divided by 12.");
                        else if (b.Currency != currency)
                            notes.Add($"From the budget \"{b.Name}\" of {whole}, converted at the latest rate.");

                        value += amount ?? 0;
                    }

                    var note = string.Join(" ", notes);

                    return new PlanLineRequest
                    {
                        CategoryId = g.Key,
                        Mode = PlanLineMode.Fixed,
                        Value = Money.Round(value),
                        Behaviour = PlanLineBehaviour.Variable,
                        Notes = note.Length == 0 ? null : note.Length > 500 ? note[..500] : note
                    };
                })
                .ToList();

            return await SaveAsync(new PlanRequest
            {
                Name = "My plan",
                PayDay = 1,
                Currency = currency,
                From = PlanStart.ThisCycle,
                Notes = FromBudgetsNote,
                Lines = lines
            }, today);
        }

        /// <summary>
        /// Adds a line for each category given (with the amount to plan) to the
        /// plan running this cycle, from this cycle, keeping everything else as it is.
        /// </summary>
        public async Task<ServiceResult> AddLinesAsync(IReadOnlyList<(int CategoryId, decimal Amount)> adds, DateOnly today)
        {
            var versions = await VersionsAsync();
            var running = PlanMath.CycleOf(versions, today);

            if (running.Plan is not { } plan)
                return ServiceResult.Refused("There is no plan running this cycle. Set one up first.");

            var request = RequestOf(Map(plan, versions, await _currency.LoadAsync(), today), PlanStart.ThisCycle);

            // A cycle the person set by hand keeps its end.
            if (plan.EffectiveFrom == running.Start)
                request.FirstCycleEnd = plan.FirstCycleEnd;

            var added = 0;

            foreach (var (categoryId, amount) in adds.DistinctBy(a => a.CategoryId))
            {
                if (amount < 0 || !await _context.Categories.AnyAsync(c => c.Id == categoryId && c.Kind == CategoryKind.Expense))
                    continue;

                // One line per category: skip one the plan already has.
                if (plan.Lines.Any(l => !PlanMath.IsSubLine(l) && l.CategoryId == categoryId && l.MemberId == null && l.Group == null))
                    continue;

                request.Lines.Add(new PlanLineRequest
                {
                    CategoryId = categoryId,
                    Mode = PlanLineMode.Fixed,
                    Value = Money.Round(amount),
                    Behaviour = PlanLineBehaviour.Variable
                });
                added++;
            }

            if (added == 0)
                return ServiceResult.Refused("Those lines are already in the plan.");

            var (result, _) = await SaveAsync(request, today);

            return result.Succeeded
                ? ServiceResult.Ok($"Added {added} {(added == 1 ? "line" : "lines")} to your plan.")
                : result;
        }

        // ---------- Changing lines from the next cycle ----------

        /// <summary>
        /// A plan as the request that saves it again unchanged, for the
        /// review's decisions and the "what if" Apply to change a few
        /// lines and keep the rest as they are.
        /// </summary>
        public static PlanRequest RequestOf(PlanResponse plan, PlanStart from) => new()
        {
            Name = plan.Name,
            PayDay = plan.PayDay,
            Currency = plan.Currency,
            From = from,
            Notes = plan.Notes,
            Incomes = plan.Incomes.Select(i => new PlanIncomeRequest
            {
                Key = i.Key,
                CounterpartyId = i.CounterpartyId,
                Source = i.Source,
                ExpectedAmount = i.ExpectedAmount,
                Currency = i.Currency,
                Frequency = i.Frequency,
                IsGuaranteed = i.IsGuaranteed,
                Kind = i.Kind,
                HowOften = i.HowOften,
                LowestUsualAmount = i.LowestUsualAmount
            }).ToList(),
            Lines = plan.Lines.Select(l => new PlanLineRequest
            {
                Key = l.Key,
                ParentKey = l.ParentKey,
                CounterpartyId = l.CounterpartyId,
                Counterparty = l.ParentKey != null ? l.Counterparty : null,
                Name = l.Label,
                CategoryId = l.CategoryId,
                Group = l.Group,
                MemberId = l.MemberId,
                Mode = l.Mode,
                Value = l.Value,
                SourceKey = l.SourceKey,
                Behaviour = l.Behaviour,
                Rollover = l.Rollover,
                Ceiling = l.Ceiling,
                Notes = l.Notes
            }).ToList()
        };

        /// <summary>
        /// Sets some lines to new monthly amounts from the cycle after the
        /// one running today, through a plan version from then (the running
        /// cycle and past ones stay as they were). Lines are named by
        /// <see cref="PlanMath.Key"/>, so a line is found in whichever version
        /// plans that cycle. A percent line keeps its mode, its percent
        /// scaled to the new amount. Returns the first cycle changed.
        /// </summary>
        public async Task<(ServiceResult Result, DateOnly? From)> SetFromNextCycleAsync(IReadOnlyDictionary<string, decimal> amounts, DateOnly today)
        {
            var versions = await VersionsAsync();
            var running = PlanMath.CycleOf(versions, today);
            var from = running.End.AddDays(1);
            var plan = PlanMath.CycleOf(versions, from).Plan ?? running.Plan;

            if (plan == null)
                return (ServiceResult.Refused("There is no plan to change. Set one up first."), null);

            var response = Map(plan, versions, await _currency.LoadAsync(), today);
            var request = RequestOf(response, PlanStart.NextCycle);
            var changed = 0;

            foreach (var line in plan.Lines)
            {
                if (!amounts.TryGetValue(PlanMath.Key(line), out var amount))
                    continue;

                var shown = response.Lines.First(l => l.Id == line.Id);
                var target = request.Lines.First(l => l.Key == shown.Key);
                amount = Money.Round(Math.Max(0, amount));

                target.Value = line.Mode == PlanLineMode.PercentOfIncome
                    ? shown.Amount > 0 ? Math.Round(line.Value * amount / shown.Amount, 2) : line.Value
                    : amount;
                changed++;
            }

            if (changed == 0)
                return (ServiceResult.Refused("Those lines are not in the plan for the next cycle any more."), null);

            var (result, _) = await SaveAsync(request, today);

            return (result, result.Succeeded ? from : null);
        }

        // ---------- The month view ----------

        /// <summary>The cycle holding <paramref name="date"/>, worked out against its plan, with the arrangements under their lines.</summary>
        public async Task<PlanMonthResponse> MonthAsync(DateOnly date, DateOnly today)
        {
            var versions = await VersionsAsync();
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();
            var adjustments = await _context.PlanAdjustments.AsNoTracking().ToListAsync();
            var cycle = PlanMath.CycleOf(versions, date);
            var goals = cycle.Plan != null && cycle.End >= today
                ? await GoalService.StatesAsync(_context, cycle.Plan.Currency, rates, today)
                : null;
            var goalDays = goals == null ? null : new PlanGoalDays(GoalMath.First(goals)?.Name);
            var month = (await EvaluateAsync(versions, cycle, today, rates, settings.ReportingCurrency, null, adjustments, goalDays)).Month;

            if (!month.HasPlan || cycle.Plan == null)
                return month;

            var start = cycle.Start;

            return month with
            {
                Arrangements = await ArrangementsAsync(cycle, versions),
                SetAside = goals == null ? null : SetAside(goals, month.Saving.Planned, month.Currency, today),
                Covers = await DrawdownService.ListAsync(_context, d => d.CycleStart == start || d.NextCycleStart == start, PlanMath.CycleOf(versions, today).Start),
                Unrecorded = await RecordingGaps.UnrecordedAsync(_context, cycle.Start, cycle.End, today)
            };
        }

        /// <summary>
        /// "Set aside this cycle": each sinking fund's monthly set-aside
        /// against the planned saving, and what is left for the goals.
        /// </summary>
        public static PlanMonthSetAside? SetAside(IReadOnlyList<GoalState> goals, decimal? plannedSaving, Currency currency, DateOnly today)
        {
            var funds = goals
                .Where(g => g.Kind == GoalKind.SinkingFund && g.Status == GoalStatus.Active && !g.IsFunded)
                .OrderBy(g => g.DueDate)
                .ThenBy(g => g.Order)
                .ToList();

            if (funds.Count == 0)
                return null;

            var items = new List<PlanSetAsideItem>();
            var missing = new List<string>();

            foreach (var f in funds)
            {
                if (f.Remaining == null)
                {
                    missing.Add($"{f.Name} is in {f.Currency}, with no rate to {currency}, so it is left out.");
                    continue;
                }

                items.Add(new PlanSetAsideItem(f.Id, f.Name, f.Icon, GoalMath.SetAside(f.Remaining.Value, f.DueDate, today), f.DueDate,
                    GoalMath.PastDue(f.Remaining.Value, f.DueDate, today), currency));
            }

            var total = items.Sum(i => i.Amount);
            decimal? left = plannedSaving is { } p ? p - total : null;
            var first = GoalMath.First(goals)?.Name;
            string M(decimal v) => Money.Format(v, currency);

            var text = plannedSaving == null
                ? $"Set aside {M(total)} this cycle for sinking funds. Add the income you can count on to see what is left for goals."
                : left < 0
                    ? $"Sinking funds need {M(total)} this cycle, {M(-left.Value)} more than the planned saving of {M(plannedSaving.Value)}."
                    : first != null
                        ? $"Set aside {M(total)} of the planned {M(plannedSaving.Value)} for sinking funds; {M(left!.Value)} is left for {first}."
                        : $"Set aside {M(total)} of the planned {M(plannedSaving.Value)} for sinking funds; {M(left!.Value)} is left over.";

            return new PlanMonthSetAside(items, total, plannedSaving, left, first, text, missing);
        }

        /// <summary>
        /// What a saved expense did to its line of the plan, for the note
        /// after saving: "Groceries is $20.00 above plan. This delays
        /// Holiday by about 3 days." Null for anything but an expense.
        /// </summary>
        public async Task<PlanEntryEffect?> EffectAsync(int? transactionId, Guid? clientId, DateOnly today)
        {
            if (transactionId == null && clientId == null)
                return null;

            var t = await _context.Transactions
                .AsNoTracking()
                .Include(x => x.Category)
                .FirstOrDefaultAsync(x => transactionId != null ? x.Id == transactionId : x.ClientId == clientId);

            if (t == null || t.Type != TransactionType.Expense)
                return null;

            var month = await MonthAsync(t.Date, today);

            if (!month.HasPlan)
                return new PlanEntryEffect(t.Id, null, null, null, 0, null, null, null);

            var versions = await VersionsAsync();
            var plan = PlanMath.CycleOf(versions, t.Date).Plan!;
            var group = t.Category == null ? null : CategoryGroups.Of(t.Category.Kind, t.Category.Group, t.Category.Name);
            var lineId = PlanMath.LineFor(plan, t.CategoryId, group, t.SpenderId, t.CounterpartyId, PlanMath.TextOf(t.Description, t.Category?.Name));
            var line = lineId == null ? null : month.Lines.FirstOrDefault(l => l.LineId == lineId);

            if (line == null)
            {
                return new PlanEntryEffect(t.Id, null, Plans.NotInPlan, null, 0, null, null,
                    month.NotInPlan is { } outside ? $"No line of the plan takes this. {Money.Format(outside.Spent, month.Currency)} has gone outside the plan this cycle." : null);
            }

            string M(decimal v) => Money.Format(v, month.Currency);

            if (line.Status == PlanLineStatus.OnTrack)
                return new PlanEntryEffect(t.Id, line.LineId, line.Name, line.Status, 0, null, null, $"{M(line.Left)} left in {line.Name}.");

            int? days = month.IsCurrent || month.CycleStart > today ? Savings.DaysOf(line.Over, month.Saving.Planned) : null;
            string? goal = null;

            if (days != null)
                goal = GoalMath.First(await GoalService.StatesAsync(_context, month.Currency, await _currency.LoadAsync(), today))?.Name;

            var text = $"{line.Name} is {M(line.Over)} above plan" + (line.Status == PlanLineStatus.Stretch ? ", within its ceiling."
                : line.Ceiling is { } ceiling && ceiling > line.Amount ? $", past its ceiling of {M(ceiling)}." : ".");

            if (days is { } d)
                text += " " + Savings.Delay(d, goal);

            return new PlanEntryEffect(t.Id, line.LineId, line.Name, line.Status, line.Over, days, goal, text);
        }

        /// <summary>
        /// The last <paramref name="count"/> cycles up to the one running
        /// today, oldest first, reaching back to <paramref name="alsoFrom"/>
        /// when that is earlier.
        /// </summary>
        public async Task<List<PlanMonthResponse>> RecentCyclesAsync(int count, DateOnly today, DateOnly? alsoFrom = null)
        {
            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var cycle = PlanMath.CycleOf(versions, today);

            for (var i = 1; i < count; i++)
                cycle = PlanMath.CycleOf(versions, cycle.Start.AddDays(-1));

            var from = alsoFrom is { } a && a < cycle.Start ? a : cycle.Start;

            return await CyclesAsync(new DateRange(from, today), today, count + 40);
        }

        /// <summary>
        /// The plan's monthly essential spending, for the emergency fund:
        /// every line for needs, household or debt repayment (by its group,
        /// or its category's), in the plan currency of the cycle running today.
        /// </summary>
        public async Task<(decimal Essentials, Currency Currency)> EssentialsAsync(DateOnly today)
        {
            var versions = await VersionsAsync();
            var plan = PlanMath.CycleOf(versions, today).Plan ?? versions.FirstOrDefault(v => v.EffectiveFrom > today);

            if (plan == null)
                return (0, (await _preferences.GetAsync()).ReportingCurrency);

            var (perIncome, guaranteed) = PlanMath.Incomes(plan, await _currency.LoadAsync(), today);
            var total = 0m;

            foreach (var line in plan.Lines.Where(l => !PlanMath.IsSubLine(l)))
            {
                var group = line.Group ?? (line.Category is { } c ? CategoryGroups.Of(c.Kind, c.Group, c.Name) : null);

                if (group is { } g && Savings.EssentialGroups.Contains(g))
                    total += PlanMath.Amount(line, plan, perIncome, guaranteed);
            }

            return (total, plan.Currency);
        }

        /// <summary>
        /// Each arrangement under the line its payments count on: a sub-line
        /// for the payee first, else the line their latest payment counts on.
        /// </summary>
        private async Task<List<PlanMonthArrangement>> ArrangementsAsync(PlanCycle cycle, IReadOnlyList<Plan> versions)
        {
            var plan = cycle.Plan!;
            var ids = await _context.Arrangements.Select(a => a.CounterpartyId).ToListAsync();

            if (ids.Count == 0)
                return [];

            var latest = (await _context.Transactions
                .AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.CounterpartyId != null && ids.Contains(t.CounterpartyId.Value) && t.Date <= cycle.End)
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.Id)
                .Select(t => new
                {
                    Party = t.CounterpartyId!.Value,
                    t.CategoryId,
                    t.SpenderId,
                    Kind = t.Category != null ? (CategoryKind?)t.Category.Kind : null,
                    Group = t.Category != null ? t.Category.Group : null,
                    Name = t.Category != null ? t.Category.Name : null
                })
                .Take(500)
                .ToListAsync())
                .GroupBy(t => t.Party)
                .ToDictionary(g => g.Key, g => g.First());

            int? LineOf(int party)
            {
                var sub = plan.Lines.FirstOrDefault(l => PlanMath.IsSubLine(l) && l.CounterpartyId == party);

                if (sub != null)
                    return PlanMath.ParentOf(sub, plan.Lines.Where(l => !PlanMath.IsSubLine(l)))?.Id;

                if (!latest.TryGetValue(party, out var last))
                    return null;

                var group = last.Kind == null ? null : CategoryGroups.Of(last.Kind.Value, last.Group, last.Name);
                return PlanMath.LineFor(plan, last.CategoryId, group, last.SpenderId, party);
            }

            return await _arrangements.MonthAsync(cycle, versions, LineOf);
        }

        /// <summary>Left to spend and the verdict for the dashboard; null with no plan running.</summary>
        public async Task<PlanCycleSummary?> SummaryAsync(DateOnly today)
        {
            var month = await CurrentMonthAsync(today);

            return month == null ? null : Summarise(month);
        }

        /// <summary>The month view for the cycle running today; null with no plan running. Home draws its cards from it.</summary>
        public async Task<PlanMonthResponse?> CurrentMonthAsync(DateOnly today)
        {
            if (!await _context.Plans.AnyAsync())
                return null;

            var versions = await VersionsAsync();
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();
            var adjustments = await _context.PlanAdjustments.AsNoTracking().ToListAsync();
            var cycle = PlanMath.CycleOf(versions, today);
            var goalDays = cycle.Plan == null ? null : new PlanGoalDays(GoalMath.First(await GoalService.StatesAsync(_context, cycle.Plan.Currency, rates, today))?.Name);
            var month = (await EvaluateAsync(versions, cycle, today, rates, settings.ReportingCurrency, null, adjustments, goalDays)).Month;

            return month.HasPlan ? month : null;
        }

        public static PlanCycleSummary Summarise(PlanMonthResponse month) =>
            new(month.CycleStart, month.CycleEnd, month.DaysLeft, month.Currency, month.LeftToSpend, month.Verdict, month.Reasons.FirstOrDefault());

        /// <summary>Every cycle that overlaps a range, oldest first, for the plan-vs-actual report.</summary>
        public async Task<List<PlanMonthResponse>> CyclesAsync(DateRange range, DateOnly today, int max = 36)
        {
            var versions = await VersionsAsync();
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();
            var adjustments = await _context.PlanAdjustments.AsNoTracking().ToListAsync();
            var list = new List<PlanMonthResponse>();

            var cycles = new List<PlanCycle>();
            var cycle = PlanMath.CycleOf(versions, range.Start);

            while (cycle.Start <= range.End && cycles.Count < max)
            {
                cycles.Add(cycle);
                cycle = PlanMath.CycleOf(versions, cycle.End.AddDays(1));
            }

            if (cycles.Count == 0)
                return list;

            var entries = await EntriesAsync(Back(versions, cycles[0]).Start, cycles[^1].End);
            var covers = await CoversAsync();
            IReadOnlyDictionary<string, decimal> carried = Carried(versions, cycles[0], today, rates, settings.ReportingCurrency, entries, adjustments, covers);

            foreach (var c in cycles)
            {
                var evaluation = PlanMath.Evaluate(c, versions.Count > 0, today, entries, rates, carried, settings.ReportingCurrency, c.End.AddDays(1), adjustments, null, covers);
                list.Add(evaluation.Month);
                carried = Carry(c, evaluation);
            }

            return list;
        }

        private async Task<PlanEvaluation> EvaluateAsync(List<Plan> versions, PlanCycle cycle, DateOnly today, RateBook rates, Currency reporting, List<PlanEntry>? entries, List<PlanAdjustment> adjustments, PlanGoalDays? goalDays = null)
        {
            entries ??= await EntriesAsync(Back(versions, cycle).Start, cycle.End);
            var covers = await CoversAsync();

            return Evaluate(versions, cycle, today, rates, reporting, entries, adjustments, covers, goalDays);
        }

        /// <summary>
        /// A cycle worked out from records already loaded, rollover included:
        /// the same sums as the month view. The shared household view loads
        /// the owner's records itself and calls this, so the figures match.
        /// </summary>
        public static PlanEvaluation Evaluate(List<Plan> versions, PlanCycle cycle, DateOnly today, RateBook rates, Currency reporting, List<PlanEntry> entries, IReadOnlyList<PlanAdjustment> adjustments, IReadOnlyList<PlanCover> covers, PlanGoalDays? goalDays = null)
        {
            var carried = Carried(versions, cycle, today, rates, reporting, entries, adjustments, covers);

            return PlanMath.Evaluate(cycle, versions.Count > 0, today, entries, rates, carried, reporting, cycle.End.AddDays(1), adjustments, goalDays, covers);
        }

        // ---------- Moving money between lines ----------

        /// <summary>
        /// Moves money between two lines of the running cycle, for that
        /// cycle only: the plan stays as it is. A line gives at most what it
        /// has left. Taking from saving lowers this cycle's planned saving,
        /// so it is refused unless the person has confirmed it.
        /// </summary>
        public async Task<(ServiceResult Result, int? Id)> MoveAsync(PlanMoveRequest request, DateOnly today)
        {
            var versions = await VersionsAsync();
            var cycle = PlanMath.CycleOf(versions, request.Date ?? today);

            if (cycle.Plan == null)
                return (ServiceResult.Refused("There is no plan in that cycle to move money in."), null);

            if (!cycle.Contains(today))
                return (ServiceResult.Refused("Only the cycle running now can change. Cycles that have ended keep their figures."), null);

            if (request.FromLineId == null && request.ToLineId == null)
                return (ServiceResult.Refused("Pick where the money comes from and where it goes."), null);

            if (request.FromLineId == request.ToLineId)
                return (ServiceResult.Refused("Pick two different lines."), null);

            var amount = Money.Round(request.Amount);

            if (amount <= 0)
                return (ServiceResult.Refused("Enter an amount above zero to move."), null);

            var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

            if (notes?.Length > 500)
                return (ServiceResult.Refused("Keep the note to 500 characters."), null);

            var mains = cycle.Plan.Lines.Where(l => !PlanMath.IsSubLine(l)).ToDictionary(l => l.Id);

            foreach (var id in new[] { request.FromLineId, request.ToLineId }.OfType<int>())
            {
                if (!mains.ContainsKey(id))
                {
                    return (cycle.Plan.Lines.Any(l => l.Id == id)
                        ? ServiceResult.Refused("Sub-lines share their line's amount. Move money to or from the line above them.")
                        : ServiceResult.Refused("Pick lines of this cycle's plan."), null);
                }
            }

            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();
            var adjustments = await _context.PlanAdjustments.AsNoTracking().ToListAsync();
            var month = (await EvaluateAsync(versions, cycle, today, rates, settings.ReportingCurrency, null, adjustments)).Month;
            var c = month.Currency;
            string M(decimal v) => Money.Format(v, c);

            if (request.FromLineId is { } fromId && month.Lines.First(l => l.LineId == fromId) is var from && amount > from.Left)
            {
                return (ServiceResult.Refused(from.Left <= 0
                    ? $"{from.Name} has nothing left to move this cycle."
                    : $"{from.Name} has {M(from.Left)} left this cycle, so that is the most it can give."), null);
            }

            if (request.FromLineId == null && !request.ConfirmLowerSaving)
            {
                var to = month.Lines.First(l => l.LineId == request.ToLineId).Name;
                var message = month.Saving.Planned is { } planned
                    ? $"Moving {M(amount)} from saving to {to} lowers this cycle's planned saving from {M(planned + month.Saving.Moved)} to {M(planned + month.Saving.Moved - amount)}. Confirm to go ahead."
                    : $"Moving {M(amount)} from saving to {to} lowers this cycle's saving by {M(amount)}. Confirm to go ahead.";

                return (ServiceResult.Refused(message), null);
            }

            var adjustment = new PlanAdjustment
            {
                PlanId = cycle.Plan.Id,
                CycleStart = cycle.Start,
                FromLineId = request.FromLineId,
                ToLineId = request.ToLineId,
                Amount = amount,
                Notes = notes
            };

            _context.PlanAdjustments.Add(adjustment);
            await _context.SaveChangesAsync();

            var fromName = request.FromLineId is { } f ? PlanMath.Name(mains[f]) : "saving";
            var toName = request.ToLineId is { } t ? PlanMath.Name(mains[t]) : "saving";

            return (ServiceResult.Ok($"{M(amount)} moved from {fromName} to {toName} for this cycle. Your plan itself is unchanged."), adjustment.Id);
        }

        /// <summary>Undoes a move while its cycle is running; once it has ended, its moves stay as they were.</summary>
        public async Task<ServiceResult> UndoMoveAsync(int id, DateOnly today)
        {
            var adjustment = await _context.PlanAdjustments.FirstOrDefaultAsync(a => a.Id == id);

            if (adjustment == null)
                return ServiceResult.Missing();

            var versions = await _context.Plans.AsNoTracking().OrderBy(p => p.EffectiveFrom).ToListAsync();
            var cycle = PlanMath.CycleOf(versions, today);

            if (cycle.Start != adjustment.CycleStart)
                return ServiceResult.Refused("That cycle has ended, so its moves stay as they were.");

            _context.PlanAdjustments.Remove(adjustment);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok("The move was undone.");
        }

        /// <summary>The earliest cycle a rollover into this one can come from.</summary>
        public static PlanCycle Back(IReadOnlyList<Plan> versions, PlanCycle cycle)
        {
            var earliest = cycle;

            for (var i = 0; i < RolloverDepth; i++)
            {
                if (earliest.Plan == null || !earliest.Plan.Lines.Any(l => l.Rollover))
                    break;

                var before = PlanMath.CycleOf(versions, earliest.Start.AddDays(-1));

                if (before.Plan == null)
                    break;

                earliest = before;
            }

            return earliest;
        }

        /// <summary>What each rollover line carries into <paramref name="cycle"/>, following the chain back.</summary>
        private static Dictionary<string, decimal> Carried(IReadOnlyList<Plan> versions, PlanCycle cycle, DateOnly today, RateBook rates, Currency reporting, List<PlanEntry> entries, IReadOnlyList<PlanAdjustment> adjustments, IReadOnlyList<PlanCover> covers)
        {
            var chain = new List<PlanCycle>();
            var earliest = Back(versions, cycle);

            for (var c = earliest; c.Start < cycle.Start; c = PlanMath.CycleOf(versions, c.End.AddDays(1)))
                chain.Add(c);

            var carried = new Dictionary<string, decimal>();

            foreach (var c in chain)
                carried = Carry(c, PlanMath.Evaluate(c, true, today, entries, rates, carried, reporting, null, adjustments, null, covers));

            return carried;
        }

        /// <summary>What each rollover line left unspent in a cycle (for the next).</summary>
        private static Dictionary<string, decimal> Carry(PlanCycle cycle, PlanEvaluation evaluation)
        {
            var carried = new Dictionary<string, decimal>();

            if (cycle.Plan == null)
                return carried;

            foreach (var line in cycle.Plan.Lines.Where(l => l.Rollover))
            {
                if (evaluation.Lines.TryGetValue(PlanMath.Key(line), out var figures))
                    carried[PlanMath.Key(line)] = Math.Max(0, figures.Amount - figures.Spent);
            }

            return carried;
        }

        /// <summary>Every drawdown, as the month view reads it: what covered spending beyond a line, and from where.</summary>
        public Task<List<PlanCover>> CoversAsync() => CoversAsync(_context.Drawdowns);

        /// <summary>The same from the drawdowns given (the shared view passes the owner's).</summary>
        public static async Task<List<PlanCover>> CoversAsync(IQueryable<Drawdown> drawdowns) =>
            (await drawdowns
                .AsNoTracking()
                .Select(d => new
                {
                    d.Id,
                    d.Source,
                    d.LineKey,
                    d.CycleStart,
                    d.NextCycleStart,
                    d.Amount,
                    d.FromLine,
                    Goal = d.Goal != null ? d.Goal.Name : null,
                    GoalKind = d.Goal != null ? (GoalKind?)d.Goal.Kind : null,
                    d.RepaidOn
                })
                .ToListAsync())
            .Select(d => new PlanCover(
                d.Id,
                d.Source,
                d.LineKey,
                d.CycleStart,
                d.NextCycleStart,
                d.Amount,
                d.Source switch
                {
                    DrawdownSource.Goal => d.GoalKind == GoalKind.Emergency ? "the emergency fund" : d.Goal ?? "a goal",
                    DrawdownSource.NextCycle => Covers.NextCyclePlan,
                    _ => d.FromLine ?? "another line"
                },
                d.RepaidOn != null))
            .ToList();

        /// <summary>Income and expenses in a range, with what the plan needs to place them.</summary>
        private Task<List<PlanEntry>> EntriesAsync(DateOnly from, DateOnly to) => EntriesAsync(_context.Transactions, from, to);

        /// <summary>The same from the ledger given (the shared view passes the owner's).</summary>
        public static async Task<List<PlanEntry>> EntriesAsync(IQueryable<Transaction> ledger, DateOnly from, DateOnly to)
        {
            var rows = await ledger
                .AsNoTracking()
                .Where(t => (t.Type == TransactionType.Income || t.Type == TransactionType.Expense
                        || (t.Type == TransactionType.Transfer && t.ToAccount != null
                            && (t.ToAccount.Type == AccountType.Savings || t.ToAccount.Name.ToLower().Contains("saving"))))
                    && t.Date >= from && t.Date <= to)
                .Select(t => new
                {
                    t.Id,
                    t.Date,
                    t.Type,
                    t.Amount,
                    t.Currency,
                    t.ReportingCurrency,
                    t.ReportingAmount,
                    t.Description,
                    t.CategoryId,
                    Kind = t.Category != null ? (CategoryKind?)t.Category.Kind : null,
                    Group = t.Category != null ? t.Category.Group : null,
                    CategoryName = t.Category != null ? t.Category.Name : null,
                    t.SpenderId,
                    t.CounterpartyId,
                    IntoSavings = t.Type == TransactionType.Transfer
                })
                .ToListAsync();

            return rows
                .Select(r => new PlanEntry(
                    r.Id, r.Date, r.Type, r.Amount, r.Currency, r.ReportingCurrency, r.ReportingAmount, r.Description,
                    r.CategoryId,
                    r.Kind == null ? null : CategoryGroups.Of(r.Kind.Value, r.Group, r.CategoryName),
                    r.SpenderId,
                    r.CounterpartyId,
                    r.IntoSavings,
                    r.CategoryName))
                .ToList();
        }
    }
}
