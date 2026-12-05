using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/goals")]
    public class GoalsApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly GoalService _goals;
        private readonly SavingsService _savings;
        private readonly DrawdownService _drawdowns;

        public GoalsApiController(ApplicationDbContext context, GoalService goals, SavingsService savings, DrawdownService drawdowns)
        {
            _context = context;
            _goals = goals;
            _savings = savings;
            _drawdowns = drawdowns;
        }

        /// <summary>
        /// Every goal with its progress, in the order planned saving
        /// reaches them (reached and cancelled ones last), each with its
        /// plan and pace dates.
        /// </summary>
        [HttpGet]
        public Task<List<GoalResponse>> List() => _savings.GoalsAsync(UserPreferences.Today);

        /// <summary>The website's suggestions for a new goal, with the icons a goal may use.</summary>
        [HttpGet("ideas")]
        public List<GoalIdea> Ideas() =>
            GoalFormViewModel.Ideas.Select(i => new GoalIdea(i.Icon, i.Example)).ToList();

        /// <summary>Common irregular costs to start a sinking fund from.</summary>
        [HttpGet("templates")]
        public IReadOnlyList<SinkingFundTemplate> Templates() => Savings.Templates;

        /// <summary>Puts the goals named first, in that order. Answers with every goal as it now stands.</summary>
        [HttpPut("order")]
        public async Task<IActionResult> Reorder(GoalOrderRequest request) =>
            await FromAsync(await _goals.ReorderAsync(request.Ids), async () => Ok(await _savings.GoalsAsync(UserPreferences.Today)));

        /// <summary>Pauses a goal: planned saving goes to the goals after it until it is resumed.</summary>
        [HttpPost("{id:int}/pause")]
        public async Task<IActionResult> Pause(int id)
        {
            var result = await _goals.PauseAsync(id, true);
            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        [HttpPost("{id:int}/resume")]
        public async Task<IActionResult> Resume(int id)
        {
            var result = await _goals.PauseAsync(id, false);
            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        /// <summary>The person checked a sinking fund's amount still fits; the yearly prompt goes for a year.</summary>
        [HttpPost("{id:int}/reviewed")]
        public async Task<IActionResult> Reviewed(int id)
        {
            var result = await _goals.MarkReviewedAsync(id, UserPreferences.Today);
            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        /// <summary>
        /// Sets up or changes the goal's payday saving transfer, a bill
        /// that waits to be confirmed each time (bills/{id}/pay) and is
        /// never posted on its own. Remove it as a bill.
        /// </summary>
        [HttpPut("{id:int}/payday")]
        public async Task<IActionResult> Payday(int id, PaydayTransferRequest request)
        {
            var (result, _) = await _goals.SetUpPaydayAsync(id, request);
            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        /// <summary>A goal and every contribution and withdrawal, newest first.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult<GoalDetailResponse>> Get(int id)
        {
            var detail = await DetailAsync(id);

            return detail == null ? NotFound() : detail;
        }

        [HttpPost]
        public async Task<IActionResult> Create(GoalRequest request)
        {
            var form = Form(request);

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _goals.SaveAsync(null, form);

            return await FromAsync(result, async () =>
                CreatedAtAction(nameof(Get), new { id = form.Id }, await DetailAsync(form.Id!.Value, result.Message)));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, GoalRequest request)
        {
            var form = Form(request);
            form.Id = id;

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _goals.SaveAsync(id, form);

            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        /// <summary>
        /// Refused while money moved between accounts for the goal: those
        /// entries go first, or the goal is marked cancelled instead.
        /// </summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _goals.DeleteAsync(id), NoContent);

        /// <summary>
        /// Puts money towards the goal or takes it back out, recording a
        /// transfer when another account is named. Answers with the goal
        /// as it now stands.
        /// </summary>
        [HttpPost("{id:int}/contributions")]
        public async Task<IActionResult> Contribute(int id, ContributionRequest request)
        {
            var form = new ContributionFormViewModel
            {
                Date = request.Date == default ? UserPreferences.Today : request.Date,
                Amount = Math.Abs(request.Amount),
                Withdraw = request.Withdraw || request.Amount < 0,
                OtherAccountId = request.OtherAccountId,
                Notes = request.Notes
            };

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _goals.ContributeAsync(id, form);

            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        /// <summary>Removes an entry, and the transfer it recorded if any.</summary>
        [HttpDelete("{id:int}/contributions/{contributionId:int}")]
        public async Task<IActionResult> RemoveContribution(int id, int contributionId)
        {
            var result = await _goals.RemoveContributionAsync(id, contributionId);

            return await FromAsync(result, async () => Ok(await DetailAsync(id, result.Message)));
        }

        // ---------- Mapping ----------

        private async Task<GoalDetailResponse?> DetailAsync(int id, string? message = null)
        {
            var goal = (await _savings.GoalsAsync(UserPreferences.Today)).FirstOrDefault(g => g.Id == id);

            if (goal == null)
                return null;

            var changes = await _context.GoalTargetChanges.AsNoTracking()
                .Where(c => c.GoalId == id)
                .OrderByDescending(c => c.ChangedOn)
                .ThenByDescending(c => c.Id)
                .Select(c => new GoalTargetChangeResponse(c.Id, c.ChangedOn, c.OldTarget, c.NewTarget, c.OldDate, c.NewDate))
                .ToListAsync();

            // Which withdrawals covered spending: their drawdown, for the link.
            var drawdowns = (await _context.Drawdowns.AsNoTracking()
                .Where(d => d.GoalId == id && d.GoalContributionId != null)
                .Select(d => new { Id = d.GoalContributionId!.Value, DrawdownId = (int?)d.Id })
                .ToListAsync())
                .Select(d => (d.Id, d.DrawdownId))
                .ToList();

            var contributions = await _context.GoalContributions.AsNoTracking()
                .Include(c => c.Transactions).ThenInclude(t => t.Account)
                .Include(c => c.Transactions).ThenInclude(t => t.ToAccount)
                .Where(c => c.GoalId == id)
                .OrderByDescending(c => c.Date)
                .ThenByDescending(c => c.Id)
                .ToListAsync();

            return new GoalDetailResponse(
                goal,
                contributions.Select(c =>
                {
                    var transfer = c.Transactions.FirstOrDefault();
                    return new GoalContributionResponse(
                        c.Id, c.Date, c.Amount, c.Notes, transfer?.Id, transfer?.Account?.Name, transfer?.ToAccount?.Name,
                        c.IsOpening, drawdowns.FirstOrDefault(d => d.Id == c.Id).DrawdownId);
                }).ToList(),
                message,
                changes,
                await _drawdowns.ForGoalAsync(id));
        }

        private static GoalFormViewModel Form(GoalRequest r) => new()
        {
            Name = r.Name ?? string.Empty,
            Description = r.Description,
            TargetAmount = r.TargetAmount,
            Currency = r.Currency,
            TargetDate = r.TargetDate,
            AccountId = r.AccountId,
            Status = r.Status,
            Icon = string.IsNullOrWhiteSpace(r.Icon) ? "piggy-bank" : r.Icon,
            Kind = r.Kind,
            DueDate = r.DueDate,
            CoverMonths = r.CoverMonths
        };
    }
}
