using Microsoft.AspNetCore.Mvc;
using MyFinances.Services;

namespace MyFinances.Controllers
{
    /// <summary>"Not now" and "Don't show this kind" on Home's tip.</summary>
    public class TipsController : Controller
    {
        private readonly TipService _tips;

        public TipsController(TipService tips)
        {
            _tips = tips;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Snooze(string kind)
        {
            var result = await _tips.SnoozeAsync(kind, UserPreferences.Today);
            return result.Found ? RedirectToAction("Index", "Home") : NotFound();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Mute(string kind)
        {
            var result = await _tips.MuteAsync(kind);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;
            return RedirectToAction("Index", "Home");
        }
    }
}
