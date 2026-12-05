using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// People: who owes whom, lend, borrow, repay and reminders, through
    /// the same <see cref="PeopleService"/> the website's People page uses.
    /// Lending and borrowing make informal debts, so they show under
    /// debts too.
    /// </summary>
    [Route(ApiRoutes.Root + "/people")]
    public class PeopleApiController : ApiControllerBase
    {
        private readonly PeopleService _people;

        public PeopleApiController(PeopleService people)
        {
            _people = people;
        }

        /// <summary>Everyone with a debt either way, with nets and totals per currency.</summary>
        [HttpGet]
        public Task<PeopleResponse> List() => _people.ListAsync();

        /// <summary>One person's standing, debts and history.</summary>
        [HttpGet("{counterpartyId:int}")]
        public async Task<ActionResult<PersonLedgerResponse>> Get(int counterpartyId) =>
            await _people.LedgerAsync(counterpartyId) is { } person ? person : NotFound();

        /// <summary>Lend (OwedToMe) or borrow (IOwe); the person may be named, found or added.</summary>
        [HttpPost("lend")]
        public async Task<IActionResult> Lend(LendRequest request)
        {
            var (result, note, id) = await _people.LendAsync(request);

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not accepted.");

            var person = (await _people.LedgerAsync(id!.Value))!;

            return CreatedAtAction(nameof(Get), new { counterpartyId = id }, new PeopleChangeResponse(result.Message ?? "", note, person));
        }

        /// <summary>A repayment on a person, spread over their open debts that way, oldest first.</summary>
        [HttpPost("{counterpartyId:int}/repay")]
        public async Task<IActionResult> Repay(int counterpartyId, PersonRepayRequest request) =>
            await ChangedAsync(await _people.RepayAsync(counterpartyId, request), counterpartyId);

        /// <summary>A reminder to ask for repayment on a day; null clears it.</summary>
        [HttpPut("{counterpartyId:int}/reminder")]
        public async Task<IActionResult> Reminder(int counterpartyId, PersonReminderRequest request)
        {
            var result = await _people.RemindAsync(counterpartyId, request.On);

            return await ChangedAsync(result, counterpartyId);
        }

        /// <summary>"Was this a gift or a loan?" for an entry, if it should be asked; 404 when not.</summary>
        [HttpGet("ask")]
        public async Task<ActionResult<GiftOrLoanAsk>> Ask([FromQuery] int? transactionId = null, [FromQuery] Guid? clientId = null) =>
            await _people.AskAsync(transactionId, clientId) is { } ask ? ask : NotFound();

        /// <summary>The answer: Gift keeps the expense, Loan turns it into a loan to that person.</summary>
        [HttpPost("gift-or-loan")]
        public async Task<IActionResult> GiftOrLoan(GiftOrLoanRequest request)
        {
            var (result, id) = await _people.AnswerAsync(request);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not accepted.");

            return Ok(new PeopleChangeResponse(result.Message ?? "", null, (await _people.LedgerAsync(id!.Value))!));
        }

        private async Task<IActionResult> ChangedAsync(ServiceResult result, int counterpartyId)
        {
            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
                return Refused(result.Message ?? "This was not accepted.");

            return Ok(new PeopleChangeResponse(result.Message ?? "", null, (await _people.LedgerAsync(counterpartyId))!));
        }
    }
}
