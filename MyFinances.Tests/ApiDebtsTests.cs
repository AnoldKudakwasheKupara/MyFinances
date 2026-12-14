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
    /// <summary>The app's Debts &amp; loans endpoints, called over HTTP.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiDebtsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiDebtsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task Debts_are_listed_by_direction_with_what_is_outstanding()
        {
            var client = await SignedInAsync();

            await CreateAsync(client, Loan(DebtDirection.IOwe, 1000m));
            await CreateAsync(client, Loan(DebtDirection.OwedToMe, 250m, due: new DateOnly(2020, 1, 1)));

            var list = (await client.GetFromJsonAsync<DebtsResponse>("/api/v1/debts", Json))!;

            Assert.Equal(1000m, Assert.Single(list.IOwe).Outstanding);
            Assert.Equal(250m, Assert.Single(list.OwedToMe).Outstanding);
            Assert.Equal(1000m, list.TotalIOwe.Amount);
            Assert.Equal(250m, list.TotalOwedToMe.Amount);
            Assert.Equal(1, list.Overdue);
            Assert.True(list.OwedToMe[0].IsOverdue);
        }

        [Fact]
        public async Task A_new_debt_through_an_account_moves_its_money()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 100m);

            var request = Loan(DebtDirection.IOwe, 500m);
            request.DisbursementAccountId = account;

            var debt = await CreateAsync(client, request);

            var opening = Assert.Single(debt.Opening);
            Assert.Equal(500m, opening.Amount);
            Assert.Equal("CABS", opening.AccountName);
            Assert.Equal(600m, await BalanceAsync(client, account));
        }

        [Fact]
        public async Task A_debt_without_a_description_is_refused()
        {
            var client = await SignedInAsync();
            var request = Loan(DebtDirection.IOwe, 100m);
            request.Description = "";

            var response = await client.PostAsJsonAsync("/api/v1/debts", request, Json);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task A_debt_can_be_changed_but_not_below_what_was_repaid()
        {
            var client = await SignedInAsync();
            var debt = await CreateAsync(client, Loan(DebtDirection.IOwe, 1000m));

            await PayAsync(client, debt.Debt.Id, new DebtPaymentRequest { Date = new DateOnly(2026, 11, 1), Principal = 400m });

            var request = Loan(DebtDirection.IOwe, 1200m);
            request.Description = "Car loan, topped up";

            var changed = await client.PutAsJsonAsync($"/api/v1/debts/{debt.Debt.Id}", request, Json);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

            var saved = (await changed.Content.ReadFromJsonAsync<DebtDetailsResponse>(Json))!;
            Assert.Equal("Car loan, topped up", saved.Debt.Description);
            Assert.Equal(800m, saved.Debt.Outstanding);

            var tooLow = await client.PutAsJsonAsync($"/api/v1/debts/{debt.Debt.Id}", Loan(DebtDirection.IOwe, 300m), Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLow.StatusCode);

            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/v1/debts/999999", request, Json)).StatusCode);
        }

        [Fact]
        public async Task Paying_back_more_than_was_lent_settles_it_and_counts_the_extra_as_interest_earned()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "EcoCash", 100m);
            var debt = await CreateAsync(client, Loan(DebtDirection.OwedToMe, 25m));

            var paid = await PayAsync(client, debt.Debt.Id, new DebtPaymentRequest
            {
                Date = new DateOnly(2026, 11, 1),
                Principal = 26m,
                AccountId = account
            });

            Assert.Equal(DebtStatus.Settled, paid.Debt.Status);
            Assert.Equal(0m, paid.Debt.Outstanding);
            Assert.Equal(25m, paid.Debt.PrincipalPaid);
            Assert.Equal(1m, paid.Debt.InterestPaid);
            Assert.Equal(26m, Assert.Single(paid.Payments).Total);
            Assert.Equal(126m, await BalanceAsync(client, account));
        }

        [Fact]
        public async Task A_payment_through_an_account_is_written_to_the_ledger()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 1000m);
            var debt = await CreateAsync(client, Loan(DebtDirection.IOwe, 500m));

            var paid = await PayAsync(client, debt.Debt.Id, new DebtPaymentRequest
            {
                Date = new DateOnly(2026, 11, 1),
                Principal = 200m,
                Interest = 20m,
                AccountId = account
            });

            var payment = Assert.Single(paid.Payments);
            Assert.Equal(220m, payment.Total);
            Assert.Equal("CABS", payment.AccountName);
            Assert.Equal(300m, paid.Debt.Outstanding);
            Assert.Equal(20m, paid.Debt.InterestPaid);
            Assert.Equal(780m, await BalanceAsync(client, account));

            // Paying the rest settles it.
            var settled = await PayAsync(client, debt.Debt.Id, new DebtPaymentRequest { Date = new DateOnly(2026, 11, 2), Principal = 300m });
            Assert.Equal(DebtStatus.Settled, settled.Debt.Status);
        }

        [Fact]
        public async Task Paying_more_than_is_owed_settles_it_and_counts_the_extra_as_interest_paid()
        {
            var client = await SignedInAsync();
            var debt = await CreateAsync(client, Loan(DebtDirection.IOwe, 100m));

            var paid = await PayAsync(client, debt.Debt.Id, new DebtPaymentRequest { Date = new DateOnly(2026, 11, 1), Principal = 150m });

            Assert.Equal(DebtStatus.Settled, paid.Debt.Status);
            Assert.Equal(100m, paid.Debt.PrincipalPaid);
            Assert.Equal(50m, paid.Debt.InterestPaid);
        }

        [Fact]
        public async Task Removing_a_payment_takes_back_its_ledger_entries()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 1000m);
            var debt = await CreateAsync(client, Loan(DebtDirection.IOwe, 500m));

            var paid = await PayAsync(client, debt.Debt.Id, new DebtPaymentRequest
            {
                Date = new DateOnly(2026, 11, 1),
                Principal = 500m,
                AccountId = account
            });

            var removed = await client.DeleteAsync($"/api/v1/debts/{debt.Debt.Id}/payments/{paid.Payments[0].Id}");
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);

            var after = (await removed.Content.ReadFromJsonAsync<DebtDetailsResponse>(Json))!;
            Assert.Empty(after.Payments);
            Assert.Equal(DebtStatus.Active, after.Debt.Status);
            Assert.Equal(1000m, await BalanceAsync(client, account));

            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/debts/{debt.Debt.Id}/payments/999999")).StatusCode);
        }

        [Fact]
        public async Task Deleting_a_debt_removes_it_and_its_entries()
        {
            var client = await SignedInAsync();
            var account = await AccountAsync(client, "CABS", 100m);
            var request = Loan(DebtDirection.OwedToMe, 50m);
            request.DisbursementAccountId = account;

            var debt = await CreateAsync(client, request);
            Assert.Equal(50m, await BalanceAsync(client, account));

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/debts/{debt.Debt.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/debts/{debt.Debt.Id}")).StatusCode);
            Assert.Equal(100m, await BalanceAsync(client, account));
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/debts/{debt.Debt.Id}")).StatusCode);
        }

        [Fact]
        public async Task Someone_elses_debt_is_not_found()
        {
            var owner = await SignedInAsync();
            var debt = await CreateAsync(owner, Loan(DebtDirection.IOwe, 100m));

            var other = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/debts/{debt.Debt.Id}")).StatusCode);
            Assert.Empty((await other.GetFromJsonAsync<DebtsResponse>("/api/v1/debts", Json))!.IOwe);
        }

        [Fact]
        public async Task A_debt_and_a_payment_sent_twice_with_the_same_key_are_recorded_once()
        {
            var client = await SignedInAsync();
            var key = Guid.NewGuid();

            var first = await SendAsync(client, HttpMethod.Post, "/api/v1/debts", Loan(DebtDirection.IOwe, 300m), key);
            var second = await SendAsync(client, HttpMethod.Post, "/api/v1/debts", Loan(DebtDirection.IOwe, 300m), key);

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            Assert.Single((await client.GetFromJsonAsync<DebtsResponse>("/api/v1/debts", Json))!.IOwe);

            var id = (await first.Content.ReadFromJsonAsync<DebtDetailsResponse>(Json))!.Debt.Id;
            var payment = new DebtPaymentRequest { Date = new DateOnly(2026, 11, 1), Principal = 100m };
            var payKey = Guid.NewGuid();

            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, $"/api/v1/debts/{id}/payments", payment, payKey)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, $"/api/v1/debts/{id}/payments", payment, payKey)).StatusCode);

            var details = (await client.GetFromJsonAsync<DebtDetailsResponse>($"/api/v1/debts/{id}", Json))!;
            Assert.Single(details.Payments);
            Assert.Equal(200m, details.Debt.Outstanding);
        }

        // ---------- Helpers ----------

        private static DebtRequest Loan(DebtDirection direction, decimal amount, DateOnly? due = null) => new()
        {
            Direction = direction,
            Description = direction == DebtDirection.IOwe ? "Car loan" : "Loan to Farai",
            Counterparty = direction == DebtDirection.IOwe ? "CBZ Bank" : "Farai",
            Type = DebtType.PersonalLoan,
            OriginalAmount = amount,
            Currency = Currency.USD,
            StartDate = new DateOnly(2026, 1, 1),
            DueDate = due
        };

        private static async Task<DebtDetailsResponse> CreateAsync(HttpClient client, DebtRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/debts", request, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<DebtDetailsResponse>(Json))!;
        }

        private static async Task<DebtDetailsResponse> PayAsync(HttpClient client, int id, DebtPaymentRequest request)
        {
            var response = await client.PostAsJsonAsync($"/api/v1/debts/{id}/payments", request, Json);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<DebtDetailsResponse>(Json))!;
        }

        private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body, Guid key)
        {
            var message = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Json) };
            message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());

            return client.SendAsync(message);
        }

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
