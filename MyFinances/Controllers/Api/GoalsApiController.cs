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

        public GoalsApiController(ApplicationDbContext context, GoalService goals)
        {
            _context = context;
            _goals = goals;
        }

        /// <summary>Every goal with its progress, active ones first, as the website lists them.</summary>
        [HttpGet]
        public async Task<List<GoalResponse>> List() =>
            (await _goals.ListAsync()).Select(Map).ToList();

        /// <summary>The website's suggestions for a new goal, with the icons a goal may use.</summary>
        [HttpGet("ideas")]
        public List<GoalIdea> Ideas() =>
            GoalFormViewModel.Ideas.Select(i => new GoalIdea(i.Icon, i.Example)).ToList();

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
            var progress = (await _goals.ListAsync()).FirstOrDefault(g => g.Goal.Id == id);

            if (progress == null)
                return null;

            var contributions = await _context.GoalContributions.AsNoTracking()
                .Include(c => c.Transactions).ThenInclude(t => t.Account)
                .Include(c => c.Transactions).ThenInclude(t => t.ToAccount)
                .Where(c => c.GoalId == id)
                .OrderByDescending(c => c.Date)
                .ThenByDescending(c => c.Id)
                .ToListAsync();

            return new GoalDetailResponse(
                Map(progress),
                contributions.Select(c =>
                {
                    var transfer = c.Transactions.FirstOrDefault();
                    return new GoalContributionResponse(
                        c.Id, c.Date, c.Amount, c.Notes, transfer?.Id, transfer?.Account?.Name, transfer?.ToAccount?.Name);
                }).ToList(),
                message);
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
            Icon = string.IsNullOrWhiteSpace(r.Icon) ? "piggy-bank" : r.Icon
        };

        private static GoalResponse Map(GoalProgress p)
        {
            var g = p.Goal;

            return new GoalResponse(
                g.Id, g.Name, g.Description, g.Icon, g.TargetAmount, g.Currency, g.TargetDate,
                g.AccountId, g.Account?.Name, g.Status, p.Saved, p.Remaining, p.Percent, p.MonthlyNeeded);
        }
    }
}
