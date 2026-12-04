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
    /// Debts &amp; loans for the app, through the same
    /// <see cref="DebtService"/> the website's pages use.
    /// </summary>
    [Route(ApiRoutes.Root + "/debts")]
    public class DebtsApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly DebtService _debts;
        private readonly CurrencyService _currency;
        private readonly UserPreferences _preferences;

        public DebtsApiController(
            ApplicationDbContext context,
            DebtService debts,
            CurrencyService currency,
            UserPreferences preferences)
        {
            _context = context;
            _debts = debts;
            _currency = currency;
            _preferences = preferences;
        }

        /// <summary>Money I owe and money owed to me, with what is outstanding on each side.</summary>
        [HttpGet]
        public async Task<DebtsResponse> List()
        {
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();
            var all = await _debts.ListAsync();

            var iOwe = new ConvertedTotal { Currency = settings.ReportingCurrency };
            var owed = new ConvertedTotal { Currency = settings.ReportingCurrency };

            foreach (var s in all.Where(s => s.Debt.Status == DebtStatus.Active))
            {
                var total = s.Debt.Direction == DebtDirection.IOwe ? iOwe : owed;
                total.Add(s.Outstanding, s.Debt.Currency, rates, UserPreferences.Today);
            }

            return new DebtsResponse(
                all.Where(s => s.Debt.Direction == DebtDirection.IOwe).Select(Map).ToList(),
                all.Where(s => s.Debt.Direction == DebtDirection.OwedToMe).Select(Map).ToList(),
                Total(iOwe),
                Total(owed),
                all.Count(s => s.IsOverdue));
        }

        /// <summary>One debt with its payments and the money that moved when it began.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult<DebtDetailsResponse>> Get(int id)
        {
            var details = await DetailsAsync(id);

            return details == null ? NotFound() : details;
        }

        [HttpPost]
        public async Task<IActionResult> Create(DebtRequest request)
        {
            var form = Form(request);

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _debts.CreateAsync(form);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This debt was not accepted.");

            return CreatedAtAction(nameof(Get), new { id = form.Id }, await DetailsAsync(form.Id!.Value));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, DebtRequest request)
        {
            var form = Form(request);
            form.Id = id;
            form.DisbursementAccountId = null;

            if (!Valid(form))
                return ValidationProblem(ModelState);

            return await FromAsync(await _debts.UpdateAsync(id, form), async () => Ok(await DetailsAsync(id)));
        }

        /// <summary>Deletes the debt, its payments and every ledger entry they made.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _debts.DeleteAsync(id), NoContent);

        /// <summary>Records a repayment; answers with the debt as it now stands.</summary>
        [HttpPost("{id:int}/payments")]
        public async Task<IActionResult> Pay(int id, DebtPaymentRequest request)
        {
            var form = new DebtPaymentFormViewModel
            {
                Date = request.Date == default ? UserPreferences.Today : request.Date,
                Principal = request.Principal,
                Interest = request.Interest,
                AccountId = request.AccountId,
                Notes = request.Notes
            };

            if (!Valid(form))
                return ValidationProblem(ModelState);

            return await FromAsync(await _debts.PayAsync(id, form), async () => Ok(await DetailsAsync(id)));
        }

        /// <summary>Takes back a payment with any ledger entries it made.</summary>
        [HttpDelete("{id:int}/payments/{paymentId:int}")]
        public async Task<IActionResult> RemovePayment(int id, int paymentId) =>
            await FromAsync(await _debts.RemovePaymentAsync(id, paymentId), async () => Ok(await DetailsAsync(id)));

        // ---------- Mapping ----------

        private static DebtFormViewModel Form(DebtRequest r) => new()
        {
            Direction = r.Direction,
            Description = r.Description ?? string.Empty,
            Counterparty = r.Counterparty ?? string.Empty,
            Type = r.Type,
            OriginalAmount = r.OriginalAmount,
            Currency = r.Currency,
            StartDate = r.StartDate == default ? UserPreferences.Today : r.StartDate,
            DueDate = r.DueDate,
            InterestRate = r.InterestRate,
            RepaymentFrequency = r.RepaymentFrequency,
            RepaymentAmount = r.RepaymentAmount,
            Notes = r.Notes,
            Status = r.Status,
            DisbursementAccountId = r.DisbursementAccountId
        };

        private async Task<DebtDetailsResponse?> DetailsAsync(int id)
        {
            var standing = await _debts.StandingAsync(id);

            if (standing == null)
                return null;

            var payments = await _context.DebtPayments.AsNoTracking()
                .Include(p => p.Account)
                .Where(p => p.DebtId == id)
                .OrderByDescending(p => p.Date)
                .ThenByDescending(p => p.Id)
                .ToListAsync();

            var opening = await _context.Transactions.AsNoTracking()
                .Include(t => t.Account)
                .Where(t => t.DebtId == id)
                .ToListAsync();

            return new DebtDetailsResponse(
                Map(standing),
                payments.Select(p => new DebtPaymentResponse(
                    p.Id, p.Date, p.Principal, p.Interest, p.Total, p.AccountId, p.Account?.Name, p.Notes)).ToList(),
                opening.Select(t => new DebtOpeningResponse(
                    t.Id, t.Date, t.Description, t.Amount, t.Currency, t.Account?.Name)).ToList(),
                Math.Min(standing.Debt.RepaymentAmount ?? 0, standing.Outstanding));
        }

        private static DebtTotalResponse Total(ConvertedTotal t) =>
            new(t.Currency, t.Amount, t.Unconverted.Select(u => new MoneyAmount(u.Key, u.Value)).ToList());

        private static DebtResponse Map(DebtStanding s)
        {
            var d = s.Debt;

            return new DebtResponse(
                d.Id, d.Direction, d.Description, d.Counterparty, d.Type, d.OriginalAmount, d.Currency,
                d.StartDate, d.DueDate, d.InterestRate, d.RepaymentFrequency, d.RepaymentAmount, d.Notes,
                d.Status, s.PrincipalPaid, s.InterestPaid, s.Outstanding, s.Percent, s.IsOverdue,
                d.CounterpartyId);
        }
    }
}
