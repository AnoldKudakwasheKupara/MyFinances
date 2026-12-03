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
    /// <summary>Exchange rates over the app's API.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiExchangeRatesTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiExchangeRatesTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task A_rate_converts_what_had_none_and_can_be_changed_and_removed()
        {
            var client = await SignedInAsync();
            var rands = await AccountAsync(client, "Rands", 1000, Currency.ZAR);
            await ExpenseAsync(client, rands, 180, new DateOnly(2026, 11, 1));

            var before = (await client.GetFromJsonAsync<ExchangeRatesResponse>("/api/v1/exchange-rates", Json))!;
            Assert.Equal(Currency.USD, before.ReportingCurrency);
            Assert.Empty(before.Rates);
            Assert.Equal(1, before.Unconverted);
            Assert.Equal([Currency.ZAR], before.MissingToday);

            var saved = await client.PostAsJsonAsync("/api/v1/exchange-rates", new ExchangeRateRequest
            {
                FromCurrency = Currency.USD,
                ToCurrency = Currency.ZAR,
                Rate = 18,
                EffectiveDate = new DateOnly(2026, 10, 1)
            }, Json);
            Assert.Equal(HttpStatusCode.Created, saved.StatusCode);

            var result = (await saved.Content.ReadFromJsonAsync<ExchangeRateSavedResponse>(Json))!;
            Assert.Equal(1, result.Converted);
            Assert.Contains("1 transaction(s) that had no rate are now converted", result.Message);
            Assert.Equal(0.055556m, result.Rate.Inverse);

            var after = (await client.GetFromJsonAsync<ExchangeRatesResponse>("/api/v1/exchange-rates", Json))!;
            Assert.Equal(0, after.Unconverted);
            Assert.Empty(after.MissingToday);

            // The same pair and day again replaces it, as on the website.
            var again = await client.PostAsJsonAsync("/api/v1/exchange-rates", new ExchangeRateRequest
            {
                FromCurrency = Currency.USD,
                ToCurrency = Currency.ZAR,
                Rate = 18.5m,
                EffectiveDate = new DateOnly(2026, 10, 1)
            }, Json);
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal(18.5m, Assert.Single((await client.GetFromJsonAsync<ExchangeRatesResponse>("/api/v1/exchange-rates", Json))!.Rates).Rate);

            var id = result.Rate.Id;
            var changed = await client.PutAsJsonAsync($"/api/v1/exchange-rates/{id}", new ExchangeRateRequest
            {
                FromCurrency = Currency.USD,
                ToCurrency = Currency.ZAR,
                Rate = 19,
                EffectiveDate = new DateOnly(2026, 9, 1)
            }, Json);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

            var rate = (await client.GetFromJsonAsync<ExchangeRateResponse>($"/api/v1/exchange-rates/{id}", Json))!;
            Assert.Equal(19m, rate.Rate);
            Assert.Equal(new DateOnly(2026, 9, 1), rate.EffectiveDate);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/exchange-rates/{id}")).StatusCode);

            // Conversions already made stay.
            Assert.Equal(0, (await client.GetFromJsonAsync<ExchangeRatesResponse>("/api/v1/exchange-rates", Json))!.Unconverted);
        }

        [Fact]
        public async Task A_rate_to_itself_a_zero_rate_and_a_clash_are_refused()
        {
            var client = await SignedInAsync();

            var same = await client.PostAsJsonAsync("/api/v1/exchange-rates", new ExchangeRateRequest
            {
                FromCurrency = Currency.USD,
                ToCurrency = Currency.USD,
                Rate = 1
            }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
            Assert.Contains("Pick two different currencies.", await same.Content.ReadAsStringAsync());

            var zero = await client.PostAsJsonAsync("/api/v1/exchange-rates", new ExchangeRateRequest
            {
                FromCurrency = Currency.USD,
                ToCurrency = Currency.ZWG,
                Rate = 0
            }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
            Assert.Contains("Enter a rate above zero.", await zero.Content.ReadAsStringAsync());

            var day = new DateOnly(2026, 11, 1);
            var first = await SaveAsync(client, Currency.USD, Currency.ZWG, 26.75m, day);
            var second = await SaveAsync(client, Currency.USD, Currency.ZWG, 27m, day.AddDays(1));

            var clash = await client.PutAsJsonAsync($"/api/v1/exchange-rates/{second}", new ExchangeRateRequest
            {
                FromCurrency = Currency.USD,
                ToCurrency = Currency.ZWG,
                Rate = 27,
                EffectiveDate = day
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, clash.StatusCode);

            var bob = await SignedInAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/v1/exchange-rates/{first}")).StatusCode);
        }

        [Fact]
        public async Task A_rate_sent_twice_with_one_key_is_recorded_once()
        {
            var client = await SignedInAsync();
            var key = Guid.NewGuid();

            for (var i = 0; i < 2; i++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/exchange-rates")
                {
                    Content = JsonContent.Create(new ExchangeRateRequest
                    {
                        FromCurrency = Currency.USD,
                        ToCurrency = Currency.GBP,
                        Rate = 0.79m,
                        EffectiveDate = new DateOnly(2026, 11, 1)
                    }, options: Json)
                };
                message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());

                Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(message)).StatusCode);
            }

            Assert.Single((await client.GetFromJsonAsync<ExchangeRatesResponse>("/api/v1/exchange-rates", Json))!.Rates);
        }

        // ---------- Helpers ----------

        private static async Task<int> SaveAsync(HttpClient client, Currency from, Currency to, decimal rate, DateOnly on)
        {
            var response = await client.PostAsJsonAsync("/api/v1/exchange-rates",
                new ExchangeRateRequest { FromCurrency = from, ToCurrency = to, Rate = rate, EffectiveDate = on }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<ExchangeRateSavedResponse>(Json))!.Rate.Id;
        }

        private static async Task<int> AccountAsync(HttpClient client, string name, decimal opening, Currency currency)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name,
                Currency = currency,
                OpeningBalance = opening,
                OpeningDate = new DateOnly(2026, 1, 1)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }

        private static async Task ExpenseAsync(HttpClient client, int account, decimal amount, DateOnly on)
        {
            var category = (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .First(c => c.Kind == CategoryKind.Expense).Id;

            var response = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Expense,
                Date = on,
                Description = "Shopping",
                Amount = amount,
                AccountId = account,
                CategoryId = category
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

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
    }
}
