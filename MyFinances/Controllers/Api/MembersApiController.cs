using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>The household: who spending is recorded for, the account holder first.</summary>
    [Route(ApiRoutes.Root + "/members")]
    public class MembersApiController : ApiControllerBase
    {
        private readonly HouseholdService _household;

        public MembersApiController(HouseholdService household)
        {
            _household = household;
        }

        /// <summary>Everyone, hidden ones too so old entries still show their names. The account holder is made if missing.</summary>
        [HttpGet]
        public Task<List<MemberResponse>> List() => _household.ListAsync();

        [HttpGet("{id:int}")]
        public async Task<ActionResult<MemberResponse>> Get(int id) =>
            await _household.GetAsync(id) is { } member ? member : NotFound();

        [HttpPost]
        public async Task<IActionResult> Create(MemberRequest request)
        {
            var (result, id) = await _household.SaveAsync(null, request);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not saved.");

            return CreatedAtAction(nameof(Get), new { id }, await _household.GetAsync(id!.Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, MemberRequest request)
        {
            var (result, _) = await _household.SaveAsync(id, request);

            return await FromAsync(result, async () => Ok(await _household.GetAsync(id)));
        }

        /// <summary>Refused for the account holder, and while entries name them; hide them instead.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _household.DeleteAsync(id), NoContent);
    }
}
