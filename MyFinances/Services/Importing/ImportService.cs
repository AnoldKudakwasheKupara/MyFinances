using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services.Importing
{
    /// <summary>
    /// Imports: a CSV or .xlsx file read through a column mapping, or a
    /// pasted statement. Every row waits in review (<see cref="ImportRow"/>)
    /// and nothing reaches the ledger until the person posts it. Rules fill
    /// the payer and category; a row that looks like an entry already in
    /// the ledger (same date, amount and account) is flagged, never
    /// blocked. A balances sheet is offered as the starting position.
    /// </summary>
    public class ImportService
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;
        private readonly CounterpartyService _counterparties;
        private readonly StartService _start;
        private Dictionary<int, Account>? _accounts;

        public ImportService(ApplicationDbContext context, LedgerService ledger, CounterpartyService counterparties, StartService start)
        {
            _context = context;
            _ledger = ledger;
            _counterparties = counterparties;
            _start = start;
        }

        // ---------- Reading ----------

        /// <summary>
        /// Reads a file into one batch per sheet with something in it,
        /// guessing the columns (or using the mapping given, or the one
        /// last used for the same columns).
        /// </summary>
        public async Task<(ServiceResult Result, List<int> BatchIds)> UploadAsync(Stream file, string fileName, int? accountId, ImportMapping? mapping)
        {
            List<Table> tables;

            try
            {
                tables = TableReader.Read(file, fileName);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or ArgumentException or InvalidOperationException)
            {
                return (ServiceResult.Refused("This file could not be read. Save it as .csv or .xlsx and try again."), []);
            }

            tables = tables.Where(t => t.Rows.Count > 0).ToList();

            if (tables.Count == 0)
                return (ServiceResult.Refused("There is nothing in this file to import."), []);

            if (accountId != null && !await _context.Accounts.AnyAsync(a => a.Id == accountId))
                return (ServiceResult.Refused("Pick one of your accounts."), []);

            var ids = new List<int>();

            foreach (var table in tables)
            {
                var (headers, body) = SplitHeader(table.Rows);
                var map = mapping ?? await RememberedAsync(headers) ?? Guess(headers, body);
                var kind = KindOf(map);
                var source = tables.Count > 1 ? $"{fileName} · {table.Name}" : fileName;

                var batch = new ImportBatch
                {
                    Source = source.Length > 200 ? source[..200] : source,
                    Kind = kind,
                    AccountId = accountId,
                    Headers = JsonSerializer.Serialize(headers, Json),
                    Mapping = JsonSerializer.Serialize(map, Json)
                };

                var line = headers.Count > 0 && LooksLikeHeader(table.Rows[0]) ? 1 : 0;

                foreach (var cells in body.Take(Contracts.Capture.MaxRows))
                {
                    line++;
                    batch.Rows.Add(new ImportRow { Line = line, Raw = Raw(cells) });
                }

                _context.ImportBatches.Add(batch);
                await ReadRowsAsync(batch, map);
                await _context.SaveChangesAsync();
                ids.Add(batch.Id);
            }

            var count = await _context.ImportRows.CountAsync(r => ids.Contains(r.BatchId));

            return (ServiceResult.Ok($"{count} row(s) read and waiting for your review. Nothing has been added yet."), ids);
        }

        /// <summary>Reads pasted bank or mobile-money text into a batch for review.</summary>
        public async Task<(ServiceResult Result, int? BatchId)> PasteAsync(ImportPasteRequest request, DateOnly today)
        {
            if (string.IsNullOrWhiteSpace(request.Text))
                return (ServiceResult.Refused("Paste the text of your statement or messages first."), null);

            if (request.AccountId != null && !await _context.Accounts.AnyAsync(a => a.Id == request.AccountId))
                return (ServiceResult.Refused("Pick one of your accounts."), null);

            var lines = StatementParser.Parse(request.Text, today);

            if (lines.Count == 0)
                return (ServiceResult.Refused("No amounts were found in the text. Each entry needs at least an amount, such as 12.50."), null);

            var batch = new ImportBatch { Source = "Pasted statement", Kind = ImportKind.Pasted, AccountId = request.AccountId };
            var rules = await _context.MatchRules.ToListAsync();

            foreach (var p in lines)
            {
                var row = new ImportRow
                {
                    Line = p.Line,
                    Raw = p.Raw,
                    Date = p.Date,
                    Description = Cut(p.Description, 200),
                    Amount = p.Amount,
                    Type = p.Type,
                    Currency = p.Currency,
                    AccountId = request.AccountId,
                    Payer = p.Payer == null ? null : Cut(p.Payer, 100),
                    Balance = p.Balance
                };

                batch.Rows.Add(row);
            }

            _context.ImportBatches.Add(batch);
            await FinishRowsAsync(batch, rules);
            await _context.SaveChangesAsync();

            return (ServiceResult.Ok($"{batch.Rows.Count} entr{(batch.Rows.Count == 1 ? "y" : "ies")} read and waiting for your review. Nothing has been added yet."), batch.Id);
        }

        /// <summary>Reads the waiting rows again with another column mapping.</summary>
        public async Task<ServiceResult> MapAsync(int batchId, ImportMapping mapping)
        {
            var batch = await _context.ImportBatches.Include(b => b.Rows).FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch == null)
                return ServiceResult.Missing();

            if (batch.Kind == ImportKind.Pasted)
                return ServiceResult.Refused("A pasted statement has no columns to change. Correct the rows instead.");

            batch.Mapping = JsonSerializer.Serialize(mapping, Json);
            batch.Kind = KindOf(mapping);
            await ReadRowsAsync(batch, mapping);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok("The rows were read again with these columns.");
        }

        public static ImportKind KindOf(ImportMapping m) =>
            m.Balance != null && m.Account != null && m.Amount == null && m.Debit == null && m.Credit == null
                ? ImportKind.Balances
                : ImportKind.Transactions;

        private async Task<ImportMapping?> RememberedAsync(List<string> headers)
        {
            if (headers.Count == 0)
                return null;

            var key = JsonSerializer.Serialize(headers, Json);
            var mapping = await _context.ImportBatches.AsNoTracking()
                .Where(b => b.Headers == key && b.Mapping != null)
                .OrderByDescending(b => b.Id)
                .Select(b => b.Mapping)
                .FirstOrDefaultAsync();

            return mapping == null ? null : JsonSerializer.Deserialize<ImportMapping>(mapping, Json);
        }

        private static string Raw(string[] cells) => Cut(JsonSerializer.Serialize(cells, Json), 1000);

        private static string[] Cells(string raw)
        {
            try
            {
                return JsonSerializer.Deserialize<string[]>(raw, Json) ?? [];
            }
            catch (JsonException)
            {
                return [raw];
            }
        }

        public static List<string> HeadersOf(ImportBatch b) =>
            b.Headers == null ? [] : JsonSerializer.Deserialize<List<string>>(b.Headers, Json) ?? [];

        public static ImportMapping? MappingOf(ImportBatch b) =>
            b.Mapping == null ? null : JsonSerializer.Deserialize<ImportMapping>(b.Mapping, Json);

        /// <summary>The first row is the column names when it has words and no figures, else there are none.</summary>
        public static (List<string> Headers, List<string[]> Body) SplitHeader(List<string[]> rows)
        {
            if (rows.Count > 0 && LooksLikeHeader(rows[0]))
                return (rows[0].Select(h => h.Trim()).ToList(), rows.Skip(1).ToList());

            var width = rows.Count == 0 ? 0 : rows.Max(r => r.Length);

            return (Enumerable.Range(1, width).Select(i => $"Column {i}").ToList(), rows);
        }

        private static bool LooksLikeHeader(string[] row)
        {
            var filled = row.Where(c => c.Length > 0).ToList();

            return filled.Count >= 2 && filled.All(c => ParseAmount(c) == null && ParseDate(c, true) == null);
        }

        private static readonly (string Field, string[] Words)[] Keys =
        [
            ("Date", ["transaction date", "posting date", "value date", "date", "posted", "when"]),
            ("Debit", ["debit", "money out", "paid out", "withdrawal", "withdrawals", "out", "dr", "spent", "expense"]),
            ("Credit", ["credit", "money in", "paid in", "deposit", "deposits", "in", "cr", "received", "income"]),
            ("Balance", ["closing balance", "balance", "bal"]),
            ("Amount", ["amount", "value", "sum", "total", "amt"]),
            ("Currency", ["currency", "ccy", "cur"]),
            ("Account", ["account", "wallet", "account name"]),
            ("Category", ["category", "categories", "budget", "group"]),
            ("Payer", ["payee", "payer", "counterparty", "recipient", "merchant", "who", "paid to", "from/to", "to/from"]),
            ("Description", ["description", "details", "narrative", "particulars", "memo", "reference", "narration", "item", "name", "note", "notes", "transaction"])
        ];

        /// <summary>Guesses which column holds what from the column names, then from the figures.</summary>
        public static ImportMapping Guess(List<string> headers, List<string[]> body)
        {
            var m = new ImportMapping();
            var taken = new HashSet<int>();

            void Set(string field, int i)
            {
                taken.Add(i);

                switch (field)
                {
                    case "Date": m.Date ??= i; break;
                    case "Debit": m.Debit ??= i; break;
                    case "Credit": m.Credit ??= i; break;
                    case "Balance": m.Balance ??= i; break;
                    case "Amount": m.Amount ??= i; break;
                    case "Currency": m.Currency ??= i; break;
                    case "Account": m.Account ??= i; break;
                    case "Category": m.Category ??= i; break;
                    case "Payer": m.Payer ??= i; break;
                    case "Description": m.Description ??= i; break;
                }
            }

            // Exact names first, then names that contain a key word.
            foreach (var exact in new[] { true, false })
            {
                foreach (var (field, words) in Keys)
                {
                    for (var i = 0; i < headers.Count; i++)
                    {
                        if (taken.Contains(i))
                            continue;

                        var h = MatchRuleService.Normalize(headers[i]);

                        if (exact ? words.Contains(h) : words.Any(w => w.Length > 3 && h.Contains(w)))
                        {
                            Set(field, i);
                            break;
                        }
                    }
                }
            }

            var sample = body.Take(30).ToList();
            var width = Math.Max(headers.Count, sample.Count == 0 ? 0 : sample.Max(r => r.Length));
            string Cell(string[] r, int i) => i < r.Length ? r[i] : "";

            // No names to go by: the column of dates, the column of figures, the longest text.
            if (m.Date == null)
            {
                for (var i = 0; i < width; i++)
                    if (!taken.Contains(i) && sample.Count > 0 && sample.Count(r => ParseDate(Cell(r, i), true) != null) * 2 > sample.Count)
                    {
                        Set("Date", i);
                        break;
                    }
            }

            if (m.Amount == null && m.Debit == null && m.Credit == null && m.Balance == null)
            {
                for (var i = 0; i < width; i++)
                    if (!taken.Contains(i) && sample.Count > 0 && sample.Count(r => ParseAmount(Cell(r, i)) != null) * 2 > sample.Count)
                    {
                        Set("Amount", i);
                        break;
                    }
            }

            if (m.Description == null)
            {
                var best = -1;
                var length = 0.0;

                for (var i = 0; i < width; i++)
                {
                    if (taken.Contains(i) || sample.Count == 0)
                        continue;

                    var avg = sample.Average(r => ParseAmount(Cell(r, i)) == null ? Cell(r, i).Length : 0);

                    if (avg > length)
                    {
                        length = avg;
                        best = i;
                    }
                }

                if (best >= 0)
                    Set("Description", best);
            }

            // A lone amount column with no negative figures is a list of spending.
            if (m.Amount is { } a)
                m.PositiveIsIncome = sample.Any(r => ParseAmount(Cell(r, a)) < 0);

            // Day first unless a date says otherwise (13/01 is day first, 01/13 is not).
            if (m.Date is { } d)
                m.DayFirst = !sample.Any(r => Regex.Match(Cell(r, d), @"^(\d{1,2})[/.-](\d{1,2})[/.-]") is { Success: true } x && int.Parse(x.Groups[2].Value) > 12);

            return m;
        }

        /// <summary>Fills every waiting row from its cells through the mapping.</summary>
        private async Task ReadRowsAsync(ImportBatch batch, ImportMapping m)
        {
            var accounts = await _context.Accounts.AsNoTracking().ToListAsync();
            var categories = await _context.Categories.AsNoTracking().ToListAsync();
            var rules = await _context.MatchRules.ToListAsync();

            foreach (var row in batch.Rows.Where(r => r.Status != ImportRowStatus.Posted))
            {
                var cells = Cells(row.Raw);
                string? Cell(int? i) => i is { } n && n >= 0 && n < cells.Length && cells[n].Length > 0 ? cells[n].Trim() : null;

                row.Problem = null;
                row.Date = Cell(m.Date) is { } ds ? ParseDate(ds, m.DayFirst) : null;
                row.Description = Cut(Cell(m.Description) ?? Cell(m.Payer) ?? "", 200);
                row.Balance = Cell(m.Balance) is { } bs ? ParseAmount(bs) : null;
                row.Currency = Cell(m.Currency) is { } cs ? StatementParser.CurrencyOf(cs) ?? (Enum.TryParse<Currency>(cs, true, out var c) ? c : null) : null;
                row.Payer = Cell(m.Payer) is { } ps ? Cut(ps, 100) : null;
                row.CounterpartyId = null;
                row.CategoryId = null;
                row.RuleId = null;

                // Debit and credit columns, or one amount whose sign says which way.
                decimal? amount = null;
                var type = TransactionType.Expense;

                if ((m.Debit != null || m.Credit != null) && m.Amount == null)
                {
                    var debit = Cell(m.Debit) is { } dx ? ParseAmount(dx) : null;
                    var credit = Cell(m.Credit) is { } cx ? ParseAmount(cx) : null;

                    if (credit is { } cr && cr != 0)
                    {
                        amount = Math.Abs(cr);
                        type = cr > 0 ? TransactionType.Income : TransactionType.Expense;
                    }
                    else if (debit is { } dr && dr != 0)
                    {
                        amount = Math.Abs(dr);
                        type = TransactionType.Expense;
                    }
                }
                else if (Cell(m.Amount) is { } amountText && ParseAmount(amountText) is { } value && value != 0)
                {
                    amount = Math.Abs(value);
                    var negative = value < 0 || Regex.IsMatch(amountText, @"\bDR\b", RegexOptions.IgnoreCase);
                    var credit = Regex.IsMatch(amountText, @"\bCR\b", RegexOptions.IgnoreCase);
                    type = credit ? TransactionType.Income
                        : negative ? TransactionType.Expense
                        : m.PositiveIsIncome ? TransactionType.Income : TransactionType.Expense;
                }

                row.Amount = amount;
                row.Type = type;

                // The account: by name from its column, else the one chosen for the import.
                row.AccountId = batch.AccountId;

                if (Cell(m.Account) is { } accountName)
                {
                    var key = MatchRuleService.Normalize(accountName);
                    var account = accounts.FirstOrDefault(a => MatchRuleService.Normalize(a.Name) == key)
                                  ?? accounts.FirstOrDefault(a => MatchRuleService.Normalize(a.Name).Contains(key) || key.Contains(MatchRuleService.Normalize(a.Name)));

                    if (account != null)
                        row.AccountId = account.Id;
                    else
                        row.Problem = $"No account called \"{Cut(accountName, 60)}\". Pick one.";
                }

                // A category by name, of the right kind.
                if (Cell(m.Category) is { } categoryName && batch.Kind != ImportKind.Balances)
                {
                    var key = MatchRuleService.Normalize(categoryName);
                    var kind = type == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;
                    var category = categories.FirstOrDefault(x => x.Kind == kind && MatchRuleService.Normalize(x.Name) == key)
                                   ?? categories.FirstOrDefault(x => x.Kind == kind && MatchRuleService.Normalize(x.Name).Contains(key));

                    row.CategoryId = category?.Id;
                }

                if (row.Description.Length == 0 && batch.Kind != ImportKind.Balances)
                    row.Description = row.Payer ?? "Imported entry";
            }

            await FinishRowsAsync(batch, rules);
        }

        /// <summary>Rules, payers named in the file, the account's currency, duplicates and problems.</summary>
        private async Task FinishRowsAsync(ImportBatch batch, List<MatchRule> rules)
        {
            var parties = await _context.Counterparties.AsNoTracking().ToListAsync();

            foreach (var row in batch.Rows.Where(r => r.Status != ImportRowStatus.Posted))
            {
                if (batch.Kind != ImportKind.Balances)
                {
                    if (row.Payer is { } payer && row.CounterpartyId == null)
                    {
                        var key = Counterparties.Normalize(Counterparties.Clean(payer));
                        row.CounterpartyId = parties.FirstOrDefault(p => p.NormalizedName == key)?.Id;
                    }

                    if (MatchRuleService.Best(rules, row.Description + " " + row.Payer) is { } rule)
                    {
                        var used = false;

                        if (row.CounterpartyId == null && rule.CounterpartyId != null)
                        {
                            row.CounterpartyId = rule.CounterpartyId;
                            used = true;
                        }

                        if (row.CategoryId == null && rule.CategoryId != null)
                        {
                            row.CategoryId = rule.CategoryId;
                            used = true;
                        }

                        if (used)
                            row.RuleId = rule.Id;
                    }
                }

                await CheckAsync(row, batch.Kind);
            }
        }

        /// <summary>Whether the row can be posted as it is, and whether it looks like an entry already in the ledger.</summary>
        private async Task CheckAsync(ImportRow row, ImportKind kind)
        {
            row.DuplicateOfId = null;

            _accounts ??= await _context.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id);
            var account = row.AccountId is { } aid && _accounts.TryGetValue(aid, out var found) ? found : null;

            if (account != null && row.Currency == null)
                row.Currency = account.Currency;

            if (row.Problem != null && row.Problem.StartsWith("No account called", StringComparison.Ordinal) && account != null)
                row.Problem = null;

            if (row.Problem is { } kept && kept.StartsWith("No account called", StringComparison.Ordinal))
                return;

            if (kind == ImportKind.Balances)
            {
                row.Problem = account == null ? "Pick the account this balance is for."
                    : row.Balance == null ? "There is no balance on this row."
                    : null;
                return;
            }

            if (row.Date == null)
                row.Problem = "Add the date.";
            else if (row.Amount is not > 0)
                row.Problem = "Add the amount.";
            else if (account == null)
                row.Problem = "Pick the account.";
            else if (row.Currency is { } currency && currency != account.Currency)
                row.Problem = $"This row is in {currency} and {account.Name} is in {account.Currency}. Pick an account in {currency}.";
            else if (row.Type is TransactionType.Income or TransactionType.Expense && row.CategoryId == null)
                row.Problem = "Pick a category.";
            else if (row.Date < account.OpeningDate)
                row.Problem = $"{account.Name} was opened on {account.OpeningDate:d MMM yyyy}; this row is earlier.";
            else
                row.Problem = null;

            // Same date, amount and account: flagged, never blocked.
            if (row.Date != null && row.Amount != null && row.AccountId != null)
            {
                var date = row.Date.Value;
                var amount = Money.Round(row.Amount.Value);
                var accountId = row.AccountId.Value;

                row.DuplicateOfId = await _context.Transactions.AsNoTracking()
                    .Where(t => t.Date == date && t.Amount == amount && (t.AccountId == accountId || t.ToAccountId == accountId))
                    .Where(t => row.TransactionId == null || t.Id != row.TransactionId)
                    .Select(t => (int?)t.Id)
                    .FirstOrDefaultAsync();
            }
        }

        // ---------- Review ----------

        public async Task<List<ImportBatchResponse>> ListAsync()
        {
            var batches = await _context.ImportBatches.AsNoTracking().Include(b => b.Account).Include(b => b.Rows)
                .OrderByDescending(b => b.Id).ToListAsync();

            return batches.Select(Map).ToList();
        }

        public static ImportBatchResponse Map(ImportBatch b)
        {
            var waiting = b.Rows.Where(r => r.Status == ImportRowStatus.Waiting).ToList();

            return new ImportBatchResponse(
                b.Id, b.Source, b.Kind, b.AccountId, b.Account?.Name, DateTime.SpecifyKind(b.CreatedAt, DateTimeKind.Utc),
                waiting.Count,
                b.Rows.Count(r => r.Status == ImportRowStatus.Posted),
                b.Rows.Count(r => r.Status == ImportRowStatus.Skipped),
                waiting.Count(r => r.DuplicateOfId != null),
                waiting.Count(r => r.Problem != null),
                HeadersOf(b),
                MappingOf(b));
        }

        public async Task<ImportDetailsResponse?> GetAsync(int id)
        {
            var batch = await _context.ImportBatches.AsNoTracking()
                .Include(b => b.Account)
                .Include(b => b.Rows).ThenInclude(r => r.Account)
                .Include(b => b.Rows).ThenInclude(r => r.Category)
                .Include(b => b.Rows).ThenInclude(r => r.Party)
                .AsSplitQuery()
                .FirstOrDefaultAsync(b => b.Id == id);

            if (batch == null)
                return null;

            var duplicates = batch.Rows.Where(r => r.DuplicateOfId != null).Select(r => r.DuplicateOfId!.Value).Distinct().ToList();
            var existing = await _context.Transactions.AsNoTracking().Where(t => duplicates.Contains(t.Id))
                .Select(t => new { t.Id, t.Description, t.Date }).ToDictionaryAsync(t => t.Id);

            return new ImportDetailsResponse(Map(batch), batch.Rows.OrderBy(r => r.Line).Select(r => new ImportRowResponse(
                r.Id, r.Line, r.Raw, r.Date, r.Description, r.Amount, r.Type, r.Currency,
                r.AccountId, r.Account?.Name, r.CategoryId, r.Category?.Name, r.CounterpartyId, r.Party?.Name ?? r.Payer,
                r.Balance, r.Status, r.Problem, r.DuplicateOfId,
                r.DuplicateOfId is { } d && existing.TryGetValue(d, out var e) ? $"{Contracts.Capture.DuplicateText}: \"{e.Description}\" on {e.Date:d MMM yyyy}" : null,
                r.RuleId, r.TransactionId)).ToList());
        }

        /// <summary>A correction in review. With Learn, a new payer or category is remembered as a rule.</summary>
        public async Task<ServiceResult> EditRowAsync(int batchId, int rowId, ImportRowRequest request)
        {
            var row = await _context.ImportRows.Include(r => r.Batch).FirstOrDefaultAsync(r => r.Id == rowId && r.BatchId == batchId);

            if (row == null)
                return ServiceResult.Missing();

            if (row.Status == ImportRowStatus.Posted)
                return ServiceResult.Refused("This row is already in your records. Change the entry itself instead.");

            if (request.Skip is { } skip)
                row.Status = skip ? ImportRowStatus.Skipped : ImportRowStatus.Waiting;

            if (request.Date != null)
                row.Date = request.Date;

            if (request.Description != null)
                row.Description = Cut(request.Description.Trim(), 200);

            if (request.Amount != null)
            {
                if (request.Amount <= 0 || request.Amount > LedgerService.MaxAmount)
                    return ServiceResult.Refused("Enter an amount above zero; the type says which way it goes.");

                row.Amount = Money.Round(request.Amount.Value);
            }

            if (request.Type is { } type)
            {
                if (type is not (TransactionType.Income or TransactionType.Expense))
                    return ServiceResult.Refused("An imported row is money in or money out.");

                if (type != row.Type && row.CategoryId != null)
                    row.CategoryId = null;

                row.Type = type;
            }

            if (request.AccountId != null)
            {
                if (!await _context.Accounts.AnyAsync(a => a.Id == request.AccountId))
                    return ServiceResult.Refused("Pick one of your accounts.");

                row.AccountId = request.AccountId;

                if (row.Problem?.StartsWith("No account called", StringComparison.Ordinal) == true)
                    row.Problem = null;

                row.Currency = null;
            }

            var learnParty = false;
            var learnCategory = false;

            if (request.CategoryId is { } categoryId)
            {
                if (categoryId == 0)
                    row.CategoryId = null;
                else
                {
                    var kind = row.Type == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;

                    if (!await _context.Categories.AnyAsync(c => c.Id == categoryId && c.Kind == kind))
                        return ServiceResult.Refused($"Pick an {kind.ToString().ToLower()} category.");

                    learnCategory = row.CategoryId != categoryId;
                    row.CategoryId = categoryId;
                }
            }

            if (request.CounterpartyId is 0)
            {
                row.CounterpartyId = null;
                row.Payer = null;
            }
            else if (request.CounterpartyId != null || !string.IsNullOrWhiteSpace(request.Counterparty))
            {
                var (party, problem) = await _counterparties.ResolveAsync(request.CounterpartyId, request.Counterparty,
                    row.Type == TransactionType.Income ? CounterpartyKind.Person : CounterpartyKind.Merchant);

                if (problem != null)
                    return ServiceResult.Refused(problem);

                if (party != null && party.Id == 0)
                    await _context.SaveChangesAsync();

                learnParty = row.CounterpartyId != party?.Id;
                row.CounterpartyId = party?.Id;
                row.Payer = party?.Name;
            }

            if (request.Learn && (learnParty || learnCategory))
            {
                var rule = await MatchRuleService.LearnAsync(_context, row.Description,
                    learnParty ? row.CounterpartyId : null, learnCategory ? row.CategoryId : null);

                if (rule != null)
                {
                    await _context.SaveChangesAsync();
                    row.RuleId = rule.Id;

                    // The other waiting rows that the rule now fits, and that have nothing set.
                    var others = await _context.ImportRows
                        .Where(r => r.BatchId == batchId && r.Id != rowId && r.Status == ImportRowStatus.Waiting)
                        .ToListAsync();

                    foreach (var other in others.Where(o => MatchRuleService.Normalize(o.Description + " " + o.Payer).Contains(rule.Contains)))
                    {
                        other.CounterpartyId ??= rule.CounterpartyId;

                        if (other.CategoryId == null && other.Type == row.Type)
                            other.CategoryId = rule.CategoryId;

                        other.RuleId = rule.Id;
                        await CheckAsync(other, row.Batch!.Kind);
                    }
                }
            }

            await CheckAsync(row, row.Batch!.Kind);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok(row.Status == ImportRowStatus.Skipped ? "The row is skipped." : "The row was updated.");
        }

        /// <summary>
        /// Writes reviewed rows to the ledger: the ones named, or every
        /// waiting row with nothing to fix. Possible duplicates are left
        /// unless asked for, or named one by one.
        /// </summary>
        public async Task<ImportPosted?> PostAsync(int batchId, ImportPostRequest request)
        {
            var batch = await _context.ImportBatches.Include(b => b.Rows).FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch == null)
                return null;

            if (batch.Kind == ImportKind.Balances)
                return new ImportPosted("This is a balances sheet. Use it as your starting balances instead.", 0, batch.Rows.Count(r => r.Status == ImportRowStatus.Waiting));

            var named = request.RowIds.Count > 0;
            var rows = batch.Rows
                .Where(r => r.Status == ImportRowStatus.Waiting)
                .Where(r => named ? request.RowIds.Contains(r.Id) : request.IncludeDuplicates || r.DuplicateOfId == null)
                .OrderBy(r => r.Line)
                .ToList();

            var posted = 0;
            var refused = new List<string>();

            foreach (var row in rows)
            {
                await CheckAsync(row, batch.Kind);

                if (row.Problem != null)
                {
                    refused.Add($"line {row.Line}");
                    continue;
                }

                var result = await _ledger.CreateAsync(new TransactionInput
                {
                    Type = row.Type,
                    Date = row.Date!.Value,
                    Description = row.Description.Length > 0 ? row.Description : "Imported entry",
                    Amount = row.Amount!.Value,
                    AccountId = row.AccountId!.Value,
                    CategoryId = row.CategoryId,
                    CounterpartyId = row.CounterpartyId,
                    Counterparty = row.CounterpartyId == null ? row.Payer : null,
                    Notes = $"Imported from {batch.Source}",
                    Source = "import"
                });

                if (!result.Succeeded)
                {
                    row.Problem = Cut(result.Error!, 300);
                    refused.Add($"line {row.Line}");
                    continue;
                }

                row.Status = ImportRowStatus.Posted;
                row.TransactionId = result.Transaction!.Id;
                row.CounterpartyId ??= result.Transaction.CounterpartyId;
                posted++;

                if (row.RuleId is { } ruleId && await _context.MatchRules.FirstOrDefaultAsync(r => r.Id == ruleId) is { } rule)
                    rule.Used++;
            }

            await _context.SaveChangesAsync();

            var waiting = batch.Rows.Count(r => r.Status == ImportRowStatus.Waiting);
            var message = posted == 0
                ? "Nothing was added. " + (refused.Count > 0 ? $"Fix {string.Join(", ", refused.Take(5))} first." : "There are no rows ready to post.")
                : $"{posted} entr{(posted == 1 ? "y" : "ies")} added to your records." +
                  (waiting > 0 ? $" {waiting} still wait{(waiting == 1 ? "s" : "")} for review." : "");

            return new ImportPosted(message, posted, waiting);
        }

        /// <summary>"Use these as my starting balances": each row's balance on the account it names.</summary>
        public async Task<ServiceResult> UseAsBalancesAsync(int batchId, DateOnly? asOf, DateOnly today)
        {
            var batch = await _context.ImportBatches.Include(b => b.Rows).FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch == null)
                return ServiceResult.Missing();

            var rows = batch.Rows.Where(r => r.Status == ImportRowStatus.Waiting && r.AccountId != null && r.Balance != null).ToList();

            if (rows.Count == 0)
                return ServiceResult.Refused("No row has both an account and a balance. Check the columns, or pick the accounts.");

            // The same account twice: the last row is the latest balance.
            var balances = rows.GroupBy(r => r.AccountId!.Value)
                .Select(g => new StartBalanceRequest { AccountId = g.Key, Balance = g.OrderBy(r => r.Line).Last().Balance })
                .ToList();

            var result = await _start.SaveAsync(new StartingPositionRequest { AsOf = asOf ?? today, Accounts = balances }, today);

            if (!result.Succeeded)
                return result;

            foreach (var row in rows)
                row.Status = ImportRowStatus.Posted;

            await _context.SaveChangesAsync();

            return ServiceResult.Ok($"{balances.Count} account balance(s) set as your starting position on {(asOf ?? today):d MMM yyyy}.");
        }

        /// <summary>Discards the batch and its waiting rows; entries already posted stay.</summary>
        public async Task<ServiceResult> DiscardAsync(int batchId)
        {
            var batch = await _context.ImportBatches.FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch == null)
                return ServiceResult.Missing();

            _context.ImportBatches.Remove(batch);
            await _context.SaveChangesAsync();

            return ServiceResult.Ok("The import was discarded. Entries already added stay in your records.");
        }

        // ---------- Figures ----------

        private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

        /// <summary>
        /// A figure as statements write it: 1,234.56, -12, (12.00), 12.00 DR,
        /// $12, USD 12, 1.234,56 or 1 234,56.
        /// </summary>
        public static decimal? ParseAmount(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var s = text.Trim();
            var negative = false;

            if (s.StartsWith('(') && s.EndsWith(')'))
            {
                negative = true;
                s = s[1..^1];
            }

            if (Regex.IsMatch(s, @"\bDR$", RegexOptions.IgnoreCase))
            {
                negative = true;
                s = s[..^2];
            }

            s = Regex.Replace(s, @"\bCR$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"^(USD|ZWG|ZWL|ZiG|ZAR|GBP|EUR|US\$|\$|R|£|€)\s*", "", RegexOptions.IgnoreCase).Trim();
            s = Regex.Replace(s, @"\s*(USD|ZWG|ZAR|GBP|EUR)$", "", RegexOptions.IgnoreCase).Trim();

            if (s.StartsWith('-'))
            {
                negative = !negative;
                s = s[1..].Trim();
            }
            else if (s.EndsWith('-'))
            {
                negative = !negative;
                s = s[..^1].Trim();
            }

            s = Regex.Replace(s, @"^(USD|ZWG|ZAR|GBP|EUR|\$|R|£|€)\s*", "", RegexOptions.IgnoreCase).Trim();

            if (!Regex.IsMatch(s, @"^\d[\d,. ]*$"))
                return null;

            s = s.Replace(" ", "");

            // 1.234,56 or 12,50: the comma is the decimal point.
            if (Regex.IsMatch(s, @"^\d{1,3}(\.\d{3})*,\d{1,2}$") || Regex.IsMatch(s, @"^\d+,\d{1,2}$"))
                s = s.Replace(".", "").Replace(",", ".");
            else
                s = s.Replace(",", "");

            if (!decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                return null;

            return negative ? -value : value;
        }

        public static DateOnly? ParseDate(string? text, bool dayFirst)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var s = text.Trim();

            // A spreadsheet's date written out as a number of days.
            if (Regex.IsMatch(s, @"^\d{5}(\.\d+)?$") && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000)
                return DateOnly.FromDateTime(DateTime.FromOADate(serial));

            if (Regex.IsMatch(s, @"^\d+([.,]\d+)?$"))
                return null;

            var (date, span) = StatementParser.FindDate(s, UserPreferences.Today, dayFirst);

            // Only a date that is most of the cell, so "Rent 12/2026 flat 3" is not taken for one.
            return date != null && span is { } x && x.Length >= s.Length - 9 ? date : null;
        }
    }
}
