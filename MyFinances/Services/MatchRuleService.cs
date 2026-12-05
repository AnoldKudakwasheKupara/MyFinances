using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// "When the description contains X, set the payer or payee and the
    /// category." Rules fill imported rows; they are learned when the
    /// person corrects a row in review or an imported entry, and can be
    /// added, changed and removed on the rules page. The longest matching
    /// text wins, so "spar avondale" beats "spar".
    /// </summary>
    public class MatchRuleService
    {
        private readonly ApplicationDbContext _context;
        private readonly CounterpartyService _counterparties;

        public MatchRuleService(ApplicationDbContext context, CounterpartyService counterparties)
        {
            _context = context;
            _counterparties = counterparties;
        }

        // Words that say how money moved, not who or what for.
        private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
        {
            "payment", "payments", "paid", "pay", "to", "from", "at", "for", "the", "a", "an", "and", "of", "in", "on",
            "transfer", "trf", "pos", "purchase", "purchases", "ref", "reference", "debit", "credit", "card", "txn",
            "received", "receive", "sent", "send", "you", "have", "has", "confirmed", "cash", "out", "withdrawal",
            "deposit", "online", "eft", "dr", "cr", "via", "by", "with", "your", "account", "acc", "new", "balance",
            "ecocash", "onemoney", "innbucks", "mukuru", "merchant", "usd", "zwg", "zar", "gbp", "eur"
        };

        public static string Normalize(string? text) =>
            Regex.Replace((text ?? string.Empty).ToLowerInvariant(), @"\s+", " ").Trim();

        /// <summary>
        /// The words of a description worth remembering: the first run of
        /// up to three words that are not figures, references or filler.
        /// "POS purchase SPAR Avondale 1234" gives "spar avondale".
        /// </summary>
        public static string KeyOf(string description)
        {
            var words = Regex.Split(Normalize(description), @"[^\p{L}\p{N}&'.-]+").Where(w => w.Length > 0).ToList();
            var run = new List<string>();

            foreach (var w in words)
            {
                var useful = !Filler.Contains(w) && !w.Any(char.IsDigit) && w.Trim('.', '-').Length > 1;

                if (useful)
                {
                    run.Add(w);

                    if (run.Count == 3)
                        break;
                }
                else if (run.Count > 0)
                    break;
            }

            var key = string.Join(" ", run);

            if (key.Length == 0 || !Normalize(description).Contains(key))
                key = Normalize(description);

            return key.Length > 100 ? key[..100] : key;
        }

        /// <summary>The best rule for a description: the longest text it contains.</summary>
        public static MatchRule? Best(IEnumerable<MatchRule> rules, string description)
        {
            var text = Normalize(description);

            return rules
                .Where(r => r.Contains.Length > 0 && text.Contains(r.Contains))
                .OrderByDescending(r => r.Contains.Length)
                .FirstOrDefault();
        }

        /// <summary>
        /// Remembers the payer and category for descriptions like this one:
        /// a rule for its key, made or brought up to date.
        /// </summary>
        public static async Task<MatchRule?> LearnAsync(ApplicationDbContext context, string description, int? counterpartyId, int? categoryId)
        {
            if (counterpartyId == null && categoryId == null)
                return null;

            var key = KeyOf(description);

            if (key.Length < 2)
                return null;

            var rule = context.MatchRules.Local.FirstOrDefault(r => r.Contains == key)
                       ?? await context.MatchRules.FirstOrDefaultAsync(r => r.Contains == key);

            if (rule == null)
            {
                rule = new MatchRule { Contains = key, Learned = true };
                context.MatchRules.Add(rule);
            }

            rule.CounterpartyId = counterpartyId ?? rule.CounterpartyId;
            rule.CategoryId = categoryId ?? rule.CategoryId;

            return rule;
        }

        public async Task<List<MatchRuleResponse>> ListAsync() =>
            (await _context.MatchRules.AsNoTracking().Include(r => r.Party).Include(r => r.Category)
                .OrderBy(r => r.Contains).ToListAsync())
                .Select(Map)
                .ToList();

        public static MatchRuleResponse Map(MatchRule r) =>
            new(r.Id, r.Contains, r.CounterpartyId, r.Party?.Name, r.CategoryId, r.Category?.Name, r.Learned, r.Used);

        public async Task<(ServiceResult Result, int? Id)> SaveAsync(int? id, MatchRuleRequest request)
        {
            var contains = Normalize(request.Contains);

            if (contains.Length < 2)
                return (ServiceResult.Refused("Enter at least two letters for the description to contain."), null);

            if (contains.Length > 100)
                return (ServiceResult.Refused("Keep the text to 100 characters."), null);

            if (request.CategoryId != null && !await _context.Categories.AnyAsync(c => c.Id == request.CategoryId))
                return (ServiceResult.Refused("Pick one of your categories."), null);

            var (party, problem) = await _counterparties.ResolveAsync(request.CounterpartyId, request.Counterparty, CounterpartyKind.Merchant);

            if (problem != null)
                return (ServiceResult.Refused(problem), null);

            if (party == null && request.CategoryId == null)
                return (ServiceResult.Refused("Pick a payer or payee, a category, or both."), null);

            if (await _context.MatchRules.AnyAsync(r => r.Contains == contains && r.Id != id))
                return (ServiceResult.Refused($"There is already a rule for \"{contains}\". Change that one instead."), null);

            MatchRule? rule;

            if (id == null)
            {
                rule = new MatchRule();
                _context.MatchRules.Add(rule);
            }
            else
            {
                rule = await _context.MatchRules.FirstOrDefaultAsync(r => r.Id == id);

                if (rule == null)
                    return (ServiceResult.Missing(), null);
            }

            rule.Contains = contains;
            rule.Party = party;

            if (party == null)
                rule.CounterpartyId = null;
            rule.CategoryId = request.CategoryId;
            rule.Learned = false;

            await _context.SaveChangesAsync();

            return (ServiceResult.Ok($"Rule saved: descriptions containing \"{contains}\" are filled in on the next import."), rule.Id);
        }

        public async Task<ServiceResult> DeleteAsync(int id)
        {
            var rule = await _context.MatchRules.FirstOrDefaultAsync(r => r.Id == id);

            if (rule == null)
                return ServiceResult.Missing();

            _context.MatchRules.Remove(rule);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"The rule for \"{rule.Contains}\" was removed. Rows already filled keep their values.");
        }
    }
}
