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
    /// Assets &amp; liabilities: the net worth statement, and the things
    /// counted in it that are not accounts or debts. Each change does
    /// what the website's Holdings page does, with the same form and
    /// the same refusals.
    /// </summary>
    [Route(ApiRoutes.Root + "/holdings")]
    public class HoldingsApiController : ApiControllerBase
    {
        private static readonly (string Name, bool Liability)[] Groups =
        [
            (NetWorthService.AccountsGroup, false),
            (NetWorthService.OwedToMeGroup, false),
            (NetWorthService.AssetsGroup, false),
            (NetWorthService.IOweGroup, true),
            (NetWorthService.LiabilitiesGroup, true)
        ];

        private readonly ApplicationDbContext _context;
        private readonly NetWorthService _netWorth;
        private readonly ProjectService _projects;

        public HoldingsApiController(ApplicationDbContext context, NetWorthService netWorth, ProjectService projects)
        {
            _context = context;
            _netWorth = netWorth;
            _projects = projects;
        }

        /// <summary>The statement at the top of the website's page: today, in the reporting currency.</summary>
        [HttpGet("net-worth")]
        public async Task<NetWorthResponse> NetWorth()
        {
            var s = await _netWorth.StatementAsync();

            var groups = Groups
                .Select(g => (g, Lines: s.Lines.Where(l => l.Group == g.Name).ToList()))
                .Where(x => x.Lines.Count > 0)
                .Select(x => new NetWorthGroupResponse(x.g.Name, x.g.Liability, s.GroupTotal(x.g.Name), x.Lines.Select(Line).ToList()))
                .ToList();

            return new NetWorthResponse(
                s.AsOf, s.Currency, s.Assets, s.Liabilities, s.NetWorth,
                groups, s.Unconverted.Select(Line).ToList());
        }

        /// <summary>
        /// Net worth at the end of each of the last few months (12 unless
        /// asked), oldest first, each with what had no rate on its day.
        /// </summary>
        [HttpGet("net-worth/trend")]
        public async Task<NetWorthTrendResponse> Trend([FromQuery] int months = 12)
        {
            var ends = await _netWorth.MonthEndsAsync(months);
            var currency = ends.Count > 0 ? ends[^1].Statement.Currency : default;

            return new NetWorthTrendResponse(currency, ends
                .Select(e => new NetWorthMonthResponse(
                    e.Month, e.Statement.AsOf, e.Statement.Assets, e.Statement.Liabilities, e.Statement.NetWorth,
                    e.Statement.Unconverted.Select(Line).ToList()))
                .ToList());
        }

        /// <summary>Open ones first, then by kind and name, each with its latest value and, for an asset, its cost and gain or loss.</summary>
        [HttpGet]
        public async Task<List<HoldingResponse>> List()
        {
            var holdings = await _context.Holdings.AsNoTracking()
                .Include(h => h.Valuations)
                .OrderBy(h => h.IsClosed)
                .ThenBy(h => h.Kind)
                .ThenBy(h => h.Name)
                .ToListAsync();

            var costs = await _projects.CostsAsync();

            return holdings.Select(h => Map(h, costs.GetValueOrDefault(h.Id))).ToList();
        }

        [HttpGet("{id:int}")]
        public async Task<ActionResult<HoldingDetailResponse>> Get(int id)
        {
            var holding = await _context.Holdings.AsNoTracking()
                .Include(h => h.Valuations)
                .FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            var costs = await _projects.CostsAsync();

            return Detail(holding, costs.GetValueOrDefault(id), await _projects.ForHoldingAsync(id));
        }

        /// <summary>A new asset or liability with its first valuation.</summary>
        [HttpPost]
        public async Task<IActionResult> Create(HoldingRequest request)
        {
            var form = Form(request);

            if (form.Value == null)
                ModelState.AddModelError(nameof(form.Value), "Enter what it is worth today.");

            if (!Valid(form) || !ModelState.IsValid)
                return ValidationProblem(ModelState);

            var holding = new Holding();
            Copy(form, holding);
            holding.IsClosed = false;
            holding.AmountPutIn = request.Kind == HoldingKind.Asset && request.AmountPutIn is > 0 ? Money.Round(request.AmountPutIn.Value) : null;
            holding.Valuations.Add(new HoldingValuation { Date = form.ValuedOn, Value = Money.Round(form.Value!.Value), Notes = "First valuation" });

            _context.Holdings.Add(holding);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(Get), new { id = holding.Id }, (await Get(holding.Id)).Value);
        }

        /// <summary>Changes its details; the value changes through a valuation.</summary>
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, HoldingRequest request)
        {
            var form = Form(request);
            form.Id = id;
            form.Value = null;

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            Copy(form, holding);

            // Empty keeps the amount put in (older apps send none); 0 takes it away.
            if (request.AmountPutIn != null)
                holding.AmountPutIn = request.AmountPutIn > 0 ? Money.Round(request.AmountPutIn.Value) : null;

            // A liability has nothing put in.
            if (holding.Kind != HoldingKind.Asset)
                holding.AmountPutIn = null;

            await _context.SaveChangesAsync();

            return Ok((await Get(id)).Value);
        }

        /// <summary>Sold or settled (kept for history, out of net worth), or back in.</summary>
        [HttpPost("{id:int}/close")]
        public async Task<IActionResult> Close(int id, [FromQuery] bool closed = true)
        {
            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            holding.IsClosed = closed;
            await _context.SaveChangesAsync();

            return Ok((await Get(id)).Value);
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            _context.Holdings.Remove(holding);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        // ---------- Valuations ----------

        /// <summary>What it is worth on a day: the website's "Update the value".</summary>
        [HttpPost("{id:int}/valuations")]
        public async Task<IActionResult> Revalue(int id, ValuationRequest request)
        {
            var form = new ValuationFormViewModel
            {
                Date = request.Date == default ? UserPreferences.Today : request.Date,
                Value = request.Value,
                Notes = request.Notes
            };

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var holding = await _context.Holdings.FirstOrDefaultAsync(h => h.Id == id);

            if (holding == null)
                return NotFound();

            _context.HoldingValuations.Add(new HoldingValuation
            {
                HoldingId = id,
                Date = form.Date,
                Value = Money.Round(form.Value),
                Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim()
            });

            holding.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return Ok((await Get(id)).Value);
        }

        /// <summary>The last valuation stays: delete the holding instead.</summary>
        [HttpDelete("{id:int}/valuations/{valuationId:int}")]
        public async Task<IActionResult> RemoveValuation(int id, int valuationId)
        {
            var valuations = await _context.HoldingValuations.Where(v => v.HoldingId == id).ToListAsync();
            var valuation = valuations.FirstOrDefault(v => v.Id == valuationId);

            if (valuation == null)
                return NotFound();

            if (valuations.Count == 1)
                return Refused("Keep at least one valuation, or delete the item.");

            _context.HoldingValuations.Remove(valuation);
            await _context.SaveChangesAsync();

            return Ok((await Get(id)).Value);
        }

        // ---------- Mapping ----------

        private static HoldingFormViewModel Form(HoldingRequest r) => new()
        {
            Kind = r.Kind,
            Name = r.Name ?? string.Empty,
            Category = r.Category,
            Currency = r.Currency,
            AcquiredOn = r.AcquiredOn,
            Value = r.Value,
            ValuedOn = r.ValuedOn ?? UserPreferences.Today,
            IsClosed = r.IsClosed,
            Notes = r.Notes
        };

        /// <summary>As the website's form saves it.</summary>
        private static void Copy(HoldingFormViewModel form, Holding holding)
        {
            holding.Kind = form.Kind;
            holding.Name = form.Name.Trim();
            holding.Category = form.Category;
            holding.Currency = form.Currency;
            holding.AcquiredOn = form.AcquiredOn;
            holding.IsClosed = form.IsClosed;
            holding.Notes = string.IsNullOrWhiteSpace(form.Notes) ? null : form.Notes.Trim();
        }

        private static List<HoldingValuation> Newest(Holding h) =>
            h.Valuations.OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).ToList();

        private static HoldingResponse Map(Holding h, HoldingCost? cost)
        {
            var latest = Newest(h).FirstOrDefault();

            return new HoldingResponse(
                h.Id, h.Kind, h.Name, h.Category, h.Currency, h.AcquiredOn, h.Notes, h.IsClosed,
                latest?.Value, latest?.Date, h.AmountPutIn,
                ProjectService.Gain(h, cost, latest?.Value));
        }

        private static HoldingDetailResponse Detail(Holding h, HoldingCost? cost, List<ProjectResponse> projects)
        {
            var valuations = Newest(h);
            var latest = valuations.FirstOrDefault();
            var first = valuations.LastOrDefault();

            decimal? change = null;
            decimal? percent = null;

            if (first != null && latest != null && first != latest)
            {
                change = latest.Value - first.Value;
                percent = first.Value == 0 ? null : Math.Round(change.Value / first.Value * 100, 1);
            }

            return new HoldingDetailResponse(
                Map(h, cost),
                valuations.Select(v => new ValuationResponse(v.Id, v.Date, v.Value, v.Notes)).ToList(),
                first?.Date,
                change,
                percent,
                projects);
        }

        /// <summary>"/Accounts/Details/5" from the statement as ("account", 5).</summary>
        private static NetWorthLineResponse Line(NetWorthLine l)
        {
            string? source = null;
            int? sourceId = null;

            var parts = l.Url?.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (parts is { Length: 3 } && int.TryParse(parts[2], out var id))
            {
                source = parts[0] switch
                {
                    "Accounts" => "account",
                    "Debts" => "debt",
                    "Holdings" => "holding",
                    _ => null
                };

                sourceId = source == null ? null : id;
            }

            return new NetWorthLineResponse(l.Group, l.Name, l.Currency, l.Original, l.Converted, l.IsLiability, source, sourceId);
        }
    }
}
