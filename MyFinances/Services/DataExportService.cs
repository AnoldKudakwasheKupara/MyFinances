using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MyFinances.Data;

namespace MyFinances.Services
{
    /// <summary>
    /// Everything a person has recorded, in one zip: the records as
    /// JSON, the ledger as CSV for a spreadsheet, and the receipt files.
    /// It is their own copy and a backup they control.
    /// </summary>
    public class DataExportService
    {
        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApplicationDbContext _context;
        private readonly TransactionSearch _search;
        private readonly ReceiptStorage _receipts;
        private readonly CurrentUser _currentUser;
        private readonly SharedHouseholdService _sharedWithMe;

        public DataExportService(
            ApplicationDbContext context,
            TransactionSearch search,
            ReceiptStorage receipts,
            CurrentUser currentUser,
            SharedHouseholdService sharedWithMe)
        {
            _sharedWithMe = sharedWithMe;
            _context = context;
            _search = search;
            _receipts = receipts;
            _currentUser = currentUser;
        }

        public async Task<byte[]> ZipAsync()
        {
            var userId = _currentUser.RequiredUserId;

            var user = await _context.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.FullName, u.Email, u.PhoneNumber, u.CreatedAt })
                .FirstAsync();

            var data = new
            {
                ExportedAt = DateTime.UtcNow,
                Format = "MyFinances export, version 11",
                Warning = Contracts.Reviews.PersonalDataWarning,
                User = user,
                Settings = await _context.UserSettings.AsNoTracking().FirstOrDefaultAsync(),
                Accounts = await _context.Accounts.AsNoTracking().OrderBy(a => a.Id).ToListAsync(),
                Categories = await _context.Categories.AsNoTracking().OrderBy(c => c.Id).ToListAsync(),
                PayersAndPayees = await _context.Counterparties.AsNoTracking().OrderBy(c => c.Id).ToListAsync(),
                StandingArrangements = await _context.Arrangements.AsNoTracking().OrderBy(a => a.Id).ToListAsync(),
                HouseholdMembers = await _context.HouseholdMembers.AsNoTracking().OrderBy(m => m.Id).ToListAsync(),
                ExchangeRates = await _context.ExchangeRates.AsNoTracking().OrderBy(r => r.Id).ToListAsync(),
                Transactions = await _context.Transactions.AsNoTracking().OrderBy(t => t.Id).ToListAsync(),
                Budgets = await _context.Budgets.AsNoTracking().OrderBy(b => b.Id).ToListAsync(),
                Plans = await _context.Plans.AsNoTracking().Include(p => p.Incomes).Include(p => p.Lines).AsSplitQuery().OrderBy(p => p.EffectiveFrom).ToListAsync(),
                PlanAdjustments = await _context.PlanAdjustments.AsNoTracking().OrderBy(a => a.Id).ToListAsync(),
                SavingsGoals = await _context.SavingsGoals.AsNoTracking().Include(g => g.Contributions).OrderBy(g => g.Order).ThenBy(g => g.Id).ToListAsync(),
                GoalTargetChanges = await _context.GoalTargetChanges.AsNoTracking().OrderBy(c => c.Id).ToListAsync(),
                ExtraIncomeAllocations = await _context.IncomeAllocations.AsNoTracking().OrderBy(a => a.Id).ToListAsync(),
                Drawdowns = await _context.Drawdowns.AsNoTracking().OrderBy(d => d.Id).ToListAsync(),
                Debts = await _context.Debts.AsNoTracking().Include(d => d.Payments).OrderBy(d => d.Id).ToListAsync(),
                Bills = await _context.Bills.AsNoTracking().Include(b => b.Payments).OrderBy(b => b.Id).ToListAsync(),
                AssetsAndLiabilities = await _context.Holdings.AsNoTracking().Include(h => h.Valuations).OrderBy(h => h.Id).ToListAsync(),
                Projects = await _context.Projects.AsNoTracking().Include(p => p.Items).OrderBy(p => p.Id).ToListAsync(),
                WatchListSettings = await _context.WatchSettings.AsNoTracking().OrderBy(w => w.Id).ToListAsync(),
                Reviews = await _context.Reviews.AsNoTracking().OrderBy(r => r.CycleStart).ToListAsync(),
                Tips = await _context.Tips.AsNoTracking().OrderBy(t => t.Id).ToListAsync(),
                RegularEntries = await _context.RecurringEntries.AsNoTracking().OrderBy(r => r.Id).ToListAsync(),
                Imports = await _context.ImportBatches.AsNoTracking().Include(b => b.Rows.OrderBy(r => r.Line)).OrderBy(b => b.Id).ToListAsync(),
                MatchRules = await _context.MatchRules.AsNoTracking().OrderBy(r => r.Id).ToListAsync(),
                EditHistory = await _context.TransactionChanges.AsNoTracking().OrderBy(c => c.Id).ToListAsync(),
                // Who the household is shared with; never the invite tokens.
                HouseholdShares = await _context.HouseholdShares.AsNoTracking().OrderBy(s => s.Id)
                    .Select(s => new { s.Id, s.InviteEmail, Status = s.Status.ToString(), s.MemberId, s.CreatedAt, s.AcceptedAt, s.EndedAt })
                    .ToListAsync(),
                SharedWithMe = await _sharedWithMe.SharedWithMeAsync()
            };

            using var buffer = new MemoryStream();

            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                var readme = zip.CreateEntry("README.txt", CompressionLevel.Optimal);
                await using (var stream = readme.Open())
                await using (var writer = new StreamWriter(stream))
                    await writer.WriteAsync("MyFinances: everything you recorded.\r\n\r\n" + Contracts.Reviews.PersonalDataWarning + "\r\n");

                var json = zip.CreateEntry("myfinances.json", CompressionLevel.Optimal);
                await using (var stream = json.Open())
                    await JsonSerializer.SerializeAsync(stream, data, Json);

                var csv = zip.CreateEntry("transactions.csv", CompressionLevel.Optimal);
                await using (var stream = csv.Open())
                    await stream.WriteAsync(await _search.CsvAsync(new TransactionFilter { Asc = true }));

                foreach (var name in _receipts.List(userId))
                {
                    await using var source = _receipts.Open(userId, name);

                    if (source == null)
                        continue;

                    var entry = zip.CreateEntry("receipts/" + name, CompressionLevel.NoCompression);
                    await using var target = entry.Open();
                    await source.CopyToAsync(target);
                }
            }

            return buffer.ToArray();
        }
    }
}
