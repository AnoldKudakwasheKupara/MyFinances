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
        /// <summary>Places extra income in goals and the buffer at once; the rest stays to spend.</summary>
        [HttpPost("split")]
        public async Task<IActionResult> Split(SplitRequest request)
        {
            var result = await _savings.SplitAsync(request, UserPreferences.Today);
            return await FromAsync(result, async () => Ok(new SavingsChanged(result.Message ?? "", await _savings.SummaryAsync(UserPreferences.Today))));
        }

        /// <summary>"What if I saved more?": the effect of saving this much more a month. Changes nothing.</summary>
        [HttpGet("what-if")]
        public Task<WhatIfResponse> WhatIf([FromQuery] decimal extra = 0) => _savings.WhatIfAsync(extra, UserPreferences.Today);

        /// <summary>Apply: lowers the lines the extra comes from, from the next cycle.</summary>
        [HttpPost("what-if")]
        public async Task<IActionResult> Apply(WhatIfRequest request)
        {
            var (result, _) = await _savings.ApplyWhatIfAsync(request.Extra, UserPreferences.Today);
            return await FromAsync(result, async () => Ok(new SavingsChanged(result.Message ?? "", await _savings.SummaryAsync(UserPreferences.Today))));
        }

        [HttpDelete("allocations/{id:int}")]
        public async Task<IActionResult> Undo(int id) =>
            From(await _savings.UndoAllocationAsync(id, UserPreferences.Today), NoContent);
    }
}
