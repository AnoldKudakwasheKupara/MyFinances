using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers
{
    /// <summary>
    /// The starting position: where money stood when the records began.
    /// Every part is optional and can be changed later; empty fields
    /// leave things as they are.
    /// </summary>
    public class StartController : Controller
    {
        private readonly StartService _start;

        public StartController(StartService start)
        {
            _start = start;
        }

        public async Task<IActionResult> Index(DateOnly? asOf = null)
        {
            var today = UserPreferences.Today;
            return View(await _start.GetAsync(today, asOf is { } on && on <= today ? on : null));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(StartingPositionRequest request)
        {
            // The blank rows for a new investment or person come back empty: leave them out.
            request.Investments = request.Investments
                .Where(i => i.HoldingId != null || !string.IsNullOrWhiteSpace(i.Name) || i.Value != null)
                .ToList();
            request.People = request.People
                .Where(p => !string.IsNullOrWhiteSpace(p.Person) || p.Amount != 0)
                .ToList();

            var result = await _start.SaveAsync(request, UserPreferences.Today);

            if (!result.Succeeded)
            {
                // Nothing typed is lost: the page comes back with what was sent.
                var today = UserPreferences.Today;
                ModelState.AddModelError(string.Empty, result.Message!);
                ViewData["Posted"] = request;
                return View(await _start.GetAsync(today, request.AsOf is { } on && on <= today ? on : null));
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Index), new { asOf = request.AsOf?.ToString("yyyy-MM-dd") });
        }
    }
}
