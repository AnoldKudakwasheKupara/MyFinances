using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    /// <summary>The household: who spending is recorded for, the account holder included.</summary>
    public class HouseholdController : Controller
    {
        private readonly HouseholdService _household;

        public HouseholdController(HouseholdService household)
        {
            _household = household;
        }

        public async Task<IActionResult> Index(int? edit = null) =>
            View(await BuildAsync(edit, null));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save([Bind(Prefix = "Form")] MemberFormViewModel form)
        {
            if (ModelState.IsValid)
            {
                var request = form.ToRequest();

                // A change of name or role leaves them shown or hidden as they were.
                if (form.Id != null && await _household.GetAsync(form.Id.Value) is { } existing)
                    request.IsActive = existing.IsActive;

                var (result, _) = await _household.SaveAsync(form.Id, request);

                if (!result.Found)
                    return NotFound();

                if (result.Succeeded)
                {
                    TempData["Flash"] = result.Message;
                    return RedirectToAction(nameof(Index));
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            return View(nameof(Index), await BuildAsync(null, form));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Active(int id, bool active)
        {
            var member = await _household.GetAsync(id);

            if (member == null)
                return NotFound();

            var (result, _) = await _household.SaveAsync(id, new MemberRequest { Name = member.Name, Role = member.Role, IsActive = active });

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Succeeded
                ? (active ? $"{member.Name} is back in the pickers." : $"{member.Name} is hidden from the pickers. Past entries keep the name.")
                : result.Message;

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _household.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        private async Task<HouseholdViewModel> BuildAsync(int? edit, MemberFormViewModel? form)
        {
            var members = await _household.ListAsync();

            if (form == null && edit != null && members.FirstOrDefault(m => m.Id == edit) is { } m)
                form = MemberFormViewModel.From(m);

            return new HouseholdViewModel
            {
                Members = members,
                Form = form ?? new MemberFormViewModel()
            };
        }
    }
}
