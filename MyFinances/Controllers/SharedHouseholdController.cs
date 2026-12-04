using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers
{
    /// <summary>
    /// People › Shared household: the read-only view of a household someone
    /// shared with me. With no share, it says how sharing works.
    /// </summary>
    public class SharedHouseholdController : Controller
    {
        private readonly SharedHouseholdService _shared;

        public SharedHouseholdController(SharedHouseholdService shared)
        {
            _shared = shared;
        }

        public async Task<IActionResult> Index(int? id = null)
        {
            var mine = await _shared.SharedWithMeAsync();
            ViewBag.Shares = mine;

            var pick = id ?? mine.FirstOrDefault()?.ShareId;

            if (pick == null)
                return View((SharedHouseholdResponse?)null);

            var view = await _shared.ViewAsync(pick.Value, UserPreferences.Today);

            return view == null ? NotFound() : View(view);
        }
    }
}
