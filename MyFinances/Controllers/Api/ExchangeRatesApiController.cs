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
    /// The user's hand-entered rates, as on the website's Exchange rates
    /// page. Saving one fills in transactions that had no rate on their
    /// date; it never rewrites a conversion already made.
    /// </summary>
    [Route(ApiRoutes.Root + "/exchange-rates")]
    public class ExchangeRatesApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly CurrencyService _currency;
        private readonly BalanceService _balances;
        private readonly UserPreferences _preferences;

        public ExchangeRatesApiController(
            ApplicationDbContext context,
            CurrencyService currency,
            BalanceService balances,
            UserPreferences preferences)
        {
            _context = context;
            _currency = currency;
            _balances = balances;
            _preferences = preferences;
        }

        /// <summary>Newest first, with the website's warnings.</summary>
        [HttpGet]
        public async Task<ExchangeRatesResponse> List()
        {
            var settings = await _preferences.GetAsync();
            var rates = await _currency.LoadAsync();

            var missing = (await _balances.BalancesAsync(includeArchived: false))
                .Select(b => b.Currency)
                .Distinct()
                .Where(c => rates.Find(c, settings.ReportingCurrency, UserPreferences.Today) == null)
                .ToList();

            var rows = await _context.ExchangeRates
                .AsNoTracking()
                .OrderByDescending(r => r.EffectiveDate)
                .ThenBy(r => r.FromCurrency)
                .ThenBy(r => r.ToCurrency)
                .ToListAsync();

            return new ExchangeRatesResponse(
                settings.ReportingCurrency,
                rows.Select(Map).ToList(),
                await _currency.UnconvertedCountAsync(settings.ReportingCurrency),
                missing);
        }

        [HttpGet("{id:int}")]
        public async Task<ActionResult<ExchangeRateResponse>> Get(int id)
        {
            var rate = await _context.ExchangeRates.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);

            return rate == null ? NotFound() : Map(rate);
        }

        /// <summary>
        /// Records a rate. One for the same pair and day is replaced, as
        /// the website does, and answers 200 rather than 201.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Create(ExchangeRateRequest request)
        {
            var form = Form(request);

            if (!Check(form))
                return ValidationProblem(ModelState);

            var rate = await _context.ExchangeRates.FirstOrDefaultAsync(r =>
                r.FromCurrency == form.FromCurrency &&
                r.ToCurrency == form.ToCurrency &&
                r.EffectiveDate == form.EffectiveDate);

            var replaced = rate != null;

            if (rate != null)
            {
                rate.Rate = form.Rate;
            }
            else
            {
                rate = new ExchangeRate
                {
                    FromCurrency = form.FromCurrency,
                    ToCurrency = form.ToCurrency,
                    Rate = form.Rate,
                    EffectiveDate = form.EffectiveDate
                };

                _context.ExchangeRates.Add(rate);
            }

            await _context.SaveChangesAsync();

            var saved = await SavedAsync(rate, form);

            return replaced ? Ok(saved) : CreatedAtAction(nameof(Get), new { id = rate.Id }, saved);
        }

        /// <summary>
        /// Changes a rate. Like adding one, it converts transactions that
        /// had no rate, and leaves conversions already made alone.
        /// </summary>
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, ExchangeRateRequest request)
        {
            var form = Form(request);

            if (!Check(form))
                return ValidationProblem(ModelState);

            var rate = await _context.ExchangeRates.FirstOrDefaultAsync(r => r.Id == id);

            if (rate == null)
                return NotFound();

            var clash = await _context.ExchangeRates.AnyAsync(r =>
                r.Id != id &&
                r.FromCurrency == form.FromCurrency &&
                r.ToCurrency == form.ToCurrency &&
                r.EffectiveDate == form.EffectiveDate);

            if (clash)
            {
                return Refused(
                    $"There is already a {form.FromCurrency} → {form.ToCurrency} rate from {form.EffectiveDate:d MMM yyyy}. Change that one instead.");
            }

            rate.FromCurrency = form.FromCurrency;
            rate.ToCurrency = form.ToCurrency;
            rate.Rate = form.Rate;
            rate.EffectiveDate = form.EffectiveDate;

            await _context.SaveChangesAsync();

            return Ok(await SavedAsync(rate, form));
        }

        /// <summary>Transactions already converted with it keep their conversion.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var rate = await _context.ExchangeRates.FirstOrDefaultAsync(r => r.Id == id);

            if (rate == null)
                return NotFound();

            _context.ExchangeRates.Remove(rate);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        private async Task<ExchangeRateSavedResponse> SavedAsync(ExchangeRate rate, ExchangeRateFormViewModel form)
        {
            var settings = await _preferences.GetAsync();
            var filled = await _currency.RefreshSnapshotsAsync(settings.ReportingCurrency, onlyMissing: true);

            var message =
                $"1 {form.FromCurrency} = {form.Rate:0.########} {form.ToCurrency} from {form.EffectiveDate:d MMM yyyy} was saved." +
                (filled > 0 ? $" {filled} transaction(s) that had no rate are now converted." : string.Empty);

            return new ExchangeRateSavedResponse(Map(rate), filled, message);
        }

        private static ExchangeRateFormViewModel Form(ExchangeRateRequest r) => new()
        {
            FromCurrency = r.FromCurrency,
            ToCurrency = r.ToCurrency,
            Rate = r.Rate,
            EffectiveDate = r.EffectiveDate == default ? UserPreferences.Today : r.EffectiveDate
        };

        private bool Check(ExchangeRateFormViewModel form)
        {
            if (form.FromCurrency == form.ToCurrency)
                ModelState.AddModelError(nameof(form.ToCurrency), "Pick two different currencies.");

            return Valid(form) && ModelState.IsValid;
        }

        private static ExchangeRateResponse Map(ExchangeRate r) =>
            new(r.Id, r.FromCurrency, r.ToCurrency, r.Rate,
                r.Rate == 0 ? 0 : Math.Round(1m / r.Rate, 6), r.EffectiveDate);
    }
}
