using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Household sharing. The owner's side (sharing): invite, stop, and
    /// choose what is shared. The partner's side (shared): accept, the
    /// read-only shared view, and leave. A share that is not Active with
    /// the signed-in person as its partner answers 404, as any record of
    /// someone else's does.
    /// </summary>
    [Route(ApiRoutes.Root)]
    public class SharingApiController : ApiControllerBase
    {
        private readonly SharingService _sharing;
        private readonly SharedHouseholdService _shared;
        private readonly EmailService _email;

        public SharingApiController(SharingService sharing, SharedHouseholdService shared, EmailService email)
        {
            _sharing = sharing;
            _shared = shared;
            _email = email;
        }

        [HttpGet("sharing")]
        public Task<SharingResponse> Overview() => _sharing.OverviewAsync(UserPreferences.Today);

        /// <summary>Invites a partner. The link comes back once, here; only its hash is kept.</summary>
        [HttpPost("sharing/invite")]
        public async Task<IActionResult> Invite(ShareInviteRequest request)
        {
            var root = string.IsNullOrWhiteSpace(_email.BaseUrl) ? $"{Request.Scheme}://{Request.Host}" : _email.BaseUrl;
            var (result, invite) = await _sharing.InviteAsync(request, root);

            return From(result, () => StatusCode(StatusCodes.Status201Created, invite));
        }

        [HttpPost("sharing/{id:int}/revoke")]
        public async Task<IActionResult> Revoke(int id) =>
            From(await _sharing.RevokeAsync(id), NoContent);

        [HttpPut("sharing/lines/{lineId:int}")]
        public async Task<IActionResult> Line(int lineId, ShareLineRequest request) =>
            From(await _sharing.SetLineAsync(lineId, request), NoContent);

        [HttpPut("sharing/goals/{goalId:int}")]
        public async Task<IActionResult> Goal(int goalId, ShareSwitchRequest request) =>
            From(await _sharing.SetGoalAsync(goalId, request.Shared), NoContent);

        [HttpPut("sharing/habits")]
        public async Task<IActionResult> Habits(ShareSwitchRequest request) =>
            From(await _sharing.SetHabitsAsync(request.Shared), NoContent);

        /// <summary>Accepts an invite with the token or the whole link.</summary>
        [HttpPost("sharing/accept")]
        public async Task<IActionResult> Accept(ShareAcceptRequest request)
        {
            var (result, share) = await _shared.AcceptAsync(request.Token);

            return From(result, () => Ok(share));
        }

        /// <summary>The households shared with me.</summary>
        [HttpGet("shared")]
        public Task<List<SharedWithMe>> SharedWithMe() => _shared.SharedWithMeAsync();

        /// <summary>The shared household view for the running cycle, read-only; 404 unless the share is active and mine.</summary>
        [HttpGet("shared/{shareId:int}")]
        public async Task<IActionResult> View(int shareId) =>
            await _shared.ViewAsync(shareId, UserPreferences.Today) is { } view ? Ok(view) : NotFound();

        [HttpPost("shared/{shareId:int}/leave")]
        public async Task<IActionResult> Leave(int shareId) =>
            From(await _shared.LeaveAsync(shareId), NoContent);
    }
}
