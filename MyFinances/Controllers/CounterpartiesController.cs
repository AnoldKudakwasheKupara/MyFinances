using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    /// <summary>Payers and payees: who money comes from and goes to.</summary>
    public class CounterpartiesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly CounterpartyService _counterparties;
        private readonly ArrangementService _arrangements;
        private readonly UserPreferences _preferences;

        public CounterpartiesController(ApplicationDbContext context, CounterpartyService counterparties, ArrangementService arrangements, UserPreferences preferences)
        {
            _context = context;
            _counterparties = counterparties;
            _arrangements = arrangements;
            _preferences = preferences;
        }

        public async Task<IActionResult> Index(string? q = null, bool hidden = false)
        {
            var all = await _counterparties.ListAsync();
            var term = Counterparties.Clean(q);

            return View(new CounterpartiesIndexViewModel
            {
                Q = term,
                ShowHidden = hidden,
                HiddenCount = all.Count(c => !c.IsActive),
                Rows = all
                    .Where(c => c.IsActive != hidden)
                    .Where(c => term.Length == 0 || c.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                        || (c.Relationship?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false))
                    .OrderByDescending(c => c.LastUsed)
                    .ThenBy(c => c.Name)
                    .ToList(),
                Form = new CounterpartyFormViewModel()
            });
        }

        public async Task<IActionResult> Details(int id) =>
            await DetailsAsync(id, null) is { } model ? View(model) : NotFound();

        /// <summary>Saves their standing arrangement: an agreed amount, how often, and a note.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Arrangement(int id, [Bind(Prefix = "ArrangementForm")] ArrangementFormViewModel form)
        {
            if (ModelState.IsValid)
            {
                var (result, _) = await _arrangements.SaveAsync(id, form.ToRequest(), UserPreferences.Today);

                if (!result.Found)
                    return NotFound();

                if (result.Succeeded)
                {
                    TempData["Flash"] = result.Message;
                    return RedirectToAction(nameof(Details), new { id });
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            return await DetailsAsync(id, null, form) is { } model ? View(nameof(Details), model) : NotFound();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveArrangement(int id)
        {
            var result = await _arrangements.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind(Prefix = "Form")] CounterpartyFormViewModel form)
        {
            if (ModelState.IsValid)
            {
                var (result, id) = await _counterparties.SaveAsync(null, form.ToRequest());

                if (result.Succeeded)
                {
                    TempData["Flash"] = result.Message;
                    return RedirectToAction(nameof(Details), new { id });
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            var all = await _counterparties.ListAsync();

            return View(nameof(Index), new CounterpartiesIndexViewModel
            {
                Rows = all.Where(c => c.IsActive).OrderBy(c => c.Name).ToList(),
                HiddenCount = all.Count(c => !c.IsActive),
                Form = form
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Form")] CounterpartyFormViewModel form)
        {
            if (ModelState.IsValid)
            {
                var (result, _) = await _counterparties.SaveAsync(id, form.ToRequest());

                if (!result.Found)
                    return NotFound();

                if (result.Succeeded)
                {
                    TempData["Flash"] = result.Message;
                    return RedirectToAction(nameof(Details), new { id });
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            return await DetailsAsync(id, form) is { } model ? View(nameof(Details), model) : NotFound();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Merge(int id, int intoId)
        {
            var result = await _counterparties.MergeAsync(id, intoId);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                TempData["FlashError"] = result.Message;
                return RedirectToAction(nameof(Details), new { id });
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id = intoId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _counterparties.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                TempData["FlashError"] = result.Message;
                return RedirectToAction(nameof(Details), new { id });
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        private async Task<CounterpartyDetailsViewModel?> DetailsAsync(int id, CounterpartyFormViewModel? form, ArrangementFormViewModel? arrangementForm = null)
        {
            var party = await _counterparties.GetAsync(id);

            if (party == null)
                return null;

            var arrangement = await _arrangements.GetAsync(id, UserPreferences.Today);
            var settings = await _preferences.GetAsync();

            return new CounterpartyDetailsViewModel
            {
                Party = party,
                Arrangement = arrangement,
                ArrangementForm = arrangementForm ?? ArrangementFormViewModel.From(arrangement, settings.ReportingCurrency),
                Form = form ?? CounterpartyFormViewModel.From(party),
                Recent = await _context.Transactions
                    .AsNoTracking()
                    .Include(t => t.Account)
                    .Include(t => t.ToAccount)
                    .Include(t => t.Category)
                    .Include(t => t.Party)
                    .Include(t => t.Spender)
                    .Where(t => t.CounterpartyId == id)
                    .OrderByDescending(t => t.Date)
                    .ThenByDescending(t => t.Id)
                    .Take(10)
                    .ToListAsync(),
                Debts = await _context.Debts
                    .AsNoTracking()
                    .Where(d => d.CounterpartyId == id)
                    .OrderBy(d => d.Status)
                    .ThenByDescending(d => d.StartDate)
                    .ToListAsync(),
                Others = await _context.Counterparties
                    .AsNoTracking()
                    .Where(c => c.Id != id)
                    .OrderBy(c => c.Name)
                    .Select(c => new KeyValuePair<int, string>(c.Id, c.Name))
                    .ToListAsync()
            };
        }
    }
}
