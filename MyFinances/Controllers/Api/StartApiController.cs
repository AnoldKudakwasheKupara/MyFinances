using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// The starting position: the ledger start date, account balances on
    /// a date, what goals already had, investments and who owes whom. All
    /// optional and editable later.
    /// </summary>
    [Route(ApiRoutes.Root + "/start")]
    public class StartApiController : ApiControllerBase
    {
        private readonly StartService _start;

        public StartApiController(StartService start)
        {
            _start = start;
        }

        /// <summary>The starting position, with balances on a date (yyyy-MM-dd; the ledger start date, else today, when left out).</summary>
        [HttpGet]
        public Task<StartingPositionResponse> Get([FromQuery] DateOnly? asOf = null) =>
            _start.GetAsync(UserPreferences.Today, asOf);

        /// <summary>Saves the parts given, as one change; refused as a whole if one part is.</summary>
        [HttpPut]
        public async Task<IActionResult> Save(StartingPositionRequest request)
        {
            var result = await _start.SaveAsync(request, UserPreferences.Today);

            return await FromAsync(result, async () =>
                Ok(new StartingPositionSaved(result.Message ?? "", await _start.GetAsync(UserPreferences.Today, request.AsOf))));
        }
    }
}
