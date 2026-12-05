using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Controllers.Api;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>What an asset cost, worked out once for the website, the API and the reports.</summary>
    public record HoldingCost(int HoldingId, decimal? AmountPutIn, decimal FromProjects, int Unconverted)
    {
        public bool Known => AmountPutIn != null || FromProjects != 0;

        public decimal? Total => Known ? (AmountPutIn ?? 0) + FromProjects : null;
    }

    /// <summary>
    /// Projects and what they did with money. Every figure comes from the
    /// entries tagged to a project, so a project always adds up to its
    /// entries:
    ///   spent    = Σ expenses tagged to it, in the project's currency
    ///   left     = budget − spent (below zero when over)
    ///   sales in = Σ income tagged to it (business projects only)
    ///   result   = sales in − spent (business projects only; the owner's
    ///              draw is a transfer, which can never be tagged)
    /// An entry in another currency counts at its own stored conversion
    /// when that is the project's currency, else at the rate on its date;
    /// with no rate it is left out and counted, never guessed.
    ///
    /// A project that builds an asset adds its spending to that asset's
    /// cost: cost = amount put in + Σ spending of its projects, in the
    /// asset's currency, and gain or loss = value − cost.
    /// </summary>
    public class ProjectService
    {
        private readonly ApplicationDbContext _context;
        private readonly CurrencyService _currency;

        public ProjectService(ApplicationDbContext context, CurrencyService currency)
        {
            _context = context;
            _currency = currency;
        }

        // ---------- Figures ----------

        /// <summary>An entry's amount in another currency, by the same rule as budgets; null with no rate.</summary>
        public static decimal? In(Transaction t, Currency currency, RateBook rates) =>
            t.Currency == currency ? t.Amount
            : t.ReportingCurrency == currency && t.ReportingAmount != null ? t.ReportingAmount
            : rates.Convert(t.Amount, t.Currency, currency, t.Date);

        /// <summary>Every project, the running ones first, each with its figures.</summary>
        public async Task<List<ProjectResponse>> ListAsync()
        {
            var projects = await _context.Projects.AsNoTracking()
                .Include(p => p.Holding)
                .Include(p => p.Items)
                .AsSplitQuery()
                .ToListAsync();

            var entries = await _context.Transactions.AsNoTracking()
                .Where(t => t.ProjectId != null)
                .ToListAsync();

            var rates = await _currency.LoadAsync();
            var byProject = entries.ToLookup(t => t.ProjectId!.Value);

            return projects
                .OrderBy(p => Rank(p.Status))
                .ThenBy(p => p.Name)
                .Select(p => Figures(p, byProject[p.Id], rates))
                .ToList();
        }

        /// <summary>Active projects, for the quick-add chips.</summary>
        public async Task<List<ProjectResponse>> ActiveAsync() =>
            (await ListAsync()).Where(p => p.Status == ProjectStatus.Active).ToList();

        public async Task<ProjectResponse?> GetAsync(int id) =>
            (await DetailAsync(id))?.Project;

        /// <summary>The project screen.</summary>
        public async Task<ProjectDetailResponse?> DetailAsync(int id)
        {
            var project = await _context.Projects.AsNoTracking()
                .Include(p => p.Holding)
                .Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (project == null)
                return null;

            var entries = await _context.Transactions.AsNoTracking()
                .Include(t => t.Account)
                .Include(t => t.ToAccount)
                .Include(t => t.Category)
                .Include(t => t.Party)
                .Include(t => t.Spender)
                .Include(t => t.Project)
                .Where(t => t.ProjectId == id)
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.Id)
                .ToListAsync();

            var rates = await _currency.LoadAsync();

            List<ProjectCategoryResponse> ByCategory(TransactionType type) => entries
                .Where(t => t.Type == type)
                .Select(t => (t, Amount: In(t, project.Currency, rates)))
                .Where(x => x.Amount != null)
                .GroupBy(x => x.t.CategoryId)
                .Select(g => new ProjectCategoryResponse(
                    g.Key,
                    g.First().t.Category?.Name ?? "No category",
                    g.First().t.Category?.Icon,
                    g.Sum(x => x.Amount!.Value)))
                .OrderByDescending(c => c.Amount)
                .ToList();

            return new ProjectDetailResponse(
                Figures(project, entries, rates),
                project.Items.OrderBy(i => Item(i).IsDone).ThenBy(i => i.Id).Select(Item).ToList(),
                ByCategory(TransactionType.Expense),
                project.IsBusiness ? ByCategory(TransactionType.Income) : [],
                entries.Select(ApiMap.Transaction).ToList());
        }

        public static ProjectResponse Figures(Project p, IEnumerable<Transaction> entries, RateBook rates)
        {
            decimal spent = 0, sales = 0;
            var unconverted = 0;
            var count = 0;

            foreach (var t in entries)
            {
                count++;
                var amount = In(t, p.Currency, rates);

                if (amount == null)
                    unconverted++;
                else if (t.Type == TransactionType.Expense)
                    spent += amount.Value;
                else if (t.Type == TransactionType.Income)
                    sales += amount.Value;
            }

            var items = p.Items.Select(Item).ToList();
            var kind = p.Kind ?? ProjectKind.Personal;

            return new ProjectResponse(
                p.Id,
                p.Name,
                kind,
                p.Status,
                p.Currency,
                p.Budget,
                spent,
                p.Budget - spent,
                p.Budget > 0 ? Math.Round(spent / p.Budget * 100, 1) : null,
                p.IsBusiness ? sales : null,
                p.IsBusiness ? sales - spent : null,
                p.HoldingId,
                p.Holding?.Name,
                p.Notes,
                items.Count,
                items.Count(i => i.IsDone),
                items.Sum(i => i.StillToBuy),
                count,
                unconverted);
        }

        /// <summary>
        /// Needed against bought: done when ticked off, or when as many are
        /// on hand as are needed. What is still to buy costs its share of
        /// the planned amount.
        /// </summary>
        public static ProjectItemResponse Item(ProjectItem i)
        {
            var done = i.Done ?? i.QuantityOnHand >= i.Quantity;
            var stillNeeded = done ? 0 : Math.Max(0, i.Quantity - i.QuantityOnHand);
            var stillToBuy = done || i.Quantity <= 0 ? 0 : Money.Round(i.PlannedAmount * stillNeeded / i.Quantity);

            return new ProjectItemResponse(i.Id, i.Description, i.PlannedAmount, i.Quantity, i.QuantityOnHand, i.Done, done, stillNeeded, stillToBuy);
        }

        private static int Rank(ProjectStatus status) => status switch
        {
            ProjectStatus.Active => 0,
            ProjectStatus.Planning => 1,
            ProjectStatus.Paused => 2,
            _ => 3
        };

        // ---------- Holdings ----------

        /// <summary>
        /// The cost of each asset on a day: the amount put in (from the day
        /// it was acquired or first valued) plus the spending of the projects
        /// that build it up to that day, in the asset's own currency.
        /// </summary>
        public async Task<Dictionary<int, HoldingCost>> CostsAsync(DateOnly? asOf = null)
        {
            var holdings = await _context.Holdings.AsNoTracking()
                .Where(h => h.Kind == HoldingKind.Asset)
                .Select(h => new
                {
                    h.Id,
                    h.Currency,
                    h.AmountPutIn,
                    Since = PutInOn(h.AcquiredOn, h.Valuations.Min(v => (DateOnly?)v.Date), h.CreatedAt)
                })
                .ToListAsync();

            var spending = await _context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Expense && t.Project != null && t.Project.HoldingId != null)
                .Where(t => asOf == null || t.Date <= asOf)
                .Select(t => new { HoldingId = t.Project!.HoldingId!.Value, Entry = t })
                .ToListAsync();

            var rates = await _currency.LoadAsync();
            var byHolding = spending.ToLookup(s => s.HoldingId, s => s.Entry);
            var costs = new Dictionary<int, HoldingCost>();

            foreach (var h in holdings)
            {
                decimal fromProjects = 0;
                var unconverted = 0;

                foreach (var t in byHolding[h.Id])
                {
                    var amount = In(t, h.Currency, rates);

                    if (amount == null)
                        unconverted++;
                    else
                        fromProjects += amount.Value;
                }

                var putIn = asOf == null || h.Since <= asOf ? h.AmountPutIn : null;

                costs[h.Id] = new HoldingCost(h.Id, putIn, fromProjects, unconverted);
            }

            return costs;
        }

        /// <summary>The day the amount put in counts from: acquired, else first valued, else added.</summary>
        public static DateOnly PutInOn(DateOnly? acquiredOn, DateOnly? firstValued, DateTime created) =>
            acquiredOn ?? firstValued ?? DateOnly.FromDateTime(created);

        /// <summary>Cost against value. A liability, or an asset with no cost recorded, has no gain or loss.</summary>
        public static HoldingCostResponse? Gain(Holding h, HoldingCost? cost, decimal? value)
        {
            if (h.Kind != HoldingKind.Asset)
                return null;

            cost ??= new HoldingCost(h.Id, h.AmountPutIn, 0, 0);

            var total = cost.Total;
            decimal? gain = total != null && value != null ? value - total : null;
            decimal? percent = gain != null && total > 0 ? Math.Round(gain.Value / total.Value * 100, 1) : null;

            return new HoldingCostResponse(cost.AmountPutIn, cost.FromProjects, total, value, gain, percent, cost.Unconverted);
        }

        /// <summary>The projects that build an asset.</summary>
        public async Task<List<ProjectResponse>> ForHoldingAsync(int holdingId) =>
            (await ListAsync()).Where(p => p.HoldingId == holdingId).ToList();

        // ---------- Changes ----------

        public async Task<(ServiceResult Result, int? Id)> SaveAsync(int? id, ProjectRequest request)
        {
            var name = request.Name?.Trim() ?? string.Empty;

            if (name.Length == 0)
                return (ServiceResult.Refused("Give the project a name."), null);

            if (name.Length > Projects.MaxName)
                return (ServiceResult.Refused($"Keep the name to {Projects.MaxName} characters."), null);

            if (request.Budget < 0 || request.Budget > LedgerService.MaxAmount)
                return (ServiceResult.Refused("Enter a budget of zero or more."), null);

            if (request.Notes?.Length > 1000)
                return (ServiceResult.Refused("Keep the notes to 1,000 characters."), null);

            if (!Enum.IsDefined(request.Status) || !Enum.IsDefined(request.Kind) || !Enum.IsDefined(request.Currency))
                return (ServiceResult.Refused("Pick a status, a kind and a currency from the lists."), null);

            Project? project = null;

            if (id != null)
            {
                project = await _context.Projects.FirstOrDefaultAsync(p => p.Id == id);

                if (project == null)
                    return (ServiceResult.Missing(), null);
            }

            var key = name.ToLower();

            if (await _context.Projects.AnyAsync(p => p.Id != id && p.Name.ToLower() == key))
                return (ServiceResult.Refused($"You already have a project called {name}."), null);

            if (request.HoldingId != null)
            {
                var holding = await _context.Holdings.AsNoTracking().FirstOrDefaultAsync(h => h.Id == request.HoldingId);

                if (holding == null)
                    return (ServiceResult.Refused("Pick one of your assets."), null);

                if (holding.Kind != HoldingKind.Asset)
                    return (ServiceResult.Refused($"{holding.Name} is a liability. A project can build an asset only."), null);
            }

            // Sales stay with a business; making it personal would hide them.
            if (project != null && project.IsBusiness && request.Kind == ProjectKind.Personal
                && await _context.Transactions.AnyAsync(t => t.ProjectId == project.Id && t.Type == TransactionType.Income))
            {
                return (ServiceResult.Refused("This project has sales recorded. Take them off the project first, or keep it a business."), null);
            }

            if (project == null)
            {
                project = new Project();
                _context.Projects.Add(project);
            }

            project.Name = name;
            project.Kind = request.Kind == ProjectKind.Business ? ProjectKind.Business : ProjectKind.Personal;
            project.Status = request.Status;
            project.Budget = Money.Round(request.Budget);
            project.Currency = request.Currency;
            project.HoldingId = request.HoldingId;
            project.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

            await _context.SaveChangesAsync();

            return (ServiceResult.Ok($"{project.Name} was saved."), project.Id);
        }

        public async Task<ServiceResult> SetStatusAsync(int id, ProjectStatus status)
        {
            var project = await _context.Projects.FirstOrDefaultAsync(p => p.Id == id);

            if (project == null)
                return ServiceResult.Missing();

            if (!Enum.IsDefined(status))
                return ServiceResult.Refused("Pick a status from the list.");

            project.Status = status;
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{project.Name} is now {status.ToString().ToLower()}.");
        }

        /// <summary>Its items go with it; its entries stay, with their money, and lose only the tag.</summary>
        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var project = await _context.Projects.FirstOrDefaultAsync(p => p.Id == id);

            if (project == null)
                return ServiceResult.Missing();

            await _context.InTransactionAsync(async () =>
            {
                await _context.Transactions.Where(t => t.ProjectId == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.ProjectId, (int?)null));
                _context.Projects.Remove(project);
                return await _context.SaveChangesAsync();
            });

            return ServiceResult.Ok($"{project.Name} was deleted. Its entries are kept.");
        }

        // ---------- Items ----------

        public async Task<(ServiceResult Result, int? Id)> SaveItemAsync(int projectId, int? itemId, ProjectItemRequest request)
        {
            var description = request.Description?.Trim() ?? string.Empty;

            if (description.Length == 0)
                return (ServiceResult.Refused("Say what is needed."), null);

            if (description.Length > Projects.MaxItem)
                return (ServiceResult.Refused($"Keep it to {Projects.MaxItem} characters."), null);

            if (request.PlannedAmount < 0 || request.PlannedAmount > LedgerService.MaxAmount)
                return (ServiceResult.Refused("Enter a planned amount of zero or more."), null);

            if (request.Quantity <= 0 || request.Quantity > 1_000_000_000)
                return (ServiceResult.Refused("Enter how many are needed, above zero."), null);

            if (request.QuantityOnHand < 0 || request.QuantityOnHand > 1_000_000_000)
                return (ServiceResult.Refused("Enter how many you have, zero or more."), null);

            if (!await _context.Projects.AnyAsync(p => p.Id == projectId))
                return (ServiceResult.Missing(), null);

            ProjectItem? item;

            if (itemId == null)
            {
                item = new ProjectItem { ProjectId = projectId };
                _context.ProjectItems.Add(item);
            }
            else
            {
                item = await _context.ProjectItems.FirstOrDefaultAsync(i => i.Id == itemId && i.ProjectId == projectId);

                if (item == null)
                    return (ServiceResult.Missing(), null);
            }

            item.Description = description;
            item.PlannedAmount = Money.Round(request.PlannedAmount);
            item.Quantity = Math.Round(request.Quantity, 2);
            item.QuantityOnHand = Math.Round(request.QuantityOnHand, 2);
            item.Done = request.Done;

            await _context.SaveChangesAsync();

            return (ServiceResult.Ok($"{item.Description} was saved."), item.Id);
        }

        public async Task<ServiceResult> RemoveItemAsync(int projectId, int itemId)
        {
            var item = await _context.ProjectItems.FirstOrDefaultAsync(i => i.Id == itemId && i.ProjectId == projectId);

            if (item == null)
                return ServiceResult.Missing();

            _context.ProjectItems.Remove(item);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{item.Description} was removed.");
        }
    }
}
