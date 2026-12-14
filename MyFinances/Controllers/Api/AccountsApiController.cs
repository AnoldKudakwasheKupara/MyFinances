using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    [Route(ApiRoutes.Root + "/accounts")]
    public class AccountsApiController : ApiControllerBase
    {
        private readonly AccountService _accounts;
        private readonly BalanceService _balances;
        private readonly ApplicationDbContext _context;

        public AccountsApiController(AccountService accounts, BalanceService balances, ApplicationDbContext context)
        {
            _accounts = accounts;
            _balances = balances;
            _context = context;
        }

        /// <summary>Every account with what it holds today, archived ones included.</summary>
        [HttpGet]
        public async Task<ActionResult<List<AccountResponse>>> List()
        {
            var balances = await _balances.BalancesAsync(includeArchived: true);
            var withHistory = await WithHistoryAsync();

            return balances
                .OrderBy(b => b.Account.IsArchived)
                .ThenBy(b => b.Account.Name)
                .Select(b => Map(b, withHistory.Contains(b.Account.Id)))
                .ToList();
        }

        /// <summary>The totals at the top of the website's accounts page.</summary>
        [HttpGet("totals")]
        public async Task<AccountTotalsResponse> Totals()
        {
            var index = await _accounts.IndexAsync(showArchived: false);
            var total = index.Total;

            return new AccountTotalsResponse(
                total.Currency,
                total.Amount,
                total.Unconverted.Select(u => new MoneyAmount(u.Key, u.Value)).ToList(),
                index.ByCurrency.Select(c => new MoneyAmount(c.Key, c.Value)).ToList());
        }

        [HttpGet("{id:int}")]
        public async Task<ActionResult<AccountResponse>> Get(int id)
        {
            var balance = (await _balances.BalancesAsync(includeArchived: true)).FirstOrDefault(b => b.Account.Id == id);

            return balance == null ? NotFound() : Map(balance, await _accounts.HasLedgerAsync(id));
        }

        [HttpPost]
        public async Task<IActionResult> Create(AccountRequest request)
        {
            var form = Form(request);

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var id = await _accounts.CreateAsync(form, request.ClientId);

            return CreatedAtAction(nameof(Get), new { id }, (await Get(id)).Value);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, AccountRequest request)
        {
            var form = Form(request);

            if (!Valid(form))
                return ValidationProblem(ModelState);

            var result = await _accounts.UpdateAsync(id, form);

            return await FromAsync(result, async () => Ok((await Get(id)).Value));
        }

        /// <summary>Hides an account from everyday lists, or brings it back.</summary>
        [HttpPost("{id:int}/archive")]
        public async Task<IActionResult> Archive(int id, [FromQuery] bool archived = true)
        {
            var result = await _accounts.SetArchivedAsync(id, archived);

            return await FromAsync(result, async () => Ok((await Get(id)).Value));
        }

        /// <summary>Only an account with no history can go; others are archived.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id) =>
            From(await _accounts.DeleteAsync(id), NoContent);

        private static AccountFormViewModel Form(AccountRequest r) => new()
        {
            Name = r.Name ?? string.Empty,
            Type = r.Type,
            Currency = r.Currency,
            OpeningBalance = r.OpeningBalance,
            OpeningDate = r.OpeningDate == default ? UserPreferences.Today : r.OpeningDate,
            Description = r.Description
        };

        private async Task<HashSet<int>> WithHistoryAsync() =>
            (await _context.Transactions
                .Select(t => t.AccountId)
                .Union(_context.Transactions.Where(t => t.ToAccountId != null).Select(t => t.ToAccountId!.Value))
                .ToListAsync())
            .ToHashSet();

        private static AccountResponse Map(AccountBalance b, bool currencyLocked)
        {
            var a = b.Account;

            return new AccountResponse(
                a.Id, a.ClientId, a.Name, a.Type, a.Currency, a.OpeningBalance, a.OpeningDate,
                a.Description, a.IsArchived, b.Balance, currencyLocked, a.IsForGoal);
        }
    }
}
