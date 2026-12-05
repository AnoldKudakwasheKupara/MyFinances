using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The website's People pages and the Lend and Borrow types of the
    /// entry form, rendered for a signed-in person: the list and the
    /// person open, a loan saved from the form lands on their page, and
    /// the third payment to the same person asks "gift or loan?".
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed partial class PeoplePagesTests : IDisposable
    {
        private readonly WebFactory _factory;

        public PeoplePagesTests(TestDatabase database)
        {
            _factory = new WebFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task People_opens_on_the_ledger_and_lending_from_the_form_lands_on_the_person()
        {
            var (client, userId) = await SignedInAsync();

            var empty = await client.GetStringAsync("/People");
            Assert.Contains("Nobody owes or is owed yet", empty);
            Assert.Contains("Payers and payees", empty);

            int bank;
            using (var scope = _factory.Services.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<CurrentUser>().ActAs(userId);
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var account = new Account { UserId = userId, Name = "Bank", Currency = Currency.USD, OpeningBalance = 500, OpeningDate = UserPreferences.Today.AddMonths(-1) };
                db.Accounts.Add(account);
                await db.SaveChangesAsync();
                bank = account.Id;
            }

            var form = await client.GetStringAsync("/Transactions/Create?type=DebtOut&counterparty=Person%20A");
            Assert.Contains("Lent to", form);
            Assert.Contains("value=\"Person A\"", form);

            var saved = await client.PostAsync("/Transactions/Create", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(form),
                ["Type"] = "DebtOut",
                ["Amount"] = "120",
                ["Date"] = UserPreferences.Today.AddDays(-10).ToString("yyyy-MM-dd"),
                ["Counterparty"] = "Person A",
                ["LendAccountId"] = bank.ToString(),
                ["LendCurrency"] = "USD",
                ["DueDate"] = UserPreferences.Today.AddDays(-1).ToString("yyyy-MM-dd")
            }));
            Assert.True(saved.StatusCode == HttpStatusCode.Redirect, Regex.Match(await saved.Content.ReadAsStringAsync(), @"(validation-summary-errors|field-validation-error)[\s\S]{0,400}").Value);
            Assert.StartsWith("/People/Details/", saved.Headers.Location!.OriginalString);

            var page = WebUtility.HtmlDecode(await client.GetStringAsync(saved.Headers.Location));
            Assert.Contains("Lent $120.00 to Person A.", page);
            Assert.Contains("Overdue", page);
            Assert.Contains("Record repayment", page);
            Assert.Contains("+$120.00", page);

            // Lending again: the note shows on the page after saving.
            var again = await client.GetStringAsync("/Transactions/Create?type=DebtOut");
            var second = await client.PostAsync("/Transactions/Create", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(again),
                ["Type"] = "DebtOut",
                ["Amount"] = "30",
                ["Date"] = UserPreferences.Today.ToString("yyyy-MM-dd"),
                ["Counterparty"] = "person a",
                ["LendCurrency"] = "USD"
            }));
            var after = await client.GetStringAsync(second.Headers.Location);
            Assert.Contains("still owes you $120.00 from before", WebUtility.HtmlDecode(after));
        }

        [Fact]
        public async Task The_third_payment_to_the_same_person_asks_gift_or_loan_on_the_web()
        {
            var (client, userId) = await SignedInAsync();

            int bank, family;
            using (var scope = _factory.Services.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<CurrentUser>().ActAs(userId);
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var account = new Account { UserId = userId, Name = "Bank", Currency = Currency.USD, OpeningBalance = 500, OpeningDate = UserPreferences.Today.AddMonths(-1) };
                db.Accounts.Add(account);
                await db.SaveChangesAsync();
                bank = account.Id;
                family = (await db.Categories.FirstAsync(c => c.Name == "Family Support")).Id;
            }

            HttpResponseMessage? last = null;

            for (var i = 0; i < 3; i++)
            {
                var form = await client.GetStringAsync("/Transactions/Create");
                last = await client.PostAsync("/Transactions/Create", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = Token(form),
                    ["Type"] = "Expense",
                    ["Amount"] = "20",
                    ["Date"] = UserPreferences.Today.ToString("yyyy-MM-dd"),
                    ["Description"] = "To Cousin T",
                    ["AccountId"] = bank.ToString(),
                    ["ExpenseCategoryId"] = family.ToString(),
                    ["Counterparty"] = "Cousin T"
                }));
                Assert.Equal(HttpStatusCode.Redirect, last.StatusCode);
            }

            var list = await client.GetStringAsync(last!.Headers.Location);
            Assert.Contains("This is the third payment to Cousin T in 60 days. Was this a gift or a loan?", list);
            Assert.Contains("A loan", list);
        }

        // ---------- Helpers ----------

        private static string Token(string html) => Antiforgery().Match(html).Groups[1].Value;

        [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
        private static partial Regex Antiforgery();

        private async Task<(HttpClient Client, int UserId)> SignedInAsync()
        {
            var email = $"{Guid.NewGuid():N}@test.local";
            int id;

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { UserName = email, Email = email, FullName = "Test Person" };

                Assert.True((await users.CreateAsync(user, "Test-password-1")).Succeeded);
                await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
                id = user.Id;
            }

            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Add(TestAuth.Header, id.ToString());

            return (client, id);
        }

        /// <summary>The website, with a test sign-in in place of the cookie.</summary>
        private sealed class WebFactory(string connectionString) : WebApplicationFactory<Program>
        {
            protected override void ConfigureWebHost(IWebHostBuilder builder)
            {
                builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
                builder.UseEnvironment("Development");

                builder.ConfigureTestServices(services =>
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
                    services.PostConfigure<AuthenticationOptions>(o =>
                    {
                        o.DefaultScheme = TestAuth.Scheme;
                        o.DefaultAuthenticateScheme = TestAuth.Scheme;
                        o.DefaultChallengeScheme = TestAuth.Scheme;
                    });
                });
            }
        }

        private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
        {
            public const string Scheme = "Test";
            public const string Header = "X-Test-User";

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (!Request.Headers.TryGetValue(Header, out var id))
                    return Task.FromResult(AuthenticateResult.NoResult());

                var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, "test")], Scheme);
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
            }
        }
    }
}
