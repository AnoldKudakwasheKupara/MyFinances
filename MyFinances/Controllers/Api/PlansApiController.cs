using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// The monthly plan: its versions, changes from this cycle or the
    /// next, a first plan from budgets, and the month view.
    /// </summary>
    [Route(ApiRoutes.Root + "/plans")]
    public class PlansApiController : ApiControllerBase
    {
        private readonly PlanService _plans;

        public PlansApiController(PlanService plans)
        {
            _plans = plans;
        }

        /// <summary>The version running this cycle (or the next one, if only that exists), every version and the cycle dates.</summary>
        [HttpGet]
        public Task<PlansResponse> Overview() => _plans.OverviewAsync(UserPreferences.Today);

        [HttpGet("{id:int}")]
        public async Task<ActionResult<PlanResponse>> Get(int id) =>
            await _plans.GetAsync(id, UserPreferences.Today) is { } plan ? plan : NotFound();

        /// <summary>
        /// The month view of the cycle holding a date (yyyy-MM-dd; today
        /// when left out): verdict, left to spend, income, saving, lines.
        /// </summary>
        [HttpGet("month")]
        public Task<PlanMonthResponse> Month([FromQuery] DateOnly? date = null) =>
            _plans.MonthAsync(date ?? UserPreferences.Today, UserPreferences.Today);

        /// <summary>
        /// Saves the plan from this cycle or the next (From). A version
        /// already starting then changes; otherwise a new one starts.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Save(PlanRequest request)
        {
            var (result, id) = await _plans.SaveAsync(request, UserPreferences.Today);

            if (!result.Succeeded)
                return Refused(result.Message ?? "The plan was not saved.");

            return CreatedAtAction(nameof(Get), new { id }, await _plans.GetAsync(id!.Value, UserPreferences.Today));
        }

        /// <summary>Changes one version as it is; refused for a version that has planned past cycles.</summary>
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, PlanRequest request)
        {
            var (result, _) = await _plans.UpdateAsync(id, request, UserPreferences.Today);

            return await FromAsync(result, async () => Ok(await _plans.GetAsync(id, UserPreferences.Today)));
        }

        /// <summary>A first plan from the budgets running now; refused once there is a plan.</summary>
        [HttpPost("from-budgets")]
        public async Task<IActionResult> FromBudgets()
        {
            var (result, id) = await _plans.FromBudgetsAsync(UserPreferences.Today);

            if (!result.Succeeded)
                return Refused(result.Message ?? "The plan was not made.");

            return CreatedAtAction(nameof(Get), new { id }, await _plans.GetAsync(id!.Value, UserPreferences.Today));
        }

        /// <summary>Removes a version that has not planned a past cycle; the one before carries on.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _plans.DeleteAsync(id, UserPreferences.Today), NoContent);
    }
}
