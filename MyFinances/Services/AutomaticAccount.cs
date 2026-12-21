using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Services
{
    /// <summary>
    /// Accounts are optional on the form, but an entry still has to sit in one. When none is
    /// given it goes to the person's default account (Settings); with no default, to their first
    /// active Cash account; and with neither, a real, visible "Cash" account is opened for them.
    /// Nothing is hidden away any more, so money never ends up somewhere the person cannot see.
    /// Entries saved before this on the old hidden "No account" stay there
    /// (see <see cref="Account.IsAutomatic"/>) until they are moved.
    /// </summary>
    internal static class AutomaticAccount
    {
        public const string Name = "Cash";

        public static async Task<Account> GetAsync(ApplicationDbContext context, DateOnly? on = null)
        {
            var settings = await context.UserSettings.FirstOrDefaultAsync();

            if (settings?.DefaultAccountId is { } defaultId)
            {
                var chosen = await context.Accounts.FirstOrDefaultAsync(a =>
                    a.Id == defaultId && !a.IsArchived && !a.IsAutomatic && !a.IsForGoal);

                if (chosen != null)
                    return chosen;
            }

            var cash = await context.Accounts
                .Where(a => !a.IsArchived && !a.IsAutomatic && !a.IsForGoal && a.Type == AccountType.Cash)
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync();

            if (cash != null)
                return cash;

            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            var account = new Account
            {
                Name = Name,
                Type = AccountType.Cash,
                Currency = settings?.ReportingCurrency ?? Currency.USD,
                OpeningBalance = 0,
                // Early enough that the entry being saved is not refused for pre-dating it.
                OpeningDate = on != null && on < today ? on.Value : today
            };

            context.Accounts.Add(account);

            // Saved now so the caller has an Id to point at.
            await context.SaveChangesAsync();

            return account;
        }
    }
}
