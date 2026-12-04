using Microsoft.AspNetCore.Mvc;
using MyFinances.Services;

namespace MyFinances.Controllers
{
    /// <summary>Activity › Insights: group share drift, the biggest changes and month-of-year patterns.</summary>
    public class InsightsController : Controller
    {
        private readonly InsightsService _insights;

        public InsightsController(InsightsService insights)
        {
            _insights = insights;
        }

        public async Task<IActionResult> Index() =>
            View(await _insights.BuildAsync(UserPreferences.Today));
    }
}
