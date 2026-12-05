using MyFinances.Contracts;

namespace MyFinances.Controllers.Api
{
    /// <summary>Records as the API sends them.</summary>
    public static class ApiMap
    {
        public static TransactionResponse Transaction(Entities.Transaction t) => new(
            t.Id, t.ClientId, t.Date, t.Type, t.Description, t.Amount, t.Currency,
            t.AccountId, t.Account?.Name, t.ToAccountId, t.ToAccount?.Name, t.ToAmount,
            t.CategoryId, t.Category?.Name, t.Category?.Icon, t.Notes, t.ReceiptFileName,
            t.ReportingCurrency, t.ReportingAmount, t.IsLinked,
            t.CounterpartyId, t.Party?.Name,
            t.SpenderId, t.Spender?.Name,
            t.OutsideArrangement,
            t.ProjectId, t.Project?.Name,
            t.Intent);
    }
}
