using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/transactions")]
    public class TransactionsApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;
        private readonly TransactionSearch _search;
        private readonly ReceiptStorage _receipts;
        private readonly CurrentUser _currentUser;

        public TransactionsApiController(
            ApplicationDbContext context,
            LedgerService ledger,
            TransactionSearch search,
            ReceiptStorage receipts,
            CurrentUser currentUser)
        {
            _context = context;
            _ledger = ledger;
            _search = search;
            _receipts = receipts;
            _currentUser = currentUser;
        }

        /// <summary>The ledger, searched and sorted as on the website, 25 to a page.</summary>
        [HttpGet]
        public async Task<PageResponse<TransactionResponse>> List([FromQuery] TransactionQuery query)
        {
            var page = await _search.PageAsync(new TransactionFilter
            {
                Q = query.Q,
                From = query.From,
                To = query.To,
                AccountId = query.AccountId,
                CategoryId = query.CategoryId,
                CounterpartyId = query.CounterpartyId,
                SpenderId = query.SpenderId,
                ProjectId = query.ProjectId,
                Type = query.Type,
                Sort = query.Sort,
                Asc = query.Asc,
                Page = Math.Max(1, query.Page)
            });

            return new PageResponse<TransactionResponse>(
                page.Items.Select(Map).ToList(), page.Page, page.PageSize, page.TotalCount);
        }

        [HttpGet("{id:int}")]
        public async Task<ActionResult<TransactionResponse>> Get(int id)
        {
            var t = await LoadAsync(id);

            return t == null ? NotFound() : Map(t);
        }

        /// <summary>
        /// Records an income, expense or transfer. Sent again with the
        /// same ClientId, it answers 200 with the first one's record
        /// instead of 201 and a second entry.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Create(TransactionRequest request)
        {
            if (!Valid(Form(request)))
                return ValidationProblem(ModelState);

            var result = await _ledger.CreateAsync(Input(request));

            if (!result.Succeeded)
                return Refused(result.Error!);

            var saved = Map((await LoadAsync(result.Transaction!.Id))!);

            return result.Repeated
                ? Ok(saved)
                : CreatedAtAction(nameof(Get), new { id = saved.Id }, saved);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, TransactionRequest request)
        {
            if (!Valid(Form(request)))
                return ValidationProblem(ModelState);

            var result = await _ledger.UpdateAsync(id, Input(request));

            return await FromAsync(result, async () => Ok(Map((await LoadAsync(id))!)));
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _ledger.DeleteAsync(id), NoContent);

        // ---------- History and undo ----------

        /// <summary>Who changed what and when, newest first, and whether the last save can still be undone.</summary>
        [HttpGet("{id:int}/history")]
        public async Task<ActionResult<TransactionHistoryResponse>> History(int id, [FromServices] HistoryService history) =>
            await history.GetAsync(id) is { } h ? h : NotFound();

        /// <summary>
        /// Takes back the last save for a short time: a new entry is
        /// removed, an edit is put back. Rows from bills, debts and goals
        /// are undone there.
        /// </summary>
        [HttpPost("{id:int}/undo")]
        public async Task<IActionResult> Undo(int id, [FromServices] HistoryService history)
        {
            var (result, deleted) = await history.UndoAsync(id);

            return From(result, () => Ok(new UndoResponse(result.Message!, deleted, id)));
        }

        // ---------- Receipts ----------

        /// <summary>The receipt file, only ever through the person's own records.</summary>
        [HttpGet("{id:int}/receipt")]
        [Produces("application/octet-stream")]
        public async Task<IActionResult> Receipt(int id)
        {
            var t = await _context.Transactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (t?.ReceiptPath == null)
                return NotFound();

            var stream = _receipts.Open(_currentUser.RequiredUserId, t.ReceiptPath);

            return stream == null
                ? NotFound()
                : File(stream, t.ReceiptContentType ?? "application/octet-stream", t.ReceiptFileName ?? t.ReceiptPath);
        }

        /// <summary>
        /// Adds or replaces the receipt: a PDF, JPG, PNG or WebP under
        /// 5 MB sent as the form field "file". Separate from the entry
        /// itself so the app can record offline first and send the
        /// photo when there is signal.
        /// </summary>
        [HttpPut("{id:int}/receipt")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(ReceiptStorage.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> AttachReceipt(int id, IFormFile file)
        {
            var t = await _context.Transactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (t == null)
                return NotFound();

            var result = await _ledger.UpdateAsync(id, Input(t), file);

            return await FromAsync(result, async () => Ok(Map((await LoadAsync(id))!)));
        }

        [HttpDelete("{id:int}/receipt")]
        public async Task<IActionResult> RemoveReceipt(int id)
        {
            var t = await _context.Transactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (t == null)
                return NotFound();

            var result = await _ledger.UpdateAsync(id, Input(t), removeReceipt: true);

            return await FromAsync(result, async () => Ok(Map((await LoadAsync(id))!)));
        }

        // ---------- Mapping ----------

        private Task<Transaction?> LoadAsync(int id) =>
            _context.Transactions
                .AsNoTracking()
                .Include(t => t.Account)
                .Include(t => t.ToAccount)
                .Include(t => t.Category)
                .Include(t => t.Party)
                .Include(t => t.Spender)
                .Include(t => t.Project)
                .FirstOrDefaultAsync(t => t.Id == id);

        /// <summary>The website's form, so the same field rules are checked.</summary>
        private static TransactionFormViewModel Form(TransactionRequest r) => new()
        {
            Type = r.Type,
            Date = r.Date,
            Description = r.Description ?? string.Empty,
            Amount = r.Amount,
            AccountId = r.AccountId,
            ToAccountId = r.ToAccountId,
            ToAmount = r.Type == TransactionType.Transfer ? r.ToAmount : null,
            Notes = r.Notes
        };

        private static TransactionInput Input(TransactionRequest r) => new()
        {
            ClientId = r.ClientId,
            Type = r.Type,
            Date = r.Date,
            Description = r.Description?.Trim() ?? string.Empty,
            Amount = r.Amount,
            AccountId = r.AccountId,
            ToAccountId = r.Type == TransactionType.Transfer ? r.ToAccountId : null,
            ToAmount = r.Type == TransactionType.Transfer ? r.ToAmount : null,
            CategoryId = r.Type == TransactionType.Transfer ? null : r.CategoryId,
            CounterpartyId = r.Type == TransactionType.Transfer ? null : r.CounterpartyId,
            Counterparty = r.Type == TransactionType.Transfer ? null : r.Counterparty,
            SpenderId = r.Type == TransactionType.Expense ? r.SpenderId : null,
            Spender = r.Type == TransactionType.Expense ? r.Spender : null,
            OutsideArrangement = r.Type == TransactionType.Expense ? r.OutsideArrangement : null,
            ProjectId = r.Type == TransactionType.Transfer ? null : r.ProjectId,
            Project = r.Type == TransactionType.Transfer ? null : r.Project,
            Intent = r.Type == TransactionType.Expense ? r.Intent : null,
            Notes = r.Notes
        };

        /// <summary>The entry as it stands, for a receipt-only change.</summary>
        private static TransactionInput Input(Transaction t) => new()
        {
            Type = t.Type,
            Date = t.Date,
            Description = t.Description,
            Amount = t.Amount,
            AccountId = t.AccountId,
            ToAccountId = t.ToAccountId,
            ToAmount = t.ToAmount,
            CategoryId = t.CategoryId,
            CounterpartyId = t.CounterpartyId,
            SpenderId = t.SpenderId,
            ProjectId = t.ProjectId,
            Notes = t.Notes
        };

        private static TransactionResponse Map(Transaction t) => ApiMap.Transaction(t);
    }
}
