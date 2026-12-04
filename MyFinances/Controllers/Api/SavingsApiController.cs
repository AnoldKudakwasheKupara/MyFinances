using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// The Save view: saving rate, saved this cycle, this year and in
    /// total, the trend, the goals in order with their dates, the
    /// emergency fund, payday transfers to confirm, and extra income to
    /// place.
    /// </summary>
    [Route(ApiRoutes.Root + "/savings")]
    public class SavingsApiController : ApiControllerBase
    {
        private readonly SavingsService _savings;

        public SavingsApiController(SavingsService savings)
        {
            _savings = savings;
        }

        [HttpGet]
        public Task<SavingsResponse> Get() => _savings.SummaryAsync(UserPreferences.Today);

        /// <summary>
        /// Places some of this cycle's extra income towards a goal (a
        /// contribution, with a transfer when FromAccountId is given) or
        /// leaves it as buffer. Answers with the Save view as it now stands.
        /// </summary>
        [HttpPost("allocations")]
        public async Task<IActionResult> Allocate(IncomeAllocationRequest request)
        {
            var (result, _) = await _savings.AllocateAsync(request, UserPreferences.Today);
            return await FromAsync(result, async () => Ok(await _savings.SummaryAsync(UserPreferences.Today)));
        }

        /// <summary>Takes a placement back while its cycle runs, with the contribution it made.</summary>
        [HttpDelete("allocations/{id:int}")]
        public async Task<IActionResult> Undo(int id) =>
            From(await _savings.UndoAllocationAsync(id, UserPreferences.Today), NoContent);
    }
}
