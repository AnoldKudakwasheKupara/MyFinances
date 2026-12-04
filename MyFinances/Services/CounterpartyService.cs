using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Payers and payees: who money comes from and goes to. A name is
    /// one person whatever its spacing or case, so typing an existing
    /// name finds it rather than making a second one.
    /// </summary>
    public class CounterpartyService
    {
        private readonly ApplicationDbContext _context;
        private readonly UserPreferences _preferences;

        public CounterpartyService(ApplicationDbContext context, UserPreferences preferences)
        {
            _context = context;
            _preferences = preferences;
        }

        /// <summary>Everyone, with how often each is used and what went each way.</summary>
        public async Task<List<CounterpartyResponse>> ListAsync(int? onlyId = null)
        {
            var settings = await _preferences.GetAsync();
            var reporting = settings.ReportingCurrency;

            var people = await _context.Counterparties
                .AsNoTracking()
                .Where(c => onlyId == null || c.Id == onlyId)
                .OrderBy(c => c.Name)
                .ToListAsync();

            var entries = await _context.Transactions
                .AsNoTracking()
                .Where(t => t.CounterpartyId != null && (onlyId == null || t.CounterpartyId == onlyId))
                .GroupBy(t => new { Id = t.CounterpartyId!.Value, t.Type })
                .Select(g => new
                {
                    g.Key.Id,
                    g.Key.Type,
                    Count = g.Count(),
                    Amount = g.Where(t => t.ReportingCurrency == reporting).Sum(t => t.ReportingAmount ?? 0),
                    Last = g.Max(t => t.Date)
                })
                .ToListAsync();

            var debts = await _context.Debts
                .AsNoTracking()
                .Where(d => d.CounterpartyId != null && (onlyId == null || d.CounterpartyId == onlyId))
                .GroupBy(d => d.CounterpartyId!.Value)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

            return people.Select(c =>
            {
                var mine = entries.Where(e => e.Id == c.Id).ToList();
                var income = mine.Where(e => e.Type == TransactionType.Income).ToList();
                var expense = mine.Where(e => e.Type == TransactionType.Expense).ToList();

                return new CounterpartyResponse(
                    c.Id,
                    c.Name,
                    c.Kind,
                    c.Relationship,
                    c.Notes,
                    c.IsActive,
                    income.Sum(e => e.Count),
                    expense.Sum(e => e.Count),
                    debts.GetValueOrDefault(c.Id),
                    income.Sum(e => e.Amount),
                    expense.Sum(e => e.Amount),
                    reporting,
                    mine.Count == 0 ? null : mine.Max(e => e.Last));
            }).ToList();
        }

        public async Task<CounterpartyResponse?> GetAsync(int id) =>
            (await ListAsync(id)).FirstOrDefault();

        /// <summary>
        /// The payer or payee an entry names: by id, else by name (found,
        /// or added and saved along with the entry). Neither means none.
        /// </summary>
        public async Task<(Counterparty? Party, string? Error)> ResolveAsync(
            int? id,
            string? name,
            CounterpartyKind kindIfNew = CounterpartyKind.Person)
        {
            if (id != null)
            {
                var found = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == id);
                return found == null ? (null, "Pick one of your payers and payees.") : (found, null);
            }

            var clean = Counterparties.Clean(name);

            if (clean.Length == 0)
                return (null, null);

            if (clean.Length > Counterparties.MaxName)
                return (null, $"Keep the name to {Counterparties.MaxName} characters.");

            return (await FindOrAddAsync(clean, kindIfNew), null);
        }

        /// <summary>The one of that name, else a new one added to the context (saved with the caller's change).</summary>
        public async Task<Counterparty> FindOrAddAsync(string name, CounterpartyKind kindIfNew)
        {
            var clean = Counterparties.Clean(name);
            var key = Counterparties.Normalize(clean);

            // One being added in this same change (a debt and its opening entry) counts too.
            var pending = _context.Counterparties.Local.FirstOrDefault(c => c.NormalizedName == key);

            if (pending != null)
                return pending;

            var existing = await _context.Counterparties.FirstOrDefaultAsync(c => c.NormalizedName == key);

            if (existing != null)
                return existing;

            var party = new Counterparty { Name = clean, NormalizedName = key, Kind = kindIfNew };
            _context.Counterparties.Add(party);

            return party;
        }

        public async Task<(ServiceResult Result, int? Id)> SaveAsync(int? id, CounterpartyRequest request)
        {
            var name = Counterparties.Clean(request.Name);

            if (name.Length == 0)
                return (ServiceResult.Refused("Enter a name."), null);

            if (name.Length > Counterparties.MaxName)
                return (ServiceResult.Refused($"Keep the name to {Counterparties.MaxName} characters."), null);

            var key = Counterparties.Normalize(name);

            var clash = await _context.Counterparties
                .Where(c => c.NormalizedName == key && c.Id != id)
                .Select(c => c.Name)
                .FirstOrDefaultAsync();

            if (clash != null)
                return (ServiceResult.Refused($"{clash} is already on your list. To make them one, merge them."), null);

            Counterparty? party;

            if (id == null)
            {
                party = new Counterparty();
                _context.Counterparties.Add(party);
            }
            else
            {
                party = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == id);

                if (party == null)
                    return (ServiceResult.Missing(), null);
            }

            var renamed = party.Name != name;

            party.Name = name;
            party.NormalizedName = key;
            party.Kind = request.Kind;
            party.Relationship = Trimmed(request.Relationship, 40);
            party.Notes = Trimmed(request.Notes, 1000);
            party.IsActive = request.IsActive;

            await _context.InTransactionAsync(async () =>
            {
                await _context.SaveChangesAsync();

                // Debts show the name as text too; it follows.
                if (renamed && id != null)
                {
                    await _context.Debts
                        .Where(d => d.CounterpartyId == party.Id)
                        .ExecuteUpdateAsync(u => u.SetProperty(d => d.Counterparty, name));
                }

                return true;
            });

            return (ServiceResult.Ok(id == null ? $"{name} was added." : $"{name} was updated."), party.Id);
        }

        /// <summary>
        /// For a name entered twice: every entry and debt of one moves to
        /// the other, and the first is removed. Nothing about the money changes.
        /// </summary>
        public async Task<ServiceResult> MergeAsync(int fromId, int intoId)
        {
            if (fromId == intoId)
                return ServiceResult.Refused("Pick a different one to merge into.");

            var from = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == fromId);
            var into = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == intoId);

            if (from == null)
                return ServiceResult.Missing();

            if (into == null)
                return ServiceResult.Refused("Pick one of your payers and payees to merge into.");

            await _context.InTransactionAsync(async () =>
            {
                await _context.Transactions
                    .Where(t => t.CounterpartyId == fromId)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.CounterpartyId, intoId));

                await _context.PlanIncomes
                    .Where(i => i.CounterpartyId == fromId)
                    .ExecuteUpdateAsync(u => u.SetProperty(i => i.CounterpartyId, intoId));

                await _context.PlanLines
                    .Where(l => l.CounterpartyId == fromId)
                    .ExecuteUpdateAsync(u => u.SetProperty(l => l.CounterpartyId, intoId));

                // An arrangement moves across unless the other already has one, which is kept.
                if (!await _context.Arrangements.AnyAsync(a => a.CounterpartyId == intoId))
                {
                    await _context.Arrangements
                        .Where(a => a.CounterpartyId == fromId)
                        .ExecuteUpdateAsync(u => u.SetProperty(a => a.CounterpartyId, intoId));
                }

                await _context.Debts
                    .Where(d => d.CounterpartyId == fromId)
                    .ExecuteUpdateAsync(u => u
                        .SetProperty(d => d.CounterpartyId, intoId)
                        .SetProperty(d => d.Counterparty, into.Name));

                if (into.Notes == null && from.Notes != null)
                    into.Notes = from.Notes;

                if (into.Relationship == null && from.Relationship != null)
                    into.Relationship = from.Relationship;

                into.IsActive = into.IsActive || from.IsActive;

                _context.Counterparties.Remove(from);
                await _context.SaveChangesAsync();

                return true;
            });

            return ServiceResult.Ok($"{from.Name} was merged into {into.Name}.");
        }

        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var party = await _context.Counterparties.FirstOrDefaultAsync(c => c.Id == id);

            if (party == null)
                return ServiceResult.Missing();

            if (await _context.Transactions.AnyAsync(t => t.CounterpartyId == id) ||
                await _context.Debts.AnyAsync(d => d.CounterpartyId == id))
            {
                return ServiceResult.Refused(
                    $"{party.Name} is used by entries or debts. Hide them from the pickers instead, or merge them into another.");
            }

            if (await _context.PlanIncomes.AnyAsync(i => i.CounterpartyId == id))
            {
                return ServiceResult.Refused(
                    $"{party.Name} is an income in your plan. Hide them from the pickers instead, or merge them into another.");
            }

            if (await _context.PlanLines.AnyAsync(l => l.CounterpartyId == id))
            {
                return ServiceResult.Refused(
                    $"{party.Name} is a sub-line in your plan. Hide them from the pickers instead, or merge them into another.");
            }

            _context.Counterparties.Remove(party);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{party.Name} was deleted.");
        }

        /// <summary>The kind a debt's other side most likely is, for a name seen first on a debt.</summary>
        public static CounterpartyKind KindFor(DebtType type) => type switch
        {
            DebtType.BankLoan or DebtType.Mortgage or DebtType.CreditCard or DebtType.HirePurchase => CounterpartyKind.Organisation,
            _ => CounterpartyKind.Person
        };

        private static string? Trimmed(string? text, int max)
        {
            var t = text?.Trim();

            if (string.IsNullOrEmpty(t))
                return null;

            return t.Length > max ? t[..max] : t;
        }
    }
}
