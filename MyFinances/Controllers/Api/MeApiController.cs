using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/me")]
    public class MeApiController : ApiControllerBase
    {
        private readonly UserManager<ApplicationUser> _users;
        private readonly UserPreferences _preferences;

        public MeApiController(UserManager<ApplicationUser> users, UserPreferences preferences)
        {
            _users = users;
            _preferences = preferences;
        }

        /// <summary>Who is signed in, and the settings the app follows.</summary>
        [HttpGet]
        public async Task<ActionResult<MeResponse>> Get()
        {
            var user = await _users.GetUserAsync(User);

            if (user == null)
                return Unauthorized();

            var settings = await _preferences.GetAsync();

            return new MeResponse(
                user.Id,
                user.FullName,
                user.Email ?? string.Empty,
                settings.ReportingCurrency,
                settings.DateFormat,
                settings.Theme,
                settings.DefaultAccountId);
        }
    }
}
