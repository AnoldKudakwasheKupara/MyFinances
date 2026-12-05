using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Bills &amp; recurring payments for the app, through the same
    /// <see cref="BillService"/> the website's pages use.
    /// </summary>
    [Route(ApiRoutes.Root + "/bills")]
    public class BillsApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly BillService _bills;

        public BillsApiController(ApplicationDbContext context, BillService bills)
        {
            _context = context;
            _bills = bills;
        }

        /// <summary>Active bills first, soonest due first, as the website lists them.</summary>
        [HttpGet]
        public async Task<List<BillResponse>> List() =>
            (await _bills.ListAsync()).Select(Map).ToList();

        [HttpGet("{id:int}")]
        public async Task<ActionResult<BillDetailsResponse>> Get(int id)
        {
            var details = await DetailsAsync(id);

            return details == null ? NotFound() : details;
        }

        [HttpPost]
        public async Task<IActionResult> Create(BillRequest request)
        {
            var form = Form(request);

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _bills.SaveAsync(null, form);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This bill was not accepted.");

            return CreatedAtAction(nameof(Get), new { id = form.Id }, await DetailsAsync(form.Id!.Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, BillRequest request)
        {
            var form = Form(request);
            form.Id = id;

            if (!Valid(form))
                return ValidationProblem(ModelState);

            return await FromAsync(await _bills.SaveAsync(id, form), async () => Ok(await DetailsAsync(id)));
        }

        /// <summary>Refused once payments of it are in the ledger; pause it instead.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _bills.DeleteAsync(id), NoContent);

        /// <summary>Pays the current occurrence and moves the bill on to the next.</summary>
        [HttpPost("{id:int}/pay")]
        public async Task<IActionResult> Pay(int id, BillPaymentRequest request)
        {
            var form = new BillPaymentFormViewModel
            {
                PaidDate = request.PaidDate == default ? UserPreferences.Today : request.PaidDate,
                Amount = request.Amount,
                AccountId = request.AccountId,
                RecordExpense = request.RecordExpense,
                Notes = request.Notes
            };

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var moved = await MovedOnAsync(id, request.DueDate);

            if (moved != null)
                return moved;

            return await FromAsync(await _bills.PayAsync(id, form), async () => Ok(await DetailsAsync(id)));
        }

        /// <summary>Moves past the current occurrence without recording anything.</summary>
        [HttpPost("{id:int}/skip")]
        public async Task<IActionResult> Skip(int id, BillSkipRequest? request)
        {
            var moved = await MovedOnAsync(id, request?.DueDate);

            if (moved != null)
                return moved;

            return await FromAsync(await _bills.SkipAsync(id), async () => Ok(await DetailsAsync(id)));
        }

        /// <summary>Takes back the latest payment with its expense; that date is due again.</summary>
        [HttpPost("{id:int}/undo")]
        public async Task<IActionResult> Undo(int id) =>
            await FromAsync(await _bills.UndoLatestAsync(id), async () => Ok(await DetailsAsync(id)));

        // ---------- Helpers ----------

        /// <summary>
        /// A payment or skip queued on the phone for one due date must not
        /// land on the next if the bill moved on in the meantime.
        /// </summary>
        private async Task<IActionResult?> MovedOnAsync(int id, DateOnly? dueDate)
        {
            if (dueDate == null)
                return null;

            var bill = await _context.Bills.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);

            if (bill == null)
                return NotFound();

            return bill.NextDueDate == dueDate.Value
                ? null
                : Refused($"The {dueDate.Value:d MMM yyyy} bill was already paid or skipped. It is now due {bill.NextDueDate:d MMM yyyy}.");
        }

        private static BillFormViewModel Form(BillRequest r) => new()
        {
            Name = r.Name ?? string.Empty,
            Type = r.Type,
            Amount = r.Amount,
            Currency = r.Currency,
            CategoryId = r.CategoryId,
            AccountId = r.AccountId,
            Frequency = r.Frequency,
            NextDueDate = r.NextDueDate == default ? UserPreferences.Today : r.NextDueDate,
            ReminderDays = r.ReminderDays,
            IsActive = r.IsActive,
            Notes = r.Notes
        };

        private async Task<BillDetailsResponse?> DetailsAsync(int id)
        {
            var status = (await _bills.ListAsync()).FirstOrDefault(b => b.Bill.Id == id);

            if (status == null)
                return null;

            var payments = await _context.BillPayments.AsNoTracking()
                .Include(p => p.Transactions).ThenInclude(t => t.Account)
                .Where(p => p.BillId == id)
                .OrderByDescending(p => p.DueDate)
                .ToListAsync();

            return new BillDetailsResponse(
                Map(status),
                payments.Select(p =>
                {
                    var t = p.Transactions.FirstOrDefault();
                    return new BillPaymentResponse(p.Id, p.DueDate, p.PaidDate, p.Amount, p.Notes, t?.Id, t?.Account?.Name);
                }).ToList());
        }

        private static BillResponse Map(BillStatus s)
        {
            var b = s.Bill;

            return new BillResponse(
                b.Id, b.Name, b.Type, b.Amount, b.Currency, b.CategoryId ?? 0, b.Category?.Name ?? (b.GoalId != null ? "Saving" : null), b.Category?.Icon ?? (b.GoalId != null ? "piggy-bank" : null),
                b.AccountId, b.Account?.Name, b.Frequency, b.NextDueDate, b.ReminderDays, b.IsActive, b.Notes,
                s.State, s.DaysUntilDue, b.GoalId, b.Goal?.Name);
        }
    }
}
