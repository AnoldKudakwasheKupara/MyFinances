using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    /// <summary>
    /// Projects, part of the Invest view of Plan: budget, spent and left,
    /// items needed against bought, spending by category, a business
    /// project's sales and result, and the entries tagged to it.
    /// </summary>
    public class ProjectsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ProjectService _projects;
        private readonly TransactionSearch _search;
        private readonly UserPreferences _preferences;

        public ProjectsController(ApplicationDbContext context, ProjectService projects, TransactionSearch search, UserPreferences preferences)
        {
            _context = context;
            _projects = projects;
            _search = search;
            _preferences = preferences;
        }

        public async Task<IActionResult> Index() => View(await _projects.ListAsync());

        public async Task<IActionResult> Details(int id)
        {
            var detail = await _projects.DetailAsync(id);

            if (detail == null)
                return NotFound();

            var entries = await _search.Query(new TransactionFilter { ProjectId = id }).Take(50).ToListAsync();

            return View(new ProjectDetailsViewModel { Detail = detail, Entries = entries });
        }

        public async Task<IActionResult> Create(int? holdingId = null)
        {
            var settings = await _preferences.GetAsync();

            return View("Form", await WithAssetsAsync(new ProjectFormViewModel
            {
                Currency = settings.ReportingCurrency,
                HoldingId = holdingId
            }));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ProjectFormViewModel form)
        {
            if (!ModelState.IsValid)
                return View("Form", await WithAssetsAsync(form));

            var (result, id) = await _projects.SaveAsync(null, form.ToRequest());

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message ?? "This was not saved.");
                return View("Form", await WithAssetsAsync(form));
            }

            TempData["Flash"] = $"{form.Name.Trim()} was added. Tag its spending in quick add or on the entry form.";

            return RedirectToAction(nameof(Details), new { id });
        }

        public async Task<IActionResult> Edit(int id)
        {
            var p = await _context.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (p == null)
                return NotFound();

            return View("Form", await WithAssetsAsync(new ProjectFormViewModel
            {
                Id = p.Id,
                Name = p.Name,
                Kind = p.Kind ?? ProjectKind.Personal,
                Status = p.Status,
                Budget = p.Budget,
                Currency = p.Currency,
                HoldingId = p.HoldingId,
                Notes = p.Notes
            }));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, ProjectFormViewModel form)
        {
            form.Id = id;

            if (!ModelState.IsValid)
                return View("Form", await WithAssetsAsync(form));

            var (result, _) = await _projects.SaveAsync(id, form.ToRequest());

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message ?? "This was not saved.");
                return View("Form", await WithAssetsAsync(form));
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Status(int id, ProjectStatus status)
        {
            var result = await _projects.SetStatusAsync(id, status);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _projects.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        // ---------- Items ----------

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddItem(int id, [Bind(Prefix = "ItemForm")] ProjectItemFormViewModel form) =>
            await SaveItemAsync(id, null, form);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditItem(int id, int itemId, ProjectItemFormViewModel form) =>
            await SaveItemAsync(id, itemId, form);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveItem(int id, int itemId)
        {
            var result = await _projects.RemoveItemAsync(id, itemId);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task<IActionResult> SaveItemAsync(int id, int? itemId, ProjectItemFormViewModel form)
        {
            if (!ModelState.IsValid)
            {
                TempData["FlashError"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Check the item and try again.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var (result, _) = await _projects.SaveItemAsync(id, itemId, form.ToRequest());

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task<ProjectFormViewModel> WithAssetsAsync(ProjectFormViewModel form)
        {
            form.Assets = await _context.Holdings.AsNoTracking()
                .Where(h => h.Kind == HoldingKind.Asset && (!h.IsClosed || h.Id == form.HoldingId))
                .OrderBy(h => h.Name)
                .ToListAsync();

            return form;
        }
    }
}
