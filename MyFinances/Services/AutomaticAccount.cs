using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Accounts are optional. Anything that must sit in an account (an entry, a regular entry)
    /// and was given none goes into one quiet account, made once, in the reporting currency.
    /// It opens at nothing from long ago so no date is refused, and it is left out of every
    /// account list, net worth and the balance report (see <see cref="Account.IsAutomatic"/>).
    /// </summary>
    internal static class AutomaticAccount
    {
        public const string Name = "No account";

        public static async Task<Account> GetAsync(ApplicationDbContext context)
        {
            var account = await context.Accounts.FirstOrDefaultAsync(a => a.IsAutomatic);

            if (account != null)
                return account;

            var settings = await context.UserSettings.FirstOrDefaultAsync();

            account = new Account
            {
                // Its name is shown wherever an entry's account is (regular entries, bills, exports), so it says what it is.
                Name = Name,
                Type = AccountType.Cash,
                Currency = settings?.ReportingCurrency ?? Currency.USD,
                OpeningBalance = 0,
                OpeningDate = new DateOnly(1970, 1, 1),
                IsAutomatic = true
            };

            context.Accounts.Add(account);

            // Saved now so the caller has an Id to point at.
            await context.SaveChangesAsync();

            return account;
        }
    }
}
