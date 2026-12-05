using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.Controllers.Api
{
    /// <summary>The monthly review with its decisions, and the year-end review with its PDF.</summary>
    [Route(ApiRoutes.Root + "/reviews")]
    public class ReviewsApiController : ApiControllerBase
    {
        private readonly ReviewService _reviews;

        public ReviewsApiController(ReviewService reviews)
        {
            _reviews = reviews;
        }

        /// <summary>The review of the cycle holding <paramref name="date"/>; by default the last one that ended.</summary>
        [HttpGet("month")]
        public async Task<ReviewResponse> Month([FromQuery] DateOnly? date)
        {
            var today = UserPreferences.Today;

            if (date == null)
            {
                var running = await _reviews.MonthAsync(today, today);
                date = running.CanReview ? today : running.Previous;
            }

            return await _reviews.MonthAsync(date.Value, today);
        }

        /// <summary>Marks a cycle reviewed and applies a decision for each overrun, from the next cycle.</summary>
        [HttpPost("month")]
        public async Task<IActionResult> Done(ReviewDoneRequest request)
        {
            var (result, review) = await _reviews.DoneAsync(request, UserPreferences.Today);
            return From(result, () => Ok(new ReviewDone(result.Message ?? "Review saved.", review!)));
        }

        /// <summary>The year starting in <paramref name="year"/> (the financial year in Settings); by default the current one.</summary>
        [HttpGet("year")]
        public Task<YearReviewResponse> Year([FromQuery] int? year) =>
            _reviews.YearAsync(year ?? DefaultYear(), UserPreferences.Today);

        /// <summary>The same year-end review as a PDF, printing the very cells the screen shows.</summary>
        [HttpGet("year/pdf")]
        [Produces("application/pdf")]
        public async Task<IActionResult> YearPdf([FromQuery] int? year, [FromServices] UserManager<ApplicationUser> users)
        {
            var review = await _reviews.YearAsync(year ?? DefaultYear(), UserPreferences.Today);
            var owner = (await users.GetUserAsync(User))?.FullName ?? "";

            return File(ReviewExport.YearPdf(review, owner), "application/pdf", ReviewExport.FileName(review));
        }

        private static int DefaultYear() => UserPreferences.Today.Year;
    }
}
