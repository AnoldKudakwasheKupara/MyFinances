using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers
{
    /// <summary>
    /// Settings › Sharing: invite a partner, stop a share, choose what is
    /// shared; and the page an invite link opens, where the partner accepts.
    /// </summary>
    public class SharingController : Controller
    {
        private const string InviteLinkKey = "InviteLink";

        private readonly SharingService _sharing;
        private readonly SharedHouseholdService _shared;
        private readonly EmailService _email;
        private readonly HouseholdService _household;

        public SharingController(SharingService sharing, SharedHouseholdService shared, EmailService email, HouseholdService household)
        {
            _sharing = sharing;
            _shared = shared;
            _email = email;
            _household = household;
        }

        public async Task<IActionResult> Index()
        {
            ViewBag.InviteLink = TempData[InviteLinkKey] as string;
            ViewBag.Members = (await _household.ListAsync()).Where(m => m.IsActive && !m.IsAccountHolder).ToList();

            return View(await _sharing.OverviewAsync(UserPreferences.Today));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Invite(string? email, int? memberId)
        {
            var root = string.IsNullOrWhiteSpace(_email.BaseUrl) ? $"{Request.Scheme}://{Request.Host}" : _email.BaseUrl;
            var (result, invite) = await _sharing.InviteAsync(new ShareInviteRequest { Email = email ?? string.Empty, MemberId = memberId }, root);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            // Without email, the link is shown once so the owner can send it.
            if (invite is { EmailSent: false })
                TempData[InviteLinkKey] = invite.Link;

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Revoke(int id) => Done(await _sharing.RevokeAsync(id));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Line(int id, bool shared, bool privateAllowance) =>
            Done(await _sharing.SetLineAsync(id, new ShareLineRequest { Shared = shared, PrivateAllowance = shared && privateAllowance }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Goal(int id, bool shared) => Done(await _sharing.SetGoalAsync(id, shared));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Habits(bool shared) => Done(await _sharing.SetHabitsAsync(shared));

        /// <summary>The invite link lands here (after sign-in or sign-up): whose household, and Accept.</summary>
        public async Task<IActionResult> Accept(string? token)
        {
            // The token is in this page's address: never pass it on to another site.
            Response.Headers["Referrer-Policy"] = "no-referrer";
            ViewBag.Token = token;

            return View(await _shared.PreviewAsync(token));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [ActionName("Accept")]
        public async Task<IActionResult> AcceptPost(string? token)
        {
            var (result, share) = await _shared.AcceptAsync(token);

            if (!result.Succeeded || share == null)
            {
                Response.Headers["Referrer-Policy"] = "no-referrer";
                ViewBag.Token = token;
                return View("Accept", new ShareInvitePreview(false, null, null, result.Message));
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction("Index", "SharedHousehold", new { id = share.ShareId });
        }

        /// <summary>The partner stops seeing a household.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Leave(int id)
        {
            var result = await _shared.LeaveAsync(id);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return RedirectToAction("Index", "SharedHousehold");
        }

        private IActionResult Done(ServiceResult result)
        {
            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return RedirectToAction(nameof(Index));
        }
    }
}
