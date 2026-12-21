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
    /// Plan, Month: the monthly plan's month view with the cycle
    /// selector, the plan editor and the first-plan welcome.
    /// </summary>
    public class PlanController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly PlanService _plans;
        private readonly CategoryService _categories;
        private readonly HouseholdService _household;
        private readonly CounterpartyService _counterparties;
        private readonly CurrencyService _currency;
        private readonly UserPreferences _preferences;
        private readonly DrawdownService _drawdowns;

        public PlanController(
            ApplicationDbContext context,
            PlanService plans,
            CategoryService categories,
            HouseholdService household,
            CounterpartyService counterparties,
            CurrencyService currency,
            UserPreferences preferences,
            DrawdownService drawdowns)
        {
            _drawdowns = drawdowns;
            _context = context;
            _plans = plans;
            _categories = categories;
            _household = household;
            _counterparties = counterparties;
            _currency = currency;
            _preferences = preferences;
        }

        /// <summary>The cycle holding a day (yyyy-MM-dd), this one when left out.</summary>
        public async Task<IActionResult> Index(string? date = null)
        {
            var today = UserPreferences.Today;
            var day = DateOnly.TryParseExact(date, "yyyy-MM-dd", out var parsed) ? parsed : today;

            return View(new PlanMonthViewModel
            {
                Month = await _plans.MonthAsync(day, today),
                HasBudgets = await _context.Budgets.AnyAsync(),
                Members = await _context.HouseholdMembers.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.Name)
            });
        }

        /// <summary>The editor, filled with the plan as it stands, or empty to start from scratch.</summary>
        public async Task<IActionResult> Edit()
        {
            var today = UserPreferences.Today;
            var overview = await _plans.OverviewAsync(today);
            var settings = await _preferences.GetAsync();

            var form = overview.Current is { } current
                ? PlanFormViewModel.Of(current)
                : new PlanFormViewModel
                {
                    Currency = settings.ReportingCurrency,
                    Incomes = [new PlanIncomeForm { Key = "n1", Currency = settings.ReportingCurrency }]
                };

            // A change to a plan already running starts with the next cycle unless chosen otherwise.
            form.From = overview.Current != null && overview.Current.EffectiveFrom < overview.CycleStart ? PlanStart.NextCycle : PlanStart.ThisCycle;

            return View(await FillAsync(form, overview));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(PlanFormViewModel form)
        {
            var (result, _) = await _plans.SaveAsync(form.ToRequest(), UserPreferences.Today);

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message ?? "The plan was not saved.");
                return View(await FillAsync(form, await _plans.OverviewAsync(UserPreferences.Today)));
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> FromBudgets()
        {
            var (result, _) = await _plans.FromBudgetsAsync(UserPreferences.Today);

            TempData["Flash"] = result.Succeeded
                ? "Your plan was made from your budgets. Add the income you can count on to see what you can save."
                : result.Message;

            return RedirectToAction(result.Succeeded ? nameof(Edit) : nameof(Index));
        }

        /// <summary>Moves money between lines for the running cycle; from saving only once confirmed.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Move(PlanMoveRequest move)
        {
            var (result, _) = await _plans.MoveAsync(move, UserPreferences.Today);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        /// <summary>Adds suggested lines (a category and the amount to plan for each) to the plan.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddLines(int[] categoryId, decimal[] amount)
        {
            if (categoryId.Length == 0 || categoryId.Length != amount.Length)
            {
                TempData["FlashError"] = "Pick a line to add.";

                return RedirectToAction(nameof(Index));
            }

            var result = await _plans.AddLinesAsync(categoryId.Zip(amount).ToList(), UserPreferences.Today);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UndoMove(int id)
        {
            var result = await _plans.UndoMoveAsync(id, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Lines for a learner on an allowance, for the editor to add as rows.
        /// Categories it needs are found or added; the plan changes only when saved.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LearnerLines() => Json(await _plans.LearnerTemplateAsync());

        /// <summary>Takes back what covered an overspend; back to the month view, or where the person came from.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Uncover(int id, string? returnUrl = null)
        {
            var result = await _drawdowns.UndoAsync(id, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction(nameof(Index));
        }

        /// <summary>Puts money drawn from a goal back ("Put 50 back").</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Repay(int id, string? returnUrl = null)
        {
            var result = await _drawdowns.RepayAsync(id, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _plans.DeleteAsync(id, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Edit));
        }

        private async Task<PlanFormViewModel> FillAsync(PlanFormViewModel form, PlansResponse overview)
        {
            var used = form.Lines.Select(l => l.Target).Where(t => t?.StartsWith("c:") == true).Select(t => int.TryParse(t![2..], out var id) ? id : 0).ToHashSet();
            var categories = await _categories.ActiveAsync(CategoryKind.Expense);
            var inactive = await _context.Categories.AsNoTracking().Where(c => used.Contains(c.Id) && !c.IsActive).ToListAsync();
            var rates = await _currency.LoadAsync();
            var today = UserPreferences.Today;

            form.Overview = overview;
            form.Categories = categories.Concat(inactive).OrderBy(c => c.Name).ToList();
            form.Members = await _household.ListAsync();
            form.Payers = (await _counterparties.ListAsync()).Where(c => c.IsActive).Select(c => c.Name).ToList();
            form.Rates = Enum.GetValues<Currency>().ToDictionary(
                from => from.ToString(),
                from => Enum.GetValues<Currency>()
                    .Select(to => (to, quote: rates.Find(from, to, today)))
                    .Where(x => x.quote != null)
                    .ToDictionary(x => x.to.ToString(), x => x.quote!.Rate));

            return form;
        }
    }
}
