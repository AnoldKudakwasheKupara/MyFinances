using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>Payers and payees: who money comes from and goes to, and the standing arrangements with them.</summary>
    [Route(ApiRoutes.Root + "/counterparties")]
    public class CounterpartiesApiController : ApiControllerBase
    {
        private readonly CounterpartyService _counterparties;
        private readonly ArrangementService _arrangements;

        public CounterpartiesApiController(CounterpartyService counterparties, ArrangementService arrangements)
        {
            _counterparties = counterparties;
            _arrangements = arrangements;
        }

        /// <summary>Everyone, hidden ones too so old entries still show their names, each with their arrangement.</summary>
        [HttpGet]
        public async Task<List<CounterpartyResponse>> List() =>
            await _arrangements.AttachAsync(await _counterparties.ListAsync(), UserPreferences.Today);

        [HttpGet("{id:int}")]
        public async Task<ActionResult<CounterpartyResponse>> Get(int id) =>
            await GetAsync(id) is { } party ? party : NotFound();

        private async Task<CounterpartyResponse?> GetAsync(int id) =>
            await _arrangements.AttachAsync(await _counterparties.GetAsync(id), UserPreferences.Today);

        [HttpPost]
        public async Task<IActionResult> Create(CounterpartyRequest request)
        {
            var (result, id) = await _counterparties.SaveAsync(null, request);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not saved.");

            return CreatedAtAction(nameof(Get), new { id }, await GetAsync(id!.Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, CounterpartyRequest request)
        {
            var (result, _) = await _counterparties.SaveAsync(id, request);

            return await FromAsync(result, async () => Ok(await GetAsync(id)));
        }

        /// <summary>Moves every entry and debt onto another payer or payee, then removes this one.</summary>
        [HttpPost("{id:int}/merge")]
        public async Task<IActionResult> Merge(int id, CounterpartyMergeRequest request) =>
            await FromAsync(await _counterparties.MergeAsync(id, request.IntoId), async () => Ok(await GetAsync(request.IntoId)));

        /// <summary>Refused while entries or debts use it; hide or merge it instead.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _counterparties.DeleteAsync(id), NoContent);

        /// <summary>Their standing arrangement as it stands today: this period, and inside and outside it this year.</summary>
        [HttpGet("{id:int}/arrangement")]
        public async Task<ActionResult<ArrangementResponse>> Arrangement(int id) =>
            await _arrangements.GetAsync(id, UserPreferences.Today) is { } arrangement ? arrangement : NotFound();

        /// <summary>Adds or changes their standing arrangement.</summary>
        [HttpPut("{id:int}/arrangement")]
        public async Task<IActionResult> SaveArrangement(int id, ArrangementRequest request)
        {
            var (result, arrangement) = await _arrangements.SaveAsync(id, request, UserPreferences.Today);

            return From(result, () => Ok(arrangement));
        }

        /// <summary>Removes their arrangement; past payments stay as they are.</summary>
        [HttpDelete("{id:int}/arrangement")]
        public async Task<IActionResult> RemoveArrangement(int id) =>
            From(await _arrangements.DeleteAsync(id), NoContent);
    }
}
