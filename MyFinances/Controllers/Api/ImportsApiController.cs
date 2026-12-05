using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;
using MyFinances.Services.Importing;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Imports: a CSV or .xlsx file, or pasted bank and mobile-money text.
    /// Rows wait in review and nothing reaches the ledger until posted.
    /// </summary>
    [Route(ApiRoutes.Root + "/imports")]
    public class ImportsApiController : ApiControllerBase
    {
        /// <summary>The largest file taken: 5 MB.</summary>
        public const long MaxBytes = 5 * 1024 * 1024;

        private readonly ImportService _imports;

        public ImportsApiController(ImportService imports)
        {
            _imports = imports;
        }

        [HttpGet]
        public Task<List<ImportBatchResponse>> List() => _imports.ListAsync();

        [HttpGet("{id:int}")]
        public async Task<ActionResult<ImportDetailsResponse>> Get(int id) =>
            await _imports.GetAsync(id) is { } d ? d : NotFound();

        /// <summary>A CSV or .xlsx file: one import per sheet with something in it, columns guessed.</summary>
        [HttpPost("upload")]
        [RequestSizeLimit(MaxBytes + 1024 * 1024)]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> Upload(IFormFile file, [FromForm] int? accountId)
        {
            if (file == null || file.Length == 0)
                return Refused("Pick a .csv or .xlsx file.");

            if (file.Length > MaxBytes)
                return Refused("The file is larger than 5 MB. Split it, or save it as .csv.");

            await using var stream = file.OpenReadStream();
            var (result, ids) = await _imports.UploadAsync(stream, Path.GetFileName(file.FileName), accountId, null);

            return await FromAsync(result, async () =>
                Ok((await _imports.ListAsync()).Where(b => ids.Contains(b.Id)).OrderBy(b => b.Id).ToList()));
        }

        /// <summary>Pasted statement text, read line by line into a review queue.</summary>
        [HttpPost("paste")]
        public async Task<IActionResult> Paste(ImportPasteRequest request)
        {
            var (result, id) = await _imports.PasteAsync(request, UserPreferences.Today);

            return await FromAsync(result, async () => Ok(await _imports.GetAsync(id!.Value)));
        }

        /// <summary>Reads the waiting rows again with another column mapping.</summary>
        [HttpPut("{id:int}/mapping")]
        public async Task<IActionResult> Map(int id, ImportMapping mapping) =>
            await FromAsync(await _imports.MapAsync(id, mapping), async () => Ok(await _imports.GetAsync(id)));

        /// <summary>A correction in review; with Learn, remembered as a rule. Answers with the whole import.</summary>
        [HttpPut("{id:int}/rows/{rowId:int}")]
        public async Task<IActionResult> EditRow(int id, int rowId, ImportRowRequest request) =>
            await FromAsync(await _imports.EditRowAsync(id, rowId, request), async () => Ok(await _imports.GetAsync(id)));

        /// <summary>Posts the rows named, or every waiting row with nothing to fix.</summary>
        [HttpPost("{id:int}/post")]
        public async Task<IActionResult> Post(int id, ImportPostRequest request) =>
            await _imports.PostAsync(id, request) is { } posted ? Ok(posted) : NotFound();

        /// <summary>A balances sheet: "Use these as my starting balances".</summary>
        [HttpPost("{id:int}/balances")]
        public async Task<IActionResult> Balances(int id, ImportBalancesRequest request) =>
            await FromAsync(await _imports.UseAsBalancesAsync(id, request.AsOf, UserPreferences.Today), async () => Ok(await _imports.GetAsync(id)));

        /// <summary>Discards the import; entries already posted stay.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Discard(int id) => From(await _imports.DiscardAsync(id), NoContent);
    }

    /// <summary>"When the description contains X, set the payer or payee and the category."</summary>
    [Route(ApiRoutes.Root + "/rules")]
    public class MatchRulesApiController : ApiControllerBase
    {
        private readonly MatchRuleService _rules;

        public MatchRulesApiController(MatchRuleService rules)
        {
            _rules = rules;
        }

        [HttpGet]
        public Task<List<MatchRuleResponse>> List() => _rules.ListAsync();

        [HttpPost]
        public async Task<IActionResult> Create(MatchRuleRequest request)
        {
            var (result, id) = await _rules.SaveAsync(null, request);

            return await FromAsync(result, async () => StatusCode(StatusCodes.Status201Created, (await _rules.ListAsync()).First(r => r.Id == id)));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, MatchRuleRequest request) =>
            await FromAsync((await _rules.SaveAsync(id, request)).Result, async () => Ok((await _rules.ListAsync()).First(r => r.Id == id)));

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) => From(await _rules.DeleteAsync(id), NoContent);
    }
}
