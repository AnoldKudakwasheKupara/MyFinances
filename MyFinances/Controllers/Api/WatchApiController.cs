using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>The watch list (at most five items, ranked) and its rules.</summary>
    [Route(ApiRoutes.Root + "/watch")]
    public class WatchApiController : ApiControllerBase
    {
        private readonly WatchService _watch;

        public WatchApiController(WatchService watch)
        {
            _watch = watch;
        }

        /// <summary>What needs attention; <c>all=true</c> lists every item, not only the first five.</summary>
        [HttpGet]
        public Task<WatchListResponse> Get([FromQuery] bool all = false) =>
            _watch.ListAsync(UserPreferences.Today, all ? int.MaxValue : Watch.MaxItems);

        [HttpGet("settings")]
        public Task<List<WatchRuleResponse>> Settings() => _watch.RulesAsync();

        /// <summary>Mutes or turns on a rule, and sets its threshold (empty: the default).</summary>
        [HttpPut("settings/{rule}")]
        public async Task<IActionResult> Set(string rule, WatchRuleRequest request) =>
            await FromAsync(await _watch.SetAsync(rule, request), async () => Ok(await _watch.RulesAsync()));

        /// <summary>Mutes the rule behind an item, from the list itself.</summary>
        [HttpPost("{rule}/mute")]
        public async Task<IActionResult> Mute(string rule) =>
            await FromAsync(await _watch.MuteAsync(rule), async () => Ok(await _watch.ListAsync(UserPreferences.Today)));
    }
}
