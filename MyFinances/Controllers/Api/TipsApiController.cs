using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>This week's tip, if any, and "Not now" and "Don't show this kind".</summary>
    [Route(ApiRoutes.Root + "/tips")]
    public class TipsApiController : ApiControllerBase
    {
        private readonly TipService _tips;

        public TipsApiController(TipService tips)
        {
            _tips = tips;
        }

        /// <summary>The tip for this week; 204 when there is none.</summary>
        [HttpGet("current")]
        public async Task<IActionResult> Current() =>
            await _tips.CurrentAsync(UserPreferences.Today) is { } tip ? Ok(tip) : NoContent();

        [HttpPost("{kind}/snooze")]
        public async Task<IActionResult> Snooze(string kind) =>
            From(await _tips.SnoozeAsync(kind, UserPreferences.Today), NoContent);

        [HttpPost("{kind}/mute")]
        public async Task<IActionResult> Mute(string kind) =>
            From(await _tips.MuteAsync(kind), NoContent);
    }
}
