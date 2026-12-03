using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/budgets")]
    public class BudgetsApiController : ApiControllerBase
    {
        /// <summary>As many periods as the website's budget page shows.</summary>
        private const int HistoryPeriods = 12;

        private readonly ApplicationDbContext _context;
        private readonly BudgetService _budgets;
        private readonly UserPreferences _preferences;

        public BudgetsApiController(ApplicationDbContext context, BudgetService budgets, UserPreferences preferences)
        {
            _context = context;
            _budgets = budgets;
            _preferences = preferences;
        }

        /// <summary>
        /// The budgets running in a month (yyyy-MM, this month when left
        /// out), each with that period's spending. With includeEnded,
        /// budgets that had ended or not yet started come too.
        /// </summary>
        [HttpGet]
        public async Task<BudgetListResponse> List([FromQuery] string? month = null, [FromQuery] bool includeEnded = false)
        {
            var day = DateOnly.TryParseExact(month, "yyyy-MM", out var parsed)
                ? parsed
                : Periods.MonthStart(UserPreferences.Today);

            var settings = await _preferences.GetAsync();
            var statuses = await _budgets.StatusAsync(day, includeEnded);

            return new BudgetListResponse(
                day,
                settings.BudgetWarningPercent,
                settings.BudgetLimitPercent,
                await _context.Budgets.AnyAsync(),
                statuses.Select(s => new BudgetStatusResponse(Map(s.Budget), Map(s), Periods.BudgetRuns(s.Budget, s.Window))).ToList());
        }

        /// <summary>A budget and its last twelve periods, newest first.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult<BudgetDetailResponse>> Get(int id)
        {
            var budget = await _context.Budgets.AsNoTracking().Include(b => b.Category).FirstOrDefaultAsync(b => b.Id == id);

            if (budget == null)
                return NotFound();

            var history = await _budgets.HistoryAsync(budget, HistoryPeriods);

            return new BudgetDetailResponse(Map(budget), history.Select(Map).ToList());
        }

        [HttpPost]
        public async Task<IActionResult> Create(BudgetRequest request)
        {
            var form = Form(request);

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _budgets.SaveAsync(null, form);

            return await FromAsync(result, async () =>
                CreatedAtAction(nameof(Get), new { id = form.Id }, (await Get(form.Id!.Value)).Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, BudgetRequest request)
        {
            var form = Form(request);
            form.Id = id;

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _budgets.SaveAsync(id, form);

            return await FromAsync(result, async () => Ok((await Get(id)).Value));
        }

        /// <summary>Removes the budget only; the spending it watched stays as it is.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _budgets.DeleteAsync(id), NoContent);

        private static BudgetFormViewModel Form(BudgetRequest r) => new()
        {
            Name = r.Name,
            CategoryId = r.CategoryId,
            Period = r.Period,
            Amount = r.Amount,
            Currency = r.Currency,
            StartDate = r.StartDate == default ? Periods.MonthStart(UserPreferences.Today) : r.StartDate,
            EndDate = r.EndDate,
            Notes = r.Notes
        };

        private static BudgetResponse Map(Budget b) => new(
            b.Id, b.Name, b.CategoryId, b.Category?.Name, b.Category?.Icon, b.Period, b.Amount,
            b.Currency, b.StartDate, b.EndDate, b.Notes);

        private static BudgetPeriodResponse Map(BudgetStatus s) => new(
            s.Window.Start, s.Window.End, s.Spent, s.Remaining, s.Percent, s.State, s.Unconverted);
    }
}
