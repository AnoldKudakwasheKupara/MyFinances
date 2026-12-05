using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Projects: budget, spent and left, items needed against bought,
    /// spending by category, a business project's sales and result, and
    /// the entries tagged to each. The same service as the website's
    /// project pages, so the figures and refusals are the same.
    /// </summary>
    [Route(ApiRoutes.Root + "/projects")]
    public class ProjectsApiController : ApiControllerBase
    {
        private readonly ProjectService _projects;

        public ProjectsApiController(ProjectService projects)
        {
            _projects = projects;
        }

        /// <summary>Every project, the running ones first. ?active=true: only active ones, for quick add.</summary>
        [HttpGet]
        public async Task<List<ProjectResponse>> List([FromQuery] bool active = false) =>
            active ? await _projects.ActiveAsync() : await _projects.ListAsync();

        [HttpGet("{id:int}")]
        public async Task<ActionResult<ProjectDetailResponse>> Get(int id) =>
            await _projects.DetailAsync(id) is { } detail ? detail : NotFound();

        [HttpPost]
        public async Task<IActionResult> Create(ProjectRequest request)
        {
            var (result, id) = await _projects.SaveAsync(null, request);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not saved.");

            return CreatedAtAction(nameof(Get), new { id }, await _projects.DetailAsync(id!.Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, ProjectRequest request)
        {
            var (result, _) = await _projects.SaveAsync(id, request);

            return await FromAsync(result, async () => Ok(await _projects.DetailAsync(id)));
        }

        /// <summary>Planning, active, paused or done.</summary>
        [HttpPost("{id:int}/status")]
        public async Task<IActionResult> Status(int id, ProjectStatusRequest request) =>
            await FromAsync(await _projects.SetStatusAsync(id, request.Status), async () => Ok(await _projects.DetailAsync(id)));

        /// <summary>Its items go with it; its entries stay and lose only the tag.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _projects.DeleteAsync(id), NoContent);

        // ---------- Items ----------

        [HttpPost("{id:int}/items")]
        public async Task<IActionResult> AddItem(int id, ProjectItemRequest request)
        {
            var (result, _) = await _projects.SaveItemAsync(id, null, request);

            return await FromAsync(result, async () => Ok(await _projects.DetailAsync(id)));
        }

        [HttpPut("{id:int}/items/{itemId:int}")]
        public async Task<IActionResult> UpdateItem(int id, int itemId, ProjectItemRequest request)
        {
            var (result, _) = await _projects.SaveItemAsync(id, itemId, request);

            return await FromAsync(result, async () => Ok(await _projects.DetailAsync(id)));
        }

        [HttpDelete("{id:int}/items/{itemId:int}")]
        public async Task<IActionResult> RemoveItem(int id, int itemId) =>
            await FromAsync(await _projects.RemoveItemAsync(id, itemId), async () => Ok(await _projects.DetailAsync(id)));
    }
}
