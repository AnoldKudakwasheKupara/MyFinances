using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Regular entries: salary, rent, subscriptions, regular support.
    /// Never posted on their own: each waits as a pending item until it is
    /// confirmed (as it is or changed) or skipped.
    /// </summary>
    [Route(ApiRoutes.Root + "/recurring")]
    public class RecurringApiController : ApiControllerBase
    {
        private readonly RecurringService _recurring;

        public RecurringApiController(RecurringService recurring)
        {
            _recurring = recurring;
        }

        [HttpGet]
        public Task<List<RecurringEntryResponse>> List() => _recurring.ListAsync(UserPreferences.Today);

        /// <summary>What waits to be confirmed, and what comes in the next week; Count is for the badge.</summary>
        [HttpGet("pending")]
        public Task<RecurringPendingResponse> Pending() => _recurring.PendingAsync(UserPreferences.Today);

        [HttpGet("{id:int}")]
        public async Task<ActionResult<RecurringEntryResponse>> Get(int id) =>
            await _recurring.GetAsync(id, UserPreferences.Today) is { } r ? r : NotFound();

        [HttpPost]
        public async Task<IActionResult> Create(RecurringEntryRequest request)
        {
            var (result, id) = await _recurring.SaveAsync(null, request);

            return await FromAsync(result, async () =>
            {
                var saved = (await _recurring.GetAsync(id!.Value, UserPreferences.Today))!;
                return CreatedAtAction(nameof(Get), new { id = saved.Id }, saved);
            });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, RecurringEntryRequest request) =>
            await FromAsync((await _recurring.SaveAsync(id, request)).Result,
                async () => Ok(await _recurring.GetAsync(id, UserPreferences.Today)));

        /// <summary>Deletes the template; entries already recorded from it stay.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) => From(await _recurring.DeleteAsync(id), NoContent);

        /// <summary>Records the occurrence on Date, as it is or with the changes given, and moves the entry on.</summary>
        [HttpPost("{id:int}/confirm")]
        public async Task<IActionResult> Confirm(int id, RecurringConfirmRequest request)
        {
            var (result, transactionId) = await _recurring.ConfirmAsync(id, request);

            return await FromAsync(result, async () =>
                Ok(new RecurringDone(result.Message!, transactionId, (await _recurring.GetAsync(id, UserPreferences.Today))!)));
        }

        /// <summary>Moves past the occurrence on Date without recording anything.</summary>
        [HttpPost("{id:int}/skip")]
        public async Task<IActionResult> Skip(int id, RecurringSkipRequest request)
        {
            var result = await _recurring.SkipAsync(id, request);

            return await FromAsync(result, async () =>
                Ok(new RecurringDone(result.Message!, null, (await _recurring.GetAsync(id, UserPreferences.Today))!)));
        }
    }
}
