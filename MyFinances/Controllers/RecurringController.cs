using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Controllers
{
    /// <summary>
    /// Regular entries (Bills › Regular entries): salary, rent, subscriptions,
    /// regular support. Each waits in the pending tray on its date and is
    /// recorded only when the person confirms it.
    /// </summary>
    public class RecurringController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly RecurringService _recurring;
        private readonly HouseholdService _household;
        private readonly UserPreferences _preferences;

        public RecurringController(ApplicationDbContext context, RecurringService recurring, HouseholdService household, UserPreferences preferences)
        {
            _context = context;
            _recurring = recurring;
            _household = household;
            _preferences = preferences;
        }

        public async Task<IActionResult> Index(int? id = null)
        {
            ViewData["Highlight"] = id;
            return View(await _recurring.ListAsync(UserPreferences.Today));
        }

        public async Task<IActionResult> Create(TransactionType type = TransactionType.Expense)
        {
            var settings = await _preferences.GetAsync();
            var account = settings.DefaultAccountId ?? await _context.Accounts.Where(a => !a.IsArchived).OrderBy(a => a.Id).Select(a => (int?)a.Id).FirstOrDefaultAsync();

            if (account == null)
            {
                TempData["FlashError"] = "Add an account first, so the money has somewhere to come from or go to.";
                return RedirectToAction("Create", "Accounts");
            }

            return await FormAsync(new RecurringEntryRequest { Type = type, AccountId = account.Value, NextDate = UserPreferences.Today }, null);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Create(RecurringEntryRequest form) => SaveAsync(null, form);

        public async Task<IActionResult> Edit(int id)
        {
            var r = await _context.RecurringEntries.AsNoTracking().Include(x => x.Party).FirstOrDefaultAsync(x => x.Id == id);

            if (r == null)
                return NotFound();

            return await FormAsync(new RecurringEntryRequest
            {
                Name = r.Name,
                Type = r.Type,
                Amount = r.Amount,
                AccountId = r.AccountId,
                ToAccountId = r.ToAccountId,
                CategoryId = r.CategoryId,
                Counterparty = r.Party?.Name,
                SpenderId = r.SpenderId,
                ProjectId = r.ProjectId,
                Frequency = r.Frequency,
                Every = r.Every,
                NextDate = r.NextDate,
                EndDate = r.EndDate,
                IsActive = r.IsActive,
                Notes = r.Notes
            }, id);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Edit(int id, RecurringEntryRequest form) => SaveAsync(id, form);

        private async Task<IActionResult> SaveAsync(int? id, RecurringEntryRequest form)
        {
            var (result, _) = await _recurring.SaveAsync(id, form);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                // What was typed stays on the form.
                ModelState.AddModelError(string.Empty, result.Message!);
                return await FormAsync(form, id);
            }

            TempData["Flash"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        private async Task<IActionResult> FormAsync(RecurringEntryRequest form, int? id)
        {
            ViewData["Id"] = id;
            ViewData["Accounts"] = await _context.Accounts.AsNoTracking().Where(a => !a.IsArchived || a.Id == form.AccountId || a.Id == form.ToAccountId).OrderBy(a => a.Name).ToListAsync();
            ViewData["Categories"] = await _context.Categories.AsNoTracking().Where(c => c.IsActive || c.Id == form.CategoryId).OrderBy(c => c.Name).ToListAsync();
            ViewData["Members"] = await _household.ListAsync();
            ViewData["Projects"] = await _context.Projects.AsNoTracking().Where(p => p.Status != ProjectStatus.Done || p.Id == form.ProjectId).OrderBy(p => p.Name).ToListAsync();
            ViewData["Payers"] = await _context.Counterparties.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();

            return View("Form", form);
        }

        /// <summary>The "Change" step: the occurrence with its amount, date and account open to change.</summary>
        public async Task<IActionResult> Confirm(int id, string? returnUrl = null)
        {
            var entry = await _recurring.GetAsync(id, UserPreferences.Today);

            if (entry == null)
                return NotFound();

            ViewData["ReturnUrl"] = returnUrl;
            ViewData["Accounts"] = await _context.Accounts.AsNoTracking().Where(a => !a.IsArchived && a.Currency == entry.Currency).OrderBy(a => a.Name).ToListAsync();

            return View(entry);
        }

        /// <summary>Records the occurrence, as it is (one tap from the tray) or changed.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Confirm(int id, RecurringConfirmRequest form, string? returnUrl = null)
        {
            var (result, transactionId) = await _recurring.ConfirmAsync(id, form);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            if (result.Succeeded && transactionId != null)
                TempData["UndoFor"] = transactionId;

            return Back(returnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Skip(int id, RecurringSkipRequest form, string? returnUrl = null)
        {
            var result = await _recurring.SkipAsync(id, form);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return Back(returnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _recurring.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        private IActionResult Back(string? returnUrl) =>
            Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction(nameof(Index));
    }
}
