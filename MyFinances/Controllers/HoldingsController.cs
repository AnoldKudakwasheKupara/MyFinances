using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    public class HoldingsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly NetWorthService _netWorth;
        private readonly UserPreferences _preferences;
        private readonly ProjectService _projects;

        public HoldingsController(ApplicationDbContext context, NetWorthService netWorth, UserPreferences preferences, ProjectService projects)
        {
            _context = context;
            _netWorth = netWorth;
            _preferences = preferences;
            _projects = projects;
        }

        public async Task<IActionResult> Index()
        {
            var holdings = await _context.Holdings.AsNoTracking()
                .Include(h => h.Valuations)
                .OrderBy(h => h.IsClosed)
                .ThenBy(h => h.Kind)
                .ThenBy(h => h.Name)
                .ToListAsync();

            var rows = holdings
                .Select(h => (h, h.Valuations.OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).FirstOrDefault()))
                .ToList();
            var costs = await _projects.CostsAsync();
            var projects = await _projects.ListAsync();

            return View(new HoldingsIndexViewModel
            {
                Statement = await _netWorth.StatementAsync(),
                Holdings = rows,
                Costs = rows
                    .Select(r => (r.h.Id, Cost: ProjectService.Gain(r.h, costs.GetValueOrDefault(r.h.Id), r.Item2?.Value)))
                    .Where(x => x.Cost != null)
                    .ToDictionary(x => x.Id, x => x.Cost!),
                Projects = projects.Where(p => p.Status != ProjectStatus.Done).ToList(),
                ProjectCount = projects.Count,
                Trend = await _netWorth.MonthEndsAsync(12)
            });
        }

        public async Task<IActionResult> Details(int id)
        {
            var holding = await _context.Holdings.AsNoTracking()
                .Include(h => h.Valuations)
                .FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            var latest = holding.Valuations.OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).FirstOrDefault();

            ViewData["Valuation"] = new ValuationFormViewModel
            {
                Value = latest?.Value ?? 0
            };

            var costs = await _projects.CostsAsync();

            return View(new HoldingDetailsViewModel
            {
                Holding = holding,
                Cost = ProjectService.Gain(holding, costs.GetValueOrDefault(id), latest?.Value),
                Projects = await _projects.ForHoldingAsync(id)
            });
        }

        public async Task<IActionResult> Create(HoldingKind kind = HoldingKind.Asset)
        {
            var settings = await _preferences.GetAsync();

            return View("Form", new HoldingFormViewModel
            {
                Kind = kind,
                Category = kind == HoldingKind.Asset ? HoldingCategory.Property : HoldingCategory.Loan,
                Currency = settings.ReportingCurrency
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(HoldingFormViewModel form)
        {
            if (form.Value == null)
                ModelState.AddModelError(nameof(form.Value), "Enter what it is worth today.");

            if (!ModelState.IsValid)
                return View("Form", form);

            var holding = new Holding();
            Copy(form, holding);
            holding.Valuations.Add(new HoldingValuation { Date = form.ValuedOn, Value = Money.Round(form.Value!.Value), Notes = "First valuation" });

            _context.Holdings.Add(holding);
            await _context.SaveChangesAsync();

            TempData["Flash"] = $"{holding.Name} was added.";

            return RedirectToAction(nameof(Details), new { id = holding.Id });
        }

        public async Task<IActionResult> Edit(int id)
        {
            var h = await _context.Holdings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (h == null)
                return NotFound();

            return View("Form", new HoldingFormViewModel
            {
                Id = h.Id,
                Kind = h.Kind,
                Name = h.Name,
                Category = h.Category,
                Currency = h.Currency,
                AcquiredOn = h.AcquiredOn,
                AmountPutIn = h.AmountPutIn,
                IsClosed = h.IsClosed,
                Notes = h.Notes
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, HoldingFormViewModel form)
        {
            form.Id = id;
            ModelState.Remove(nameof(form.Value));

            if (!ModelState.IsValid)
                return View("Form", form);

            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            Copy(form, holding);
            await _context.SaveChangesAsync();

            TempData["Flash"] = $"{holding.Name} was updated.";

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Revalue(int id, [Bind(Prefix = "Valuation")] ValuationFormViewModel form)
        {
            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            if (!ModelState.IsValid)
            {
                TempData["FlashError"] = "Enter a value of zero or more.";
                return RedirectToAction(nameof(Details), new { id });
            }

            _context.HoldingValuations.Add(new HoldingValuation
            {
                HoldingId = id,
                Date = form.Date,
                Value = Money.Round(form.Value),
                Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim()
            });

            holding.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            TempData["Flash"] = $"{holding.Name} is now valued at {Money.Format(form.Value, holding.Currency)}.";

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveValuation(int id, int valuationId)
        {
            var valuations = await _context.HoldingValuations.Where(v => v.HoldingId == id).ToListAsync();
            var valuation = valuations.FirstOrDefault(v => v.Id == valuationId);

            if (valuation == null)
                return NotFound();

            if (valuations.Count == 1)
            {
                TempData["FlashError"] = "Keep at least one valuation, or delete the item.";
                return RedirectToAction(nameof(Details), new { id });
            }

            _context.HoldingValuations.Remove(valuation);
            await _context.SaveChangesAsync();

            TempData["Flash"] = "The valuation was removed.";

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            _context.Holdings.Remove(holding);
            await _context.SaveChangesAsync();

            TempData["Flash"] = $"{holding.Name} was deleted.";

            return RedirectToAction(nameof(Index));
        }

        private static void Copy(HoldingFormViewModel form, Holding holding)
        {
            holding.Kind = form.Kind;
            holding.Name = form.Name.Trim();
            holding.Category = form.Category;
            holding.Currency = form.Currency;
            holding.AcquiredOn = form.AcquiredOn;
            // Only an asset keeps what was put in; empty or 0 means not known.
            holding.AmountPutIn = form.Kind == HoldingKind.Asset && form.AmountPutIn is > 0
                ? Money.Round(form.AmountPutIn.Value)
                : null;
            holding.IsClosed = form.IsClosed;
            holding.Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim();
        }
    }
}
