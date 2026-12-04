using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>Payers and payees: who money comes from and goes to.</summary>
    [Route(ApiRoutes.Root + "/counterparties")]
    public class CounterpartiesApiController : ApiControllerBase
    {
        private readonly CounterpartyService _counterparties;

        public CounterpartiesApiController(CounterpartyService counterparties)
        {
            _counterparties = counterparties;
        }

        /// <summary>Everyone, hidden ones too so old entries still show their names.</summary>
        [HttpGet]
        public Task<List<CounterpartyResponse>> List() => _counterparties.ListAsync();

        [HttpGet("{id:int}")]
        public async Task<ActionResult<CounterpartyResponse>> Get(int id) =>
            await _counterparties.GetAsync(id) is { } party ? party : NotFound();

        [HttpPost]
        public async Task<IActionResult> Create(CounterpartyRequest request)
        {
            var (result, id) = await _counterparties.SaveAsync(null, request);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not saved.");

            return CreatedAtAction(nameof(Get), new { id }, await _counterparties.GetAsync(id!.Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, CounterpartyRequest request)
        {
            var (result, _) = await _counterparties.SaveAsync(id, request);

            return await FromAsync(result, async () => Ok(await _counterparties.GetAsync(id)));
        }

        /// <summary>Moves every entry and debt onto another payer or payee, then removes this one.</summary>
        [HttpPost("{id:int}/merge")]
        public async Task<IActionResult> Merge(int id, CounterpartyMergeRequest request) =>
            await FromAsync(await _counterparties.MergeAsync(id, request.IntoId), async () => Ok(await _counterparties.GetAsync(request.IntoId)));

        /// <summary>Refused while entries or debts use it; hide or merge it instead.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _counterparties.DeleteAsync(id), NoContent);
    }
}
