using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// The edit history of ledger rows: the fields a save changed, kept as
    /// shown (names, formatted amounts) and in a raw form Undo can put back.
    /// </summary>
    public static class TransactionHistory
    {
        public const string CreatedField = "Created";

        /// <summary>The fields the history follows, in the order they are listed.</summary>
        public static readonly string[] Fields =
        [
            "Date", "Type", "Description", "Amount", "AccountId", "ToAccountId", "ToAmount", "CategoryId",
            "CounterpartyId", "SpenderId", "ProjectId", "OutsideArrangement", "Intent", "Notes"
        ];

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Each followed field's value, in raw form.</summary>
        public static Dictionary<string, string?> Snapshot(Transaction t) => new()
        {
            ["Date"] = t.Date.ToString("yyyy-MM-dd", Inv),
            ["Type"] = t.Type.ToString(),
            ["Description"] = t.Description,
            ["Amount"] = t.Amount.ToString("0.00", Inv),
            ["AccountId"] = t.AccountId.ToString(Inv),
            ["ToAccountId"] = t.ToAccountId?.ToString(Inv),
            ["ToAmount"] = t.ToAmount?.ToString("0.00", Inv),
            ["CategoryId"] = t.CategoryId?.ToString(Inv),
            ["CounterpartyId"] = (t.CounterpartyId ?? t.Party?.Id)?.ToString(Inv),
            ["SpenderId"] = (t.SpenderId ?? t.Spender?.Id)?.ToString(Inv),
            ["ProjectId"] = t.ProjectId?.ToString(Inv),
            ["OutsideArrangement"] = t.OutsideArrangement == true ? "true" : null,
            ["Intent"] = t.Intent?.ToString(),
            ["Notes"] = t.Notes
        };

        public static TransactionChange Created(Transaction t, string by) => new()
        {
            TransactionId = t.Id,
            Batch = Guid.NewGuid(),
            ChangedAt = DateTime.UtcNow,
            ChangedBy = by,
            Field = CreatedField,
            NewValue = $"{t.Type.Text()} of {Money.Format(t.Amount, t.Currency)}"
        };

        /// <summary>The change rows for the fields that differ, sharing one batch.</summary>
        public static async Task<List<TransactionChange>> DiffAsync(
            ApplicationDbContext context, int transactionId,
            Dictionary<string, string?> before, Dictionary<string, string?> after, string by)
        {
            var batch = Guid.NewGuid();
            var now = DateTime.UtcNow;
            var list = new List<TransactionChange>();
            var currency = await context.Transactions.Where(t => t.Id == transactionId).Select(t => t.Currency).FirstAsync();

            foreach (var field in Fields)
            {
                var old = before.GetValueOrDefault(field);
                var now_ = after.GetValueOrDefault(field);

                if (old == now_)
                    continue;

                list.Add(new TransactionChange
                {
                    TransactionId = transactionId,
                    Batch = batch,
                    ChangedAt = now,
                    ChangedBy = by,
                    Field = field,
                    OldRaw = old,
                    OldValue = await ShowAsync(context, field, old, currency),
                    NewValue = await ShowAsync(context, field, now_, currency)
                });
            }

            return list;
        }

        /// <summary>A raw value as a person reads it: the name for an id, the amount with its currency.</summary>
        private static async Task<string?> ShowAsync(ApplicationDbContext context, string field, string? raw, Currency currency)
        {
            if (raw == null)
                return null;

            var id = int.TryParse(raw, NumberStyles.Integer, Inv, out var n) ? n : 0;

            return field switch
            {
                "Date" => DateOnly.ParseExact(raw, "yyyy-MM-dd", Inv).ToString("d MMM yyyy", Inv),
                "Amount" => Money.Format(decimal.Parse(raw, Inv), currency),
                "ToAmount" => decimal.Parse(raw, Inv).ToString("#,##0.00", Inv),
                "Type" => Enum.TryParse<TransactionType>(raw, out var type) ? type.Text() : raw,
                "AccountId" or "ToAccountId" => await context.Accounts.Where(a => a.Id == id).Select(a => a.Name).FirstOrDefaultAsync() ?? raw,
                "CategoryId" => await context.Categories.Where(c => c.Id == id).Select(c => c.Name).FirstOrDefaultAsync() ?? raw,
                "CounterpartyId" => await context.Counterparties.Where(c => c.Id == id).Select(c => c.Name).FirstOrDefaultAsync() ?? raw,
                "SpenderId" => await context.HouseholdMembers.Where(m => m.Id == id).Select(m => m.Name).FirstOrDefaultAsync() ?? raw,
                "ProjectId" => await context.Projects.Where(p => p.Id == id).Select(p => p.Name).FirstOrDefaultAsync() ?? raw,
                "OutsideArrangement" => raw == "true" ? "Yes" : "No",
                "Intent" => raw,
                _ => raw.Length > 1000 ? raw[..1000] : raw
            };
        }
    }

    /// <summary>
    /// A ledger row's history, and Undo: the last save can be taken back
    /// for <see cref="Capture.UndoMinutes"/> minutes. Undoing a new entry
    /// deletes it; undoing an edit puts the earlier values back (itself
    /// written to the history, so it can be undone too). Rows written by
    /// bills, debts and goals are undone there, by their own rules.
    /// </summary>
    public class HistoryService
    {
        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;

        public HistoryService(ApplicationDbContext context, LedgerService ledger)
        {
            _context = context;
            _ledger = ledger;
        }

        public async Task<TransactionHistoryResponse?> GetAsync(int transactionId)
        {
            var t = await _context.Transactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == transactionId);

            if (t == null)
                return null;

            var changes = await _context.TransactionChanges.AsNoTracking()
                .Where(c => c.TransactionId == transactionId)
                .OrderByDescending(c => c.ChangedAt).ThenBy(c => c.Id)
                .ToListAsync();

            var created = changes.FirstOrDefault(c => c.Field == TransactionHistory.CreatedField);
            var (canUndo, text) = UndoState(t, changes, DateTime.UtcNow);

            return new TransactionHistoryResponse(
                t.Id,
                DateTime.SpecifyKind(t.CreatedAt, DateTimeKind.Utc),
                created?.ChangedBy ?? "website",
                changes
                    .Where(c => c.Field != TransactionHistory.CreatedField)
                    .Select(c => new TransactionChangeResponse(DateTime.SpecifyKind(c.ChangedAt, DateTimeKind.Utc), c.ChangedBy, c.Field,
                        Capture.FieldLabel(c.Field), c.OldValue, c.NewValue))
                    .ToList(),
                canUndo,
                text);
        }

        private static (bool CanUndo, string? Text) UndoState(Transaction t, List<TransactionChange> changes, DateTime now)
        {
            if (t.IsLinked)
                return (false, null);

            var last = changes.OrderByDescending(c => c.ChangedAt).FirstOrDefault();
            var at = last?.ChangedAt ?? t.CreatedAt;

            // One step only: an undo is not itself undone (that would be a redo).
            if (last?.ChangedBy == "undo"
                || now - DateTime.SpecifyKind(at, DateTimeKind.Utc) > TimeSpan.FromMinutes(Capture.UndoMinutes))
                return (false, null);

            return last == null || last.Field == TransactionHistory.CreatedField
                ? (true, "Undo removes this new entry.")
                : (true, "Undo puts back the values before the last change.");
        }

        public async Task<(ServiceResult Result, bool Deleted)> UndoAsync(int id)
        {
            var t = await _context.Transactions.AsNoTracking().Include(x => x.Party).Include(x => x.Spender).FirstOrDefaultAsync(x => x.Id == id);

            if (t == null)
                return (ServiceResult.Missing(), false);

            if (t.IsLinked)
                return (ServiceResult.Refused(LedgerService.LinkedMessage(t)), false);

            var changes = await _context.TransactionChanges.AsNoTracking()
                .Where(c => c.TransactionId == id)
                .OrderByDescending(c => c.ChangedAt).ThenByDescending(c => c.Id)
                .ToListAsync();

            var (canUndo, _) = UndoState(t, changes, DateTime.UtcNow);

            if (!canUndo)
                return (ServiceResult.Refused(changes.FirstOrDefault()?.ChangedBy == "undo"
                    ? "That change has already been undone. You can still change or delete the entry."
                    : "It is too late to undo this. You can still change or delete the entry."), false);

            var last = changes.FirstOrDefault();

            if (last == null || last.Field == TransactionHistory.CreatedField)
            {
                var deleted = await _ledger.DeleteAsync(id);

                return deleted.Succeeded
                    ? (ServiceResult.Ok("Undone. The entry was removed."), true)
                    : (deleted, false);
            }

            var batch = changes.Where(c => c.Batch == last.Batch).ToList();
            var input = InputOf(t);

            foreach (var c in batch)
                Restore(input, c.Field, c.OldRaw);

            input.Source = "undo";

            var result = await _ledger.UpdateAsync(id, input);

            return result.Succeeded
                ? (ServiceResult.Ok("Undone. The entry is back as it was."), false)
                : (result, false);
        }

        /// <summary>The row as a request that would save it unchanged.</summary>
        public static TransactionInput InputOf(Transaction t) => new()
        {
            Type = t.Type,
            Date = t.Date,
            Description = t.Description,
            Amount = t.Amount,
            AccountId = t.AccountId,
            ToAccountId = t.ToAccountId,
            ToAmount = t.ToAmount,
            CategoryId = t.CategoryId,
            CounterpartyId = t.CounterpartyId,
            SpenderId = t.SpenderId,
            ProjectId = t.ProjectId ?? 0,
            OutsideArrangement = t.OutsideArrangement ?? false,
            Intent = t.Intent ?? TransactionIntent.None,
            Notes = t.Notes
        };

        private static void Restore(TransactionInput input, string field, string? raw)
        {
            var inv = CultureInfo.InvariantCulture;
            int? Id() => raw == null ? null : int.Parse(raw, inv);

            switch (field)
            {
                case "Date": input.Date = DateOnly.ParseExact(raw!, "yyyy-MM-dd", inv); break;
                case "Type": input.Type = Enum.Parse<TransactionType>(raw!); break;
                case "Description": input.Description = raw ?? string.Empty; break;
                case "Amount": input.Amount = decimal.Parse(raw!, inv); break;
                case "AccountId": input.AccountId = Id()!.Value; break;
                case "ToAccountId": input.ToAccountId = Id(); break;
                case "ToAmount": input.ToAmount = raw == null ? null : decimal.Parse(raw, inv); break;
                case "CategoryId": input.CategoryId = Id(); break;
                case "CounterpartyId": input.CounterpartyId = Id(); input.Counterparty = null; break;
                case "SpenderId": input.SpenderId = Id(); input.Spender = null; break;
                case "ProjectId": input.ProjectId = Id() ?? 0; break;
                case "OutsideArrangement": input.OutsideArrangement = raw == "true"; break;
                case "Intent": input.Intent = raw == null ? TransactionIntent.None : Enum.Parse<TransactionIntent>(raw); break;
                case "Notes": input.Notes = raw; break;
            }
        }
    }
}
