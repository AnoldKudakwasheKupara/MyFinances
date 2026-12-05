using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Controllers.Api;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.Services.Importing;

namespace MyFinances.Controllers
{
    /// <summary>
    /// Activity › Import: a CSV or .xlsx file, or pasted bank and
    /// mobile-money text, into a review queue. Nothing reaches the ledger
    /// until the person posts the rows.
    /// </summary>
    public class ImportsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ImportService _imports;

        public ImportsController(ApplicationDbContext context, ImportService imports)
        {
            _context = context;
            _imports = imports;
        }

        public async Task<IActionResult> Index()
        {
            ViewData["Accounts"] = await AccountsAsync();
            return View(await _imports.ListAsync());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(ImportsApiController.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> Upload(IFormFile? file, int? accountId)
        {
            if (file == null || file.Length == 0)
            {
                TempData["FlashError"] = "Pick a .csv or .xlsx file.";
                return RedirectToAction(nameof(Index));
            }

            if (file.Length > ImportsApiController.MaxBytes)
            {
                TempData["FlashError"] = "The file is larger than 5 MB. Split it, or save it as .csv.";
                return RedirectToAction(nameof(Index));
            }

            await using var stream = file.OpenReadStream();
            var (result, ids) = await _imports.UploadAsync(stream, Path.GetFileName(file.FileName), accountId, null);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return result.Succeeded ? RedirectToAction(nameof(Review), new { id = ids[0] }) : RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Paste(ImportPasteRequest form)
        {
            var (result, id) = await _imports.PasteAsync(form, UserPreferences.Today);

            if (!result.Succeeded)
            {
                // The pasted text stays in the box.
                ModelState.AddModelError(string.Empty, result.Message!);
                ViewData["Accounts"] = await AccountsAsync();
                ViewData["Paste"] = form;
                return View(nameof(Index), await _imports.ListAsync());
            }

            TempData["Flash"] = result.Message;
            return RedirectToAction(nameof(Review), new { id });
        }

        public async Task<IActionResult> Review(int id)
        {
            var details = await _imports.GetAsync(id);

            if (details == null)
                return NotFound();

            ViewData["Accounts"] = await AccountsAsync();
            return View(details);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Mapping(int id, ImportMapping mapping)
        {
            var result = await _imports.MapAsync(id, mapping);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return RedirectToAction(nameof(Review), new { id });
        }

        public async Task<IActionResult> Row(int id, int rowId)
        {
            var details = await _imports.GetAsync(id);
            var row = details?.Rows.FirstOrDefault(r => r.Id == rowId);

            if (row == null)
                return NotFound();

            return await RowFormAsync(details!, row, null);
        }

        private async Task<IActionResult> RowFormAsync(ImportDetailsResponse details, ImportRowResponse row, ImportRowRequest? posted)
        {
            ViewData["Batch"] = details.Batch;
            ViewData["Accounts"] = await AccountsAsync();
            ViewData["Categories"] = await _context.Categories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync();
            ViewData["Payers"] = await _context.Counterparties.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
            ViewData["Posted"] = posted;

            return View("Row", row);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Row(int id, int rowId, ImportRowRequest form, string? counterpartyName)
        {
            form.Counterparty = counterpartyName;

            // An empty payer box takes the payer off.
            if (string.IsNullOrWhiteSpace(counterpartyName))
                form.CounterpartyId = 0;

            var result = await _imports.EditRowAsync(id, rowId, form);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                var details = (await _imports.GetAsync(id))!;
                ModelState.AddModelError(string.Empty, result.Message!);
                return await RowFormAsync(details, details.Rows.First(r => r.Id == rowId), form);
            }

            TempData["Flash"] = result.Message;
            return RedirectToAction(nameof(Review), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Skip(int id, int rowId, bool skip = true)
        {
            var result = await _imports.EditRowAsync(id, rowId, new ImportRowRequest { Skip = skip, Learn = false });

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return RedirectToAction(nameof(Review), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Post(int id, bool includeDuplicates = false)
        {
            var posted = await _imports.PostAsync(id, new ImportPostRequest { IncludeDuplicates = includeDuplicates });

            if (posted == null)
                return NotFound();

            TempData[posted.Posted > 0 ? "Flash" : "FlashError"] = posted.Message;
            return RedirectToAction(nameof(Review), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Balances(int id, DateOnly? asOf)
        {
            var result = await _imports.UseAsBalancesAsync(id, asOf, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return result.Succeeded ? RedirectToAction("Index", "Start") : RedirectToAction(nameof(Review), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Discard(int id)
        {
            var result = await _imports.DiscardAsync(id);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        private Task<List<Entities.Account>> AccountsAsync() =>
            _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking().Where(a => !a.IsArchived).OrderBy(a => a.Name).ToListAsync();
    }

    /// <summary>Activity › Rules: "when the description contains X, set the payer and category".</summary>
    public class RulesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly MatchRuleService _rules;

        public RulesController(ApplicationDbContext context, MatchRuleService rules)
        {
            _context = context;
            _rules = rules;
        }

        public async Task<IActionResult> Index(int? edit = null) => await PageAsync(edit, null);

        private async Task<IActionResult> PageAsync(int? edit, MatchRuleRequest? posted)
        {
            ViewData["Edit"] = edit;
            ViewData["Posted"] = posted;
            ViewData["Categories"] = await _context.Categories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Kind).ThenBy(c => c.Name).ToListAsync();
            ViewData["Payers"] = await _context.Counterparties.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();

            return View("Index", await _rules.ListAsync());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(int? id, MatchRuleRequest form)
        {
            var (result, _) = await _rules.SaveAsync(id, form);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message!);
                return await PageAsync(id, form);
            }

            TempData["Flash"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _rules.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return RedirectToAction(nameof(Index));
        }
    }
}
