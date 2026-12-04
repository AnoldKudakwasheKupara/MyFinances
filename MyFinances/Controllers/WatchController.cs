using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    /// <summary>
    /// The whole watch list, and its rules under Settings: mute a rule or
    /// change its threshold. Muting an item on Home mutes its rule here.
    /// </summary>
    public class WatchController : Controller
    {
        private readonly WatchService _watch;

        public WatchController(WatchService watch)
        {
            _watch = watch;
        }

        public async Task<IActionResult> Index() => View(new WatchPageViewModel
        {
            Items = await _watch.AllAsync(UserPreferences.Today),
            Rules = await _watch.RulesAsync()
        });

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Mute(string rule, string? returnUrl = null)
        {
            var result = await _watch.MuteAsync(rule);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction("Index", "Home");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(string rule, bool on, decimal? threshold)
        {
            var result = await _watch.SetAsync(rule, new WatchRuleRequest { Muted = !on, Threshold = threshold });

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Succeeded ? "Saved." : result.Message;

            return RedirectToAction(nameof(Index), null, "rules");
        }
    }
}
