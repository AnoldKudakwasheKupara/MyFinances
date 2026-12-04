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

        public PlanService(
            ApplicationDbContext context,
            CurrencyService currency,
            UserPreferences preferences,
            CounterpartyService counterparties)
        {
            _context = context;
            _currency = currency;
            _preferences = preferences;
            _counterparties = counterparties;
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
                    PlanMath.Amount(l, plan, perIncome, guaranteed),
                    l.Name))
                .ToList();

            var total = lines.Sum(l => l.Amount);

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
                    i.Frequency,
                    i.IsGuaranteed,
                    Plans.Monthly(i.ExpectedAmount, i.Frequency))).ToList(),
                lines,
                guaranteed,
                total,
                plan.Incomes.Any(i => i.IsGuaranteed) ? guaranteed - total : null,
                perIncome
                    .Where(p => p.Value == null)
                    .Select(p => $"{p.Key.Source?.Name ?? "An income"} is in {p.Key.Currency}, with no rate to {plan.Currency}, so it is left out.")
                    .ToList());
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

            if (versions.Count == 0)
            {
                var (start, end) = Plans.Cycle(today, payDay);
                from = request.From == PlanStart.NextCycle ? end.AddDays(1) : start;
            }
            else
            {
                var cycle = PlanMath.CycleOf(versions, today);
                from = request.From == PlanStart.NextCycle ? cycle.End.AddDays(1) : cycle.Start;
            }

            var existing = versions.FirstOrDefault(v => v.EffectiveFrom == from);

            return await WriteAsync(existing?.Id, from, request);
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

            return await WriteAsync(id, plan.EffectiveFrom, request);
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

        private async Task<(ServiceResult Result, int? Id)> WriteAsync(int? id, DateOnly from, PlanRequest request)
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

            // Incomes.
            var incomes = new List<PlanIncome>();
            var byKey = new Dictionary<string, PlanIncome>(StringComparer.Ordinal);

            for (var i = 0; i < request.Incomes.Count; i++)
            {
                var r = request.Incomes[i];

                if (r.ExpectedAmount < 0)
                    return (ServiceResult.Refused("Expected income cannot be below zero."), null);

                if (r.IsGuaranteed && r.ExpectedAmount == 0)
                    return (ServiceResult.Refused("Income you can count on needs an amount."), null);

                var (party, error) = await _counterparties.ResolveAsync(r.CounterpartyId, r.Source);

                if (error != null)
                    return (ServiceResult.Refused(error), null);

                if (party == null)
                    return (ServiceResult.Refused("Say who each income comes from."), null);

                var income = new PlanIncome
                {
                    Source = party,
                    ExpectedAmount = Money.Round(r.ExpectedAmount),
                    Currency = r.Currency,
                    Frequency = r.Frequency,
                    IsGuaranteed = r.IsGuaranteed,
                    SortOrder = i
                };

                if (party.Id != 0)
                    income.CounterpartyId = party.Id;

                incomes.Add(income);

                var key = string.IsNullOrWhiteSpace(r.Key) ? null : r.Key.Trim();

                if (key != null && !byKey.TryAdd(key, income))
                    return (ServiceResult.Refused("Two incomes have the same key."), null);
            }

            // Lines.
            var categories = await _context.Categories.AsNoTracking().Where(c => c.Kind == CategoryKind.Expense).ToDictionaryAsync(c => c.Id);
            var members = await _context.HouseholdMembers.AsNoTracking().ToDictionaryAsync(m => m.Id);
            var lines = new List<PlanLine>();
            var targets = new HashSet<string>();

            for (var i = 0; i < request.Lines.Count; i++)
            {
                var r = request.Lines[i];
                var label = string.IsNullOrWhiteSpace(r.Name) ? null : Counterparties.Clean(r.Name);

                if (r.CategoryId == null && r.Group == null && r.MemberId == null)
                    return (ServiceResult.Refused("Each line needs a category, a group or someone in the household."), null);

                if (r.CategoryId != null && r.Group != null)
                    return (ServiceResult.Refused("A line is for a category or a whole group, not both."), null);

                if (r.CategoryId is { } categoryId && !categories.ContainsKey(categoryId))
                    return (ServiceResult.Refused("Plan lines are for expense categories."), null);

                if (r.MemberId is { } memberId && !members.ContainsKey(memberId))
                    return (ServiceResult.Refused("Pick someone in your household."), null);

                if (label?.Length > Plans.MaxName)
                    return (ServiceResult.Refused($"Keep line names to {Plans.MaxName} characters."), null);

                if (r.Value < 0)
                    return (ServiceResult.Refused("A planned amount cannot be below zero."), null);

                if (r.Mode == PlanLineMode.PercentOfIncome && r.Value > 100)
                    return (ServiceResult.Refused("A percent line can be at most 100%."), null);

                if (r.Ceiling is <= 0)
                    return (ServiceResult.Refused("Leave the ceiling empty, or make it more than zero."), null);

                if (r.Mode == PlanLineMode.Fixed && r.Ceiling is { } ceiling && ceiling <= r.Value)
                    return (ServiceResult.Refused("A ceiling is the most a line may stretch to, so it is more than the planned amount."), null);

                if (r.Notes?.Trim().Length > 500)
                    return (ServiceResult.Refused("Keep line notes to 500 characters."), null);

                PlanIncome? source = null;

                if (r.Mode == PlanLineMode.PercentOfIncome && !string.IsNullOrWhiteSpace(r.SourceKey))
                {
                    if (!byKey.TryGetValue(r.SourceKey.Trim(), out source))
                        return (ServiceResult.Refused("A percent line points at an income that is not in the plan."), null);
                }

                var line = new PlanLine
                {
                    Name = label,
                    CategoryId = r.CategoryId,
                    Group = r.Group,
                    MemberId = r.MemberId,
                    Mode = r.Mode,
                    Value = r.Mode == PlanLineMode.Fixed ? Money.Round(r.Value) : Math.Round(r.Value, 2),
                    PlanIncome = source,
                    Behaviour = r.Behaviour,
                    Rollover = r.Rollover,
                    Ceiling = r.Ceiling == null ? null : Money.Round(r.Ceiling.Value),
                    Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim(),
                    SortOrder = i
                };

                if (!targets.Add(PlanMath.Key(line)))
                {
                    line.Category = r.CategoryId is { } c ? categories[c] : null;
                    line.Member = r.MemberId is { } m ? members[m] : null;
                    return (ServiceResult.Refused($"{PlanMath.Name(line)} is in the plan twice. Put it on one line."), null);
                }

                lines.Add(line);
            }

            Plan plan;

            try
            {
                plan = await _context.InTransactionAsync(async () =>
                {
                    Plan target;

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
                    target.Currency = request.Currency ?? settings.ReportingCurrency;
                    target.Notes = notes;

                    foreach (var income in incomes)
                        target.Incomes.Add(income);

                    foreach (var line in lines)
                        target.Lines.Add(line);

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

        // ---------- The month view ----------

        /// <summary>The cycle holding <paramref name="date"/>, worked out against its plan.</summary>
        public async Task<PlanMonthResponse> MonthAsync(DateOnly date, DateOnly today)
        {
            var versions = await VersionsAsync();
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();

            return (await EvaluateAsync(versions, PlanMath.CycleOf(versions, date), today, rates, settings.ReportingCurrency, null)).Month;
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

            var month = await MonthAsync(today, today);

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
            IReadOnlyDictionary<string, decimal> carried = Carried(versions, cycles[0], today, rates, settings.ReportingCurrency, entries);

            foreach (var c in cycles)
            {
                var evaluation = PlanMath.Evaluate(c, versions.Count > 0, today, entries, rates, carried, settings.ReportingCurrency, c.End.AddDays(1));
                list.Add(evaluation.Month);
                carried = Carry(c, evaluation);
            }

            return list;
        }

        private async Task<PlanEvaluation> EvaluateAsync(List<Plan> versions, PlanCycle cycle, DateOnly today, RateBook rates, Currency reporting, List<PlanEntry>? entries)
        {
            entries ??= await EntriesAsync(Back(versions, cycle).Start, cycle.End);
            var carried = Carried(versions, cycle, today, rates, reporting, entries);

            return PlanMath.Evaluate(cycle, versions.Count > 0, today, entries, rates, carried, reporting, cycle.End.AddDays(1));
        }

        /// <summary>The earliest cycle a rollover into this one can come from.</summary>
        private static PlanCycle Back(IReadOnlyList<Plan> versions, PlanCycle cycle)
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
        private static Dictionary<string, decimal> Carried(IReadOnlyList<Plan> versions, PlanCycle cycle, DateOnly today, RateBook rates, Currency reporting, List<PlanEntry> entries)
        {
            var chain = new List<PlanCycle>();
            var earliest = Back(versions, cycle);

            for (var c = earliest; c.Start < cycle.Start; c = PlanMath.CycleOf(versions, c.End.AddDays(1)))
                chain.Add(c);

            var carried = new Dictionary<string, decimal>();

            foreach (var c in chain)
                carried = Carry(c, PlanMath.Evaluate(c, true, today, entries, rates, carried, reporting, null));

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

        /// <summary>Income and expenses in a range, with what the plan needs to place them.</summary>
        private async Task<List<PlanEntry>> EntriesAsync(DateOnly from, DateOnly to)
        {
            var rows = await _context.Transactions
                .AsNoTracking()
                .Where(t => (t.Type == TransactionType.Income || t.Type == TransactionType.Expense) && t.Date >= from && t.Date <= to)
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
                    t.CounterpartyId
                })
                .ToListAsync();

            return rows
                .Select(r => new PlanEntry(
                    r.Id, r.Date, r.Type, r.Amount, r.Currency, r.ReportingCurrency, r.ReportingAmount, r.Description,
                    r.CategoryId,
                    r.Kind == null ? null : CategoryGroups.Of(r.Kind.Value, r.Group, r.CategoryName),
                    r.SpenderId,
                    r.CounterpartyId))
                .ToList();
        }
    }
}
