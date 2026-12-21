using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The app's API, called over HTTP as the Android app calls it,
    /// against the throwaway test database.
    /// </summary>
    public sealed class ApiFactory(string connectionString) : WebApplicationFactory<Program>
    {
        public string ReceiptRoot { get; } = Path.Combine(Path.GetTempPath(), $"myfinances-api-receipts-{Guid.NewGuid():N}");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseEnvironment("Development");

            // Receipts go to a temporary folder, not the project's App_Data.
            builder.ConfigureTestServices(services =>
                services.AddSingleton(new ReceiptStorage(ReceiptRoot)));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing && Directory.Exists(ReceiptRoot))
                Directory.Delete(ReceiptRoot, recursive: true);
        }
    }

    [Collection(DatabaseCollection.Name)]
    public sealed class ApiTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        // ---------- Signing in ----------

        [Fact]
        public async Task Nothing_is_served_without_a_token()
        {
            var client = Client();

            var response = await client.GetAsync("/api/v1/me");

            // A 401, not the website's redirect to its sign-in page.
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Signing_in_gives_a_token_that_opens_the_api()
        {
            var (email, password) = await SignUpAsync("Tendai Moyo");
            var client = Client();

            var tokens = await TokenAsync(client, email, password);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            var me = await client.GetFromJsonAsync<MeResponse>("/api/v1/me", Json);

            Assert.Equal("Bearer", tokens.TokenType);
            Assert.False(string.IsNullOrEmpty(tokens.RefreshToken));
            Assert.Equal("Tendai Moyo", me!.FullName);
            Assert.Equal(email, me.Email);
            Assert.Equal(Currency.USD, me.ReportingCurrency);
        }

        [Fact]
        public async Task A_wrong_password_is_refused_and_five_lock_the_account()
        {
            var (email, password) = await SignUpAsync();
            var client = Client();

            for (var i = 0; i < 4; i++)
                Assert.Equal(ApiErrorCodes.WrongPassword, await RefusalAsync(client, email, "not-it"));

            Assert.Equal(ApiErrorCodes.LockedOut, await RefusalAsync(client, email, "not-it"));

            // Locked even with the right password now.
            Assert.Equal(ApiErrorCodes.LockedOut, await RefusalAsync(client, email, password));
        }

        [Fact]
        public async Task Two_factor_accounts_are_asked_for_their_code()
        {
            var (email, password) = await SignUpAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = (await users.FindByEmailAsync(email))!;
                await users.ResetAuthenticatorKeyAsync(user);
                await users.SetTwoFactorEnabledAsync(user, true);
            }

            var client = Client();

            Assert.Equal(ApiErrorCodes.TwoFactorRequired, await RefusalAsync(client, email, password));
        }

        [Fact]
        public async Task A_refresh_token_works_until_the_password_changes()
        {
            var (email, password) = await SignUpAsync();
            var client = Client();
            var tokens = await TokenAsync(client, email, password);

            var refreshed = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(tokens.RefreshToken), Json);
            Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = (await users.FindByEmailAsync(email))!;
                Assert.True((await users.ChangePasswordAsync(user, password, password + "X")).Succeeded);
            }

            var afterChange = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(tokens.RefreshToken), Json);
            Assert.Equal(HttpStatusCode.Unauthorized, afterChange.StatusCode);
        }

        // ---------- Accounts ----------

        [Fact]
        public async Task An_account_made_twice_with_one_client_id_is_made_once()
        {
            var client = await SignedInAsync();
            var request = new AccountRequest
            {
                ClientId = Guid.NewGuid(),
                Name = "CABS current",
                Currency = Currency.USD,
                OpeningBalance = 120.50m,
                OpeningDate = new DateOnly(2026, 1, 1)
            };

            var first = await client.PostAsJsonAsync("/api/v1/accounts", request, Json);
            var second = await client.PostAsJsonAsync("/api/v1/accounts", request, Json);

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            var a = await first.Content.ReadFromJsonAsync<AccountResponse>(Json);
            var b = await second.Content.ReadFromJsonAsync<AccountResponse>(Json);
            Assert.Equal(a!.Id, b!.Id);

            var accounts = await client.GetFromJsonAsync<List<AccountResponse>>("/api/v1/accounts", Json);
            var only = Assert.Single(accounts!);
            Assert.Equal(120.50m, only.Balance);
            Assert.Equal(request.ClientId, only.ClientId);
        }

        [Fact]
        public async Task Account_totals_convert_at_recorded_rates_and_list_what_they_cannot()
        {
            var client = await SignedInAsync();
            await AccountAsync(client, "Bank", 100);
            await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = "Rand wallet",
                Currency = Currency.ZAR,
                OpeningBalance = 180,
                OpeningDate = new DateOnly(2026, 1, 1)
            }, Json);

            var totals = await client.GetFromJsonAsync<AccountTotalsResponse>("/api/v1/accounts/totals", Json);

            // No ZAR rate has been recorded, so the rand stay out of the total.
            Assert.Equal(Currency.USD, totals!.ReportingCurrency);
            Assert.Equal(100m, totals.Total);
            Assert.Equal(new MoneyAmount(Currency.ZAR, 180m), Assert.Single(totals.Unconverted));
            Assert.Equal(2, totals.ByCurrency.Count);
        }

        [Fact]
        public async Task An_account_needs_a_name()
        {
            var client = await SignedInAsync();

            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest { Name = "" }, Json);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // ---------- Transactions ----------

        [Fact]
        public async Task An_expense_sent_twice_is_recorded_once_and_moves_the_balance_once()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 500);
            var food = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense);

            var expense = new TransactionRequest
            {
                ClientId = Guid.NewGuid(),
                Type = TransactionType.Expense,
                Date = new DateOnly(2026, 11, 20),
                Description = "Groceries at OK Mart",
                Amount = 42.30m,
                AccountId = bank,
                CategoryId = food.Id
            };

            var first = await client.PostAsJsonAsync("/api/v1/transactions", expense, Json);
            var again = await client.PostAsJsonAsync("/api/v1/transactions", expense, Json);

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            var saved = await first.Content.ReadFromJsonAsync<TransactionResponse>(Json);
            Assert.Equal(saved!.Id, (await again.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.Id);
            Assert.Equal(food.Name, saved.CategoryName);
            Assert.Equal(42.30m, saved.ReportingAmount);

            var page = await client.GetFromJsonAsync<PageResponse<TransactionResponse>>("/api/v1/transactions", Json);
            Assert.Equal(1, page!.TotalCount);

            var account = await client.GetFromJsonAsync<AccountResponse>($"/api/v1/accounts/{bank}", Json);
            Assert.Equal(457.70m, account!.Balance);
            Assert.True(account.CurrencyLocked);
        }

        [Fact]
        public async Task The_list_searches_and_filters_as_the_website_does()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 1000);
            var cash = await AccountAsync(client, "Cash", 0);

            await RecordAsync(client, TransactionType.Income, 900, bank, "Salary 100%");
            await RecordAsync(client, TransactionType.Expense, 30, bank, "Fuel");
            await RecordAsync(client, TransactionType.Transfer, 50, bank, "ATM", to: cash);

            var bySearch = await client.GetFromJsonAsync<PageResponse<TransactionResponse>>("/api/v1/transactions?q=100%25", Json);
            var transfers = await client.GetFromJsonAsync<PageResponse<TransactionResponse>>("/api/v1/transactions?type=Transfer", Json);
            var intoCash = await client.GetFromJsonAsync<PageResponse<TransactionResponse>>($"/api/v1/transactions?accountId={cash}", Json);

            Assert.Equal("Salary 100%", Assert.Single(bySearch!.Items).Description);
            Assert.Equal("Cash", Assert.Single(transfers!.Items).ToAccountName);
            Assert.Single(intoCash!.Items);
        }

        [Fact]
        public async Task The_ledger_rules_answer_with_their_reason()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 100);

            var toItself = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Transfer,
                Date = new DateOnly(2026, 11, 1),
                Description = "Nowhere",
                Amount = 10,
                AccountId = bank,
                ToAccountId = bank
            }, Json);

            var noDescription = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Expense,
                Date = new DateOnly(2026, 11, 1),
                Description = "",
                Amount = 10,
                AccountId = bank
            }, Json);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, toItself.StatusCode);
            var problem = await toItself.Content.ReadFromJsonAsync<JsonElement>(Json);
            Assert.Equal(ApiErrorCodes.Refused, problem.GetProperty("code").GetString());
            Assert.False(string.IsNullOrEmpty(problem.GetProperty("title").GetString()));

            Assert.Equal(HttpStatusCode.BadRequest, noDescription.StatusCode);
        }

        [Fact]
        public async Task An_entry_can_be_changed_and_deleted()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 100);
            var id = await RecordAsync(client, TransactionType.Expense, 10, bank, "Bread");

            var change = await client.PutAsJsonAsync($"/api/v1/transactions/{id}", new TransactionRequest
            {
                Type = TransactionType.Expense,
                Date = new DateOnly(2026, 11, 2),
                Description = "Bread and milk",
                Amount = 15,
                AccountId = bank,
                CategoryId = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense).Id
            }, Json);

            Assert.Equal(HttpStatusCode.OK, change.StatusCode);
            Assert.Equal(85m, (await client.GetFromJsonAsync<AccountResponse>($"/api/v1/accounts/{bank}", Json))!.Balance);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/transactions/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/transactions/{id}")).StatusCode);
            Assert.Equal(100m, (await client.GetFromJsonAsync<AccountResponse>($"/api/v1/accounts/{bank}", Json))!.Balance);
        }

        [Fact]
        public async Task Nobody_sees_or_changes_anybody_else_s_records()
        {
            var alice = await SignedInAsync();
            var bank = await AccountAsync(alice, "Alice's bank", 100);
            var id = await RecordAsync(alice, TransactionType.Expense, 10, bank, "Private");

            var bob = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/v1/transactions/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/v1/accounts/{bank}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/v1/transactions/{id}")).StatusCode);
            Assert.Equal(0, (await bob.GetFromJsonAsync<PageResponse<TransactionResponse>>("/api/v1/transactions", Json))!.TotalCount);

            // Recording against Alice's account is refused too.
            var sneaky = await bob.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Expense,
                Date = new DateOnly(2026, 11, 1),
                Description = "Not mine",
                Amount = 5,
                AccountId = bank
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, sneaky.StatusCode);
        }

        [Fact]
        public async Task A_receipt_photo_can_be_added_read_and_removed()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 100);
            var id = await RecordAsync(client, TransactionType.Expense, 10, bank, "Lunch");

            // The eight bytes every PNG starts with, then a little more.
            byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

            var attached = await client.PutAsync($"/api/v1/transactions/{id}/receipt", Upload(png, "lunch.png"));
            Assert.Equal(HttpStatusCode.OK, attached.StatusCode);
            Assert.True((await attached.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.HasReceipt);

            Assert.Equal(png, await client.GetByteArrayAsync($"/api/v1/transactions/{id}/receipt"));

            var notAnImage = await client.PutAsync($"/api/v1/transactions/{id}/receipt", Upload("hello"u8.ToArray(), "fake.png"));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, notAnImage.StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/v1/transactions/{id}/receipt")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/transactions/{id}/receipt")).StatusCode);
        }

        // ---------- Dashboard ----------

        [Fact]
        public async Task The_dashboard_adds_up_as_the_website_s_does()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 1000);
            var cash = await AccountAsync(client, "Cash", 50);

            var today = DateOnly.FromDateTime(Clock.Now);
            var thisMonth = new DateOnly(today.Year, today.Month, 1);

            await RecordAsync(client, TransactionType.Income, 900, bank, "Salary", on: thisMonth);
            await RecordAsync(client, TransactionType.Expense, 120.25m, bank, "Groceries", on: thisMonth);
            await RecordAsync(client, TransactionType.Transfer, 40, bank, "ATM", to: cash, on: thisMonth);

            var d = await client.GetFromJsonAsync<DashboardResponse>("/api/v1/dashboard?period=ThisMonth", Json);

            Assert.True(d!.HasAccounts && d.HasTransactions);
            Assert.Equal(DashboardPeriod.ThisMonth, d.Period);
            Assert.Equal(thisMonth, d.From);
            Assert.Equal(Currency.USD, d.Currency);
            Assert.Equal(900m, d.Income.Amount);
            Assert.Equal(120.25m, d.Expenses.Amount);
            Assert.Equal(1829.75m, d.Available.Amount);
            Assert.Equal(779.75m, d.NetCashFlow);
            Assert.Equal(1739.75m, d.Accounts.Single(a => a.Id == bank).Balance);
            Assert.Equal(90m, d.Accounts.Single(a => a.Id == cash).Balance);
            Assert.Equal(3, d.Recent.Count);
            Assert.Equal(120.25m, Assert.Single(d.Spending).Amount);
        }

        // ---------- Helpers ----------

        private HttpClient Client() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        private async Task<(string Email, string Password)> SignUpAsync(string name = "Test Person")
        {
            var email = $"{Guid.NewGuid():N}@test.local";
            const string password = "Test-password-1";

            using var scope = _factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, FullName = name };

            var created = await users.CreateAsync(user, password);
            Assert.True(created.Succeeded, string.Join(" ", created.Errors.Select(e => e.Description)));

            await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);

            return (email, password);
        }

        [Fact]
        public async Task The_phone_can_save_an_entry_with_no_account()
        {
            var client = await SignedInAsync();
            var food = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense).Id;

            // The phone sends 0 for "Default account"; the entry goes to a Cash account made for it.
            var response = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Expense, Date = new DateOnly(2026, 3, 5), Description = "Bread",
                Amount = 2, AccountId = 0, CategoryId = food
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal("Cash", Assert.Single((await client.GetFromJsonAsync<List<AccountResponse>>("/api/v1/accounts", Json))!).Name);

            // A transfer still needs an account to come from.
            var transfer = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Transfer, Date = new DateOnly(2026, 3, 5), Description = "Move", Amount = 1, AccountId = 0
            }, Json);

            Assert.False(transfer.IsSuccessStatusCode);
        }

        private async Task<HttpClient> SignedInAsync()
        {
            var (email, password) = await SignUpAsync();
            var client = Client();
            var tokens = await TokenAsync(client, email, password);

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            return client;
        }

        private static async Task<TokenResponse> TokenAsync(HttpClient client, string email, string password)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/token", new SignInRequest(email, password), Json);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<TokenResponse>(Json))!;
        }

        private static async Task<string?> RefusalAsync(HttpClient client, string email, string password)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/token", new SignInRequest(email, password), Json);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("code").GetString();
        }

        private static async Task<int> AccountAsync(HttpClient client, string name, decimal opening)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name,
                OpeningBalance = opening,
                OpeningDate = new DateOnly(2026, 1, 1)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }

        private static async Task<List<CategoryResponse>> CategoriesAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!;

        private static async Task<int> RecordAsync(HttpClient client, TransactionType type, decimal amount, int account, string description, int? to = null, DateOnly? on = null)
        {
            // Income and expenses need a category of their kind, as on the website.
            int? category = type switch
            {
                TransactionType.Income => (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Income).Id,
                TransactionType.Expense => (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense).Id,
                _ => null
            };

            var response = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = type,
                Date = on ?? new DateOnly(2026, 11, 1),
                Description = description,
                Amount = amount,
                AccountId = account,
                ToAccountId = to,
                CategoryId = category
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.Id;
        }

        private static MultipartFormDataContent Upload(byte[] bytes, string name)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            return new MultipartFormDataContent { { file, "file", name } };
        }
    }
}
