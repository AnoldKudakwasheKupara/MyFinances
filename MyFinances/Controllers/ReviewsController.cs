using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.Controllers
{
    /// <summary>The monthly review with its decisions, and the year-end review with its PDF (under Plan).</summary>
    public class ReviewsController : Controller
    {
        private readonly ReviewService _reviews;

        public ReviewsController(ReviewService reviews)
        {
            _reviews = reviews;
        }

        public IActionResult Index() => RedirectToAction(nameof(Month));

        /// <summary>The cycle holding the date; by default the running one in its last days, else the one before.</summary>
        public async Task<IActionResult> Month(DateOnly? date = null)
        {
            var today = UserPreferences.Today;

            if (date == null)
            {
                var running = await _reviews.MonthAsync(today, today);
                date = running.CanReview ? today : running.Previous;
            }

            return View(await _reviews.MonthAsync(date.Value, today));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Month(DateOnly cycleStart, Dictionary<int, ReviewDecision>? decisions)
        {
            var request = new ReviewDoneRequest
            {
                CycleStart = cycleStart,
                Decisions = (decisions ?? []).Select(d => new ReviewDecisionRequest { LineId = d.Key, Decision = d.Value }).ToList()
            };

            var (result, _) = await _reviews.DoneAsync(request, UserPreferences.Today);
            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Month), new { date = cycleStart.ToString("yyyy-MM-dd") });
        }

        public async Task<IActionResult> Year(int? year = null) =>
            View(await _reviews.YearAsync(year ?? UserPreferences.Today.Year, UserPreferences.Today));

        [ShowAmounts]
        public async Task<IActionResult> YearPdf(int? year, [FromServices] UserManager<ApplicationUser> users)
        {
            var review = await _reviews.YearAsync(year ?? UserPreferences.Today.Year, UserPreferences.Today);
            var owner = (await users.GetUserAsync(User))?.FullName ?? "";

            return File(ReviewExport.YearPdf(review, owner), "application/pdf", ReviewExport.FileName(review));
        }
    }
}
