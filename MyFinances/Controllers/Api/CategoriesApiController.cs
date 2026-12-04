using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/categories")]
    public class CategoriesApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly CategoryService _categories;

        public CategoriesApiController(ApplicationDbContext context, CategoryService categories)
        {
            _context = context;
            _categories = categories;
        }

        /// <summary>Every category, inactive ones too so old entries still show theirs.</summary>
        [HttpGet]
        public async Task<List<CategoryResponse>> List() =>
            (await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.Kind)
                .ThenBy(c => c.Name)
                .ToListAsync())
                .Select(c => new CategoryResponse(c.Id, c.Name, c.Kind, c.Icon, c.IsActive, CategoryGroups.Of(c.Kind, c.Group, c.Name), c.IsHabit, c.MonthlyLimit))
                .ToList();

        /// <summary>The website's Categories page: each with how many transactions use it.</summary>
        [HttpGet("manage")]
        public async Task<List<CategoryRowResponse>> Manage() =>
            (await _categories.ListAsync())
                .Select(r => new CategoryRowResponse(
                    r.Category.Id, r.Category.Name, r.Category.Kind, r.Category.Icon, r.Category.IsActive, r.TransactionCount,
                    r.Group, r.GroupChosen, r.Category.IsHabit, r.Category.MonthlyLimit))
                .ToList();

        /// <summary>The one-time check: the groups guessed from names become the chosen ones.</summary>
        [HttpPost("groups/confirm")]
        public async Task<IActionResult> ConfirmGroups() =>
            From(await _categories.ConfirmGroupsAsync(), NoContent);

        /// <summary>The icon names a category may use, in the website's order.</summary>
        [HttpGet("icons")]
        public IReadOnlyList<string> Icons() => CategoriesViewModel.Icons;

        [HttpGet("{id:int}")]
        public async Task<ActionResult<CategoryResponse>> Get(int id)
        {
            var c = await _context.Categories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            return c == null ? NotFound() : new CategoryResponse(c.Id, c.Name, c.Kind, c.Icon, c.IsActive, CategoryGroups.Of(c.Kind, c.Group, c.Name), c.IsHabit, c.MonthlyLimit);
        }

        [HttpPost]
        public async Task<IActionResult> Create(CategoryRequest request)
        {
            var form = Form(request, null);

            if (!Check(form))
                return ValidationProblem(ModelState);

            var result = await _categories.SaveAsync(null, form);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This category was not saved.");

            var name = form.Name.Trim().ToLower();
            var saved = await _context.Categories.AsNoTracking()
                .FirstAsync(c => c.Kind == form.Kind && c.Name.ToLower() == name);

            return CreatedAtAction(nameof(Get), new { id = saved.Id }, (await Get(saved.Id)).Value);
        }

        /// <summary>A category in use keeps its kind, as on the website.</summary>
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, CategoryRequest request)
        {
            var form = Form(request, id);

            if (!Check(form))
                return ValidationProblem(ModelState);

            return await FromAsync(await _categories.SaveAsync(id, form), async () => Ok((await Get(id)).Value));
        }

        /// <summary>Deactivated: past transactions keep it, new ones cannot pick it.</summary>
        [HttpPost("{id:int}/active")]
        public async Task<IActionResult> Active(int id, [FromQuery] bool active = true) =>
            await FromAsync(await _categories.SetActiveAsync(id, active), async () => Ok((await Get(id)).Value));

        /// <summary>Refused while transactions, budgets or bills use it; deactivate it instead.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _categories.DeleteAsync(id), NoContent);

        private static CategoryFormViewModel Form(CategoryRequest r, int? id) => new()
        {
            Id = id,
            Name = r.Name ?? string.Empty,
            Kind = r.Kind,
            Icon = string.IsNullOrWhiteSpace(r.Icon) ? null : r.Icon.Trim(),
            Group = r.Group,
            IsHabit = r.IsHabit ?? false,
            MonthlyLimit = r.MonthlyLimit,
            HabitGiven = r.IsHabit != null
        };

        /// <summary>The form's own rules, and an icon from the website's list.</summary>
        private bool Check(CategoryFormViewModel form)
        {
            if (form.Icon != null && !CategoriesViewModel.Icons.Contains(form.Icon))
                ModelState.AddModelError(nameof(form.Icon), "Pick an icon from the list.");

            return Valid(form) && ModelState.IsValid;
        }
    }
}
