using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;

namespace MyFinances.Controllers
{
    public class HomeController : Controller
    {
        private readonly DashboardService _dashboard;
        private readonly WatchService _watch;
        private readonly TipService _tips;

        public HomeController(DashboardService dashboard, WatchService watch, TipService tips)
        {
            _dashboard = dashboard;
            _watch = watch;
            _tips = tips;
        }

        public async Task<IActionResult> Index(DashboardPeriod? period = null, SeriesGrain view = SeriesGrain.Monthly)
        {
            var model = await _dashboard.BuildAsync(period, view);

            // "What needs attention?" and this week's tip, each in its own partial.
            model.Watch = await _watch.ListAsync(UserPreferences.Today);
            model.Tip = await _tips.CurrentAsync(UserPreferences.Today);

            return View(model);
        }

        [AllowAnonymous]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error() => View();

        [AllowAnonymous]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Status(int id) => View(id);

        // Public, so Google and the others can link to it from their sign-in screens.
        [AllowAnonymous]
        public IActionResult Privacy() => View();
    }
}
