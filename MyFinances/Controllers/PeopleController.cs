using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    /// <summary>
    /// People: who owes whom, master and detail. The first tab of the
    /// People section; every figure comes from <see cref="PeopleService"/>.
    /// </summary>
    public class PeopleController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly PeopleService _people;

        public PeopleController(ApplicationDbContext context, PeopleService people)
        {
            _context = context;
            _people = people;
        }

        public async Task<IActionResult> Index(string? show = null, int? id = null)
        {
            var list = await _people.ListAsync();
            var view = show is "owe" or "owed" ? show : "all";

            // Wide screens show someone straight away: the first with something open.
            id ??= list.People.FirstOrDefault()?.CounterpartyId;

            return View("Index", new PeopleIndexViewModel
            {
                List = list,
                Show = view,
                Selected = id == null ? null : await _people.LedgerAsync(id.Value),
                Accounts = await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking().Where(a => !a.IsArchived).OrderBy(a => a.Name).ToListAsync()
            });
        }

        public async Task<IActionResult> Details(int id, string? show = null)
        {
            if (!await _context.Counterparties.AnyAsync(c => c.Id == id))
                return NotFound();

            return await Index(show, id);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Repay(int id, PersonRepayRequest form)
        {
            var result = await _people.RepayAsync(id, form);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            // A refused repayment keeps what was typed (5.5).
            if (!result.Succeeded)
            {
                TempData["RepayAmount"] = form.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                TempData["RepayDate"] = form.Date.ToString("yyyy-MM-dd");
                TempData["RepayAccount"] = form.AccountId?.ToString();
                TempData["RepayNotes"] = form.Notes;
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Remind(int id, DateOnly? on, bool clear = false)
        {
            var result = await _people.RemindAsync(id, clear ? null : on);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        /// <summary>The answer to "Was this a gift or a loan?" from the notice after saving, or from a person's history.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GiftOrLoan(GiftOrLoanRequest form, string? returnUrl = null)
        {
            var (result, id) = await _people.AnswerAsync(form);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            if (Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl!);

            return result.Succeeded && form.Answer == GiftOrLoanAnswer.Loan && id != null
                ? RedirectToAction(nameof(Details), new { id })
                : RedirectToAction("Index", "Transactions");
        }
    }
}
