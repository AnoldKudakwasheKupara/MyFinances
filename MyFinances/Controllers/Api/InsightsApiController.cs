using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>The spending insights: group share drift, the biggest changes, and month-of-year patterns.</summary>
    [Route(ApiRoutes.Root + "/insights")]
    public class InsightsApiController : ApiControllerBase
    {
        private readonly InsightsService _insights;

        public InsightsApiController(InsightsService insights)
        {
            _insights = insights;
        }

        [HttpGet]
        public Task<InsightsResponse> Get() => _insights.BuildAsync(UserPreferences.Today);
    }
}
