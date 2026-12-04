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
        private readonly DrawdownService _drawdowns;

        public PlansApiController(PlanService plans, DrawdownService drawdowns)
        {
            _plans = plans;
            _drawdowns = drawdowns;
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
        /// What a saved expense did to its line, for the note after saving
        /// ("Groceries is $20.00 above plan. This delays Holiday by about 3
        /// days."). Name the entry by its id or by the id the phone gave it.
        /// When the entry took its line past its ceiling (or its plan),
        /// Cover offers what can pay for the extra.
        /// </summary>
        [HttpGet("effect")]
        public async Task<ActionResult<PlanEntryEffect>> Effect([FromQuery] int? transactionId = null, [FromQuery] Guid? clientId = null) =>
            await _drawdowns.EffectAsync(transactionId, clientId, UserPreferences.Today) is { } effect ? effect : NotFound();

        /// <summary>"Cover the extra from:" for an entry, with the covers it already has.</summary>
        [HttpGet("cover")]
        public async Task<ActionResult<CoverOffer>> Cover([FromQuery] int? transactionId = null, [FromQuery] Guid? clientId = null) =>
            await _drawdowns.OfferAsync(transactionId, clientId, UserPreferences.Today) is { } offer ? offer : NotFound();

        /// <summary>
        /// Covers an entry's extra from another line (a move), the emergency
        /// fund or a goal (a withdrawal), or the next cycle's plan; or leaves
        /// it over, which records nothing. Never blocks the entry.
        /// </summary>
        [HttpPost("cover")]
        public async Task<IActionResult> Cover(CoverRequest request)
        {
            var (result, id) = await _drawdowns.CoverAsync(request, UserPreferences.Today);

            return await FromAsync(result, async () =>
            {
                var offer = await _drawdowns.OfferAsync(request.TransactionId, request.ClientId, UserPreferences.Today);
                return Ok(new CoverDone(result.Message ?? "", offer?.Existing.FirstOrDefault(d => d.Id == id), offer));
            });
        }

        /// <summary>Puts money drawn from a goal back ("Put 50 back"), which restores the goal.</summary>
        [HttpPost("cover/{id:int}/repay")]
        public async Task<IActionResult> Repay(int id)
        {
            var result = await _drawdowns.RepayAsync(id, UserPreferences.Today);
            return From(result, () => Ok(new CoverDone(result.Message ?? "", null, null)));
        }

        /// <summary>Takes a cover back: the goal gets its money back, or the move or borrow is undone while the cycle runs.</summary>
        [HttpDelete("cover/{id:int}")]
        public async Task<IActionResult> Uncover(int id) =>
            From(await _drawdowns.UndoAsync(id, UserPreferences.Today), NoContent);

        /// <summary>Kinds of money coming in, with their plain words and how sure each is by default.</summary>
        [HttpGet("income-kinds")]
        public IReadOnlyList<IncomeKindInfo> IncomeKinds() => Contracts.IncomeKinds.All;

        /// <summary>
        /// Lines for a learner on an allowance (data and airtime, transport,
        /// lunch and snacks, supplies, fun), each on a category found or
        /// added. Only offered: the plan changes when it is saved.
        /// </summary>
        [HttpPost("templates/learner")]
        public Task<PlanTemplateResponse> Learner() => _plans.LearnerTemplateAsync();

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

        /// <summary>
        /// Moves money between two lines of the running cycle, for that
        /// cycle only. From saving (FromLineId empty) it is refused unless
        /// ConfirmLowerSaving is set; the refusal says what saving becomes.
        /// Answers with the month view as it now stands.
        /// </summary>
        [HttpPost("moves")]
        public async Task<IActionResult> Move(PlanMoveRequest request)
        {
            var (result, _) = await _plans.MoveAsync(request, UserPreferences.Today);

            return await FromAsync(result, async () => Ok(await _plans.MonthAsync(request.Date ?? UserPreferences.Today, UserPreferences.Today)));
        }

        /// <summary>Undoes a move while its cycle is running.</summary>
        [HttpDelete("moves/{id:int}")]
        public async Task<IActionResult> UndoMove(int id) =>
            From(await _plans.UndoMoveAsync(id, UserPreferences.Today), NoContent);

        /// <summary>Removes a version that has not planned a past cycle; the one before carries on.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _plans.DeleteAsync(id, UserPreferences.Today), NoContent);
    }
}
