using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>The app's Bills &amp; recurring endpoints, called over HTTP.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiBillsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiBillsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task Bills_are_listed_with_their_state()
        {
            var client = await SignedInAsync();

            await CreateAsync(client, await BillAsync(client, "Rent", Today.AddDays(-2)));
            await CreateAsync(client, await BillAsync(client, "Netflix", Today.AddDays(1)));
            await CreateAsync(client, await BillAsync(client, "Insurance", Today.AddDays(30)));

            var list = (await client.GetFromJsonAsync<List<BillResponse>>("/api/v1/bills", Json))!;

            Assert.Equal(["Rent", "Netflix", "Insurance"], list.Select(b => b.Name));
            Assert.Equal([BillState.Overdue, BillState.DueSoon, BillState.Upcoming], list.Select(b => b.State));
            Assert.Equal(-2, list[0].DaysUntilDue);
            Assert.NotNull(list[0].CategoryName);
        }

        [Fact]
        public async Task A_bill_needs_an_expense_category()
        {
            var client = await SignedInAsync();
            var request = await BillAsync(client, "Rent", Today);
            request.CategoryId = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Income).Id;

            var response = await client.PostAsJsonAsync("/api/v1/bills", request, Json);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

            request.CategoryId = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense).Id;
            request.Amount = 0;

            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/bills", request, Json)).StatusCode);
        }

        [Fact]
        public async Task A_bill_can_be_changed_and_paused()
        {
            var client = await SignedInAsync();
            var bill = await CreateAsync(client, await BillAsync(client, "Rent", Today.AddDays(10)));

            var request = await BillAsync(client, "Rent, flat 4", Today.AddDays(10));
            request.IsActive = false;

            var response = await client.PutAsJsonAsync($"/api/v1/bills/{bill.Bill.Id}", request, Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var saved = (await response.Content.ReadFromJsonAsync<BillDetailsResponse>(Json))!;
            Assert.Equal("Rent, flat 4", saved.Bill.Name);
            Assert.Equal(BillState.Inactive, saved.Bill.State);

            // A paused bill cannot be paid.
            var pay = await client.PostAsJsonAsync($"/api/v1/bills/{bill.Bill.Id}/pay",
                new BillPaymentRequest { PaidDate = Today, Amount = 100m, RecordExpense = false }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, pay.StatusCode);

            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/v1/bills/999999", request, Json)).StatusCode);
        }

        [Fact]
        public async Task Paying_records_the_expense_and_moves_the_bill_on()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 1000m);
            var due = new DateOnly(2026, 11, 15);
            var request = await BillAsync(client, "Rent", due);
            request.AccountId = account;

            var bill = await CreateAsync(client, request);

            var paid = await PayAsync(client, bill.Bill.Id, new BillPaymentRequest { DueDate = due, PaidDate = due, Amount = 300m });

            var payment = Assert.Single(paid.Payments);
            Assert.Equal(due, payment.DueDate);
            Assert.Equal("CABS", payment.AccountName);
            Assert.NotNull(payment.TransactionId);
            Assert.Equal(new DateOnly(2026, 12, 15), paid.Bill.NextDueDate);
            Assert.Equal(700m, await BalanceAsync(client, account));

            // Sent again for the same due date, it is refused rather than paying December.
            var again = await client.PostAsJsonAsync($"/api/v1/bills/{bill.Bill.Id}/pay",
                new BillPaymentRequest { DueDate = due, PaidDate = due, Amount = 300m }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        }

        [Fact]
        public async Task Skipping_and_undoing_move_the_due_date()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 1000m);
            var due = new DateOnly(2026, 11, 15);
            var bill = await CreateAsync(client, await BillAsync(client, "Rent", due));

            var skip = await client.PostAsJsonAsync($"/api/v1/bills/{bill.Bill.Id}/skip", new BillSkipRequest { DueDate = due }, Json);
            Assert.Equal(HttpStatusCode.OK, skip.StatusCode);
            Assert.Equal(new DateOnly(2026, 12, 15), (await skip.Content.ReadFromJsonAsync<BillDetailsResponse>(Json))!.Bill.NextDueDate);

            // Nothing to undo yet: skipping records nothing.
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync($"/api/v1/bills/{bill.Bill.Id}/undo", null)).StatusCode);

            await PayAsync(client, bill.Bill.Id, new BillPaymentRequest { PaidDate = Today, Amount = 300m, AccountId = account });
            Assert.Equal(700m, await BalanceAsync(client, account));

            var undo = await client.PostAsync($"/api/v1/bills/{bill.Bill.Id}/undo", null);
            Assert.Equal(HttpStatusCode.OK, undo.StatusCode);

            var after = (await undo.Content.ReadFromJsonAsync<BillDetailsResponse>(Json))!;
            Assert.Empty(after.Payments);
            Assert.Equal(new DateOnly(2026, 12, 15), after.Bill.NextDueDate);
            Assert.Equal(1000m, await BalanceAsync(client, account));
        }

        [Fact]
        public async Task A_bill_paid_into_the_ledger_cannot_be_deleted()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 1000m);
            var bill = await CreateAsync(client, await BillAsync(client, "Rent", Today));
            var plain = await CreateAsync(client, await BillAsync(client, "Gym", Today));

            await PayAsync(client, bill.Bill.Id, new BillPaymentRequest { PaidDate = Today, Amount = 300m, AccountId = account });

            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.DeleteAsync($"/api/v1/bills/{bill.Bill.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/bills/{plain.Bill.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/bills/{plain.Bill.Id}")).StatusCode);
        }

        [Fact]
        public async Task Someone_elses_bill_is_not_found()
        {
            var owner = await SignedInAsync();
            var bill = await CreateAsync(owner, await BillAsync(owner, "Rent", Today));

            var other = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/bills/{bill.Bill.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/v1/bills/{bill.Bill.Id}/skip", new BillSkipRequest(), Json)).StatusCode);
        }

        [Fact]
        public async Task A_bill_and_a_payment_sent_twice_with_the_same_key_are_recorded_once()
        {
            var client = await SignedInAsync();
            var request = await BillAsync(client, "Rent", new DateOnly(2026, 11, 15));
            var key = Guid.NewGuid();

            var first = await SendAsync(client, HttpMethod.Post, "/api/v1/bills", request, key);
            var second = await SendAsync(client, HttpMethod.Post, "/api/v1/bills", request, key);

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            Assert.Single((await client.GetFromJsonAsync<List<BillResponse>>("/api/v1/bills", Json))!);

            var id = (await first.Content.ReadFromJsonAsync<BillDetailsResponse>(Json))!.Bill.Id;
            var payment = new BillPaymentRequest { PaidDate = Today, Amount = 300m, RecordExpense = false };
            var payKey = Guid.NewGuid();

            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, $"/api/v1/bills/{id}/pay", payment, payKey)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, $"/api/v1/bills/{id}/pay", payment, payKey)).StatusCode);

            var details = (await client.GetFromJsonAsync<BillDetailsResponse>($"/api/v1/bills/{id}", Json))!;
            Assert.Single(details.Payments);
            Assert.Equal(new DateOnly(2026, 12, 15), details.Bill.NextDueDate);
        }

        // ---------- Helpers ----------

        private static async Task<BillRequest> BillAsync(HttpClient client, string name, DateOnly due) => new()
        {
            Name = name,
            Type = BillType.Rent,
            Amount = 300m,
            Currency = Currency.USD,
            CategoryId = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense).Id,
            Frequency = Frequency.Monthly,
            NextDueDate = due,
            ReminderDays = 3
        };

        private static async Task<BillDetailsResponse> CreateAsync(HttpClient client, BillRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/bills", request, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<BillDetailsResponse>(Json))!;
        }

        private static async Task<BillDetailsResponse> PayAsync(HttpClient client, int id, BillPaymentRequest request)
        {
            var response = await client.PostAsJsonAsync($"/api/v1/bills/{id}/pay", request, Json);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<BillDetailsResponse>(Json))!;
        }

        private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body, Guid key)
        {
            var message = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Json) };
            message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());

            return client.SendAsync(message);
        }

        private static async Task<List<CategoryResponse>> CategoriesAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!;

        private static async Task<decimal> BalanceAsync(HttpClient client, int account) =>
            (await client.GetFromJsonAsync<AccountResponse>($"/api/v1/accounts/{account}", Json))!.Balance;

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
    }
}
