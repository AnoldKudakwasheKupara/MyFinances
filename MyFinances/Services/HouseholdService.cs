using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// The people in the household whose spending is recorded. There is
    /// always one account holder, the person themselves, made the first
    /// time it is needed; the rest are added by hand or by naming them
    /// on an expense. A name is one person whatever its spacing or case.
    /// </summary>
    public class HouseholdService
    {
        private readonly ApplicationDbContext _context;
        private readonly UserPreferences _preferences;
        private readonly CurrentUser _currentUser;

        public HouseholdService(ApplicationDbContext context, UserPreferences preferences, CurrentUser currentUser)
        {
            _context = context;
            _preferences = preferences;
            _currentUser = currentUser;
        }

        /// <summary>Everyone, the account holder first, with what each has spent.</summary>
        public async Task<List<MemberResponse>> ListAsync(int? onlyId = null)
        {
            await AccountHolderAsync(save: true);

            var settings = await _preferences.GetAsync();
            var reporting = settings.ReportingCurrency;

            var members = await _context.HouseholdMembers
                .AsNoTracking()
                .Where(m => onlyId == null || m.Id == onlyId)
                .ToListAsync();

            var spent = await _context.Transactions
                .AsNoTracking()
                .Where(t => t.SpenderId != null && t.Type == TransactionType.Expense && (onlyId == null || t.SpenderId == onlyId))
                .GroupBy(t => t.SpenderId!.Value)
                .Select(g => new
                {
                    g.Key,
                    Count = g.Count(),
                    Amount = g.Where(t => t.ReportingCurrency == reporting).Sum(t => t.ReportingAmount ?? 0),
                    Last = g.Max(t => t.Date)
                })
                .ToDictionaryAsync(x => x.Key);

            return members
                .OrderBy(m => m.Role != HouseholdRole.AccountHolder)
                .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(m =>
                {
                    var s = spent.GetValueOrDefault(m.Id);

                    return new MemberResponse(
                        m.Id,
                        m.Name,
                        m.Role,
                        m.IsActive,
                        s?.Count ?? 0,
                        s?.Amount ?? 0,
                        reporting,
                        s?.Last);
                })
                .ToList();
        }

        public async Task<MemberResponse?> GetAsync(int id) =>
            (await ListAsync(id)).FirstOrDefault();

        /// <summary>
        /// The account holder: the person themselves, named from their
        /// profile (or "Me"). Made the first time it is needed; when
        /// <paramref name="save"/> is false it is saved with the caller's change.
        /// </summary>
        public async Task<HouseholdMember> AccountHolderAsync(bool save = false)
        {
            var pending = _context.HouseholdMembers.Local.FirstOrDefault(m => m.Role == HouseholdRole.AccountHolder);

            if (pending != null)
                return pending;

            var existing = await _context.HouseholdMembers.FirstOrDefaultAsync(m => m.Role == HouseholdRole.AccountHolder);

            if (existing != null)
                return existing;

            var userId = _currentUser.RequiredUserId;
            var fullName = await _context.Users.Where(u => u.Id == userId).Select(u => u.FullName).FirstOrDefaultAsync();
            var name = Counterparties.Clean(fullName);

            var holder = new HouseholdMember
            {
                Name = name.Length == 0 ? "Me" : name.Length > Household.MaxName ? name[..Household.MaxName] : name,
                Role = HouseholdRole.AccountHolder
            };

            _context.HouseholdMembers.Add(holder);

            if (!save)
                return holder;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) when (DbErrors.IsDuplicateKey(ex))
            {
                // Another request made it first.
                _context.Entry(holder).State = EntityState.Detached;

                return await _context.HouseholdMembers.FirstAsync(m => m.Role == HouseholdRole.AccountHolder);
            }

            return holder;
        }

        /// <summary>
        /// The spender an expense names: by id, else by name (found, or
        /// added and saved along with the entry). Neither means not recorded.
        /// </summary>
        public async Task<(HouseholdMember? Member, string? Error)> ResolveAsync(int? id, string? name)
        {
            if (id != null)
            {
                var found = await _context.HouseholdMembers.FirstOrDefaultAsync(m => m.Id == id);
                return found == null ? (null, "Pick someone in your household.") : (found, null);
            }

            var clean = Counterparties.Clean(name);

            if (clean.Length == 0)
                return (null, null);

            if (clean.Length > Household.MaxName)
                return (null, $"Keep the name to {Household.MaxName} characters.");

            // The account holder is on the list before any name is matched,
            // so their own name finds them rather than making a second one.
            await AccountHolderAsync();

            var key = Counterparties.Normalize(clean);

            var match = _context.HouseholdMembers.Local.FirstOrDefault(m => Counterparties.Normalize(m.Name) == key)
                ?? (await _context.HouseholdMembers.ToListAsync()).FirstOrDefault(m => Counterparties.Normalize(m.Name) == key);

            if (match != null)
                return (match, null);

            var member = new HouseholdMember { Name = clean, Role = HouseholdRole.Other };
            _context.HouseholdMembers.Add(member);

            return (member, null);
        }

        public async Task<(ServiceResult Result, int? Id)> SaveAsync(int? id, MemberRequest request)
        {
            var name = Counterparties.Clean(request.Name);

            if (name.Length == 0)
                return (ServiceResult.Refused("Enter a name."), null);

            if (name.Length > Household.MaxName)
                return (ServiceResult.Refused($"Keep the name to {Household.MaxName} characters."), null);

            var holder = await AccountHolderAsync(save: true);
            var key = Counterparties.Normalize(name);

            var clash = (await _context.HouseholdMembers.AsNoTracking().Where(m => m.Id != id).ToListAsync())
                .FirstOrDefault(m => Counterparties.Normalize(m.Name) == key);

            if (clash != null)
                return (ServiceResult.Refused($"{clash.Name} is already in your household."), null);

            HouseholdMember? member;

            if (id == null)
            {
                member = new HouseholdMember();
                _context.HouseholdMembers.Add(member);
            }
            else
            {
                member = await _context.HouseholdMembers.FirstOrDefaultAsync(m => m.Id == id);

                if (member == null)
                    return (ServiceResult.Missing(), null);
            }

            if (member.Role == HouseholdRole.AccountHolder && id != null)
            {
                // The account holder stays who they are, and in the pickers.
                if (!request.IsActive)
                    return (ServiceResult.Refused("The account holder stays in the pickers. Rename them if the name is not right."), null);
            }
            else if (request.Role == HouseholdRole.AccountHolder)
            {
                return (ServiceResult.Refused($"{holder.Name} is the account holder. Pick partner, child or other."), null);
            }
            else
            {
                member.Role = request.Role;
            }

            member.Name = name;
            member.IsActive = member.Role == HouseholdRole.AccountHolder || request.IsActive;

            await _context.SaveChangesAsync();

            return (ServiceResult.Ok(id == null ? $"{name} was added." : $"{name} was updated."), member.Id);
        }

        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var member = await _context.HouseholdMembers.FirstOrDefaultAsync(m => m.Id == id);

            if (member == null)
                return ServiceResult.Missing();

            if (member.Role == HouseholdRole.AccountHolder)
                return ServiceResult.Refused("The account holder stays on the list. Rename them if the name is not right.");

            if (await _context.Transactions.AnyAsync(t => t.SpenderId == id))
                return ServiceResult.Refused($"{member.Name} is named on entries. Hide them from the pickers instead.");

            if (await _context.PlanLines.AnyAsync(l => l.MemberId == id))
                return ServiceResult.Refused($"{member.Name} has an allowance in your plan. Hide them from the pickers instead.");

            _context.HouseholdMembers.Remove(member);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{member.Name} was deleted.");
        }
    }
}
