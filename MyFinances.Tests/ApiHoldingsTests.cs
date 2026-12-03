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
    /// <summary>Assets &amp; liabilities over the app's API.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiHoldingsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiHoldingsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task Net_worth_counts_accounts_holdings_and_leaves_out_what_has_no_rate()
        {
            var client = await SignedInAsync();
            await AccountAsync(client, "Bank", 1000, Currency.USD);
            await AccountAsync(client, "Rands", 500, Currency.ZAR);

            await CreateAsync(client, "House", HoldingKind.Asset, 50_000);
            await CreateAsync(client, "Store account", HoldingKind.Liability, 300, HoldingCategory.OutstandingDebt);

            var s = (await client.GetFromJsonAsync<NetWorthResponse>("/api/v1/holdings/net-worth", Json))!;

            Assert.Equal(Currency.USD, s.Currency);
            Assert.Equal(51_000m, s.Assets);
            Assert.Equal(300m, s.Liabilities);
            Assert.Equal(50_700m, s.NetWorth);
            Assert.Equal(["Accounts", "Other assets", "Other liabilities"], s.Groups.Select(g => g.Name));
            Assert.True(s.Groups.Single(g => g.Name == "Other liabilities").IsLiability);

            var rands = Assert.Single(s.Unconverted);
            Assert.Equal("Rands", rands.Name);
            Assert.Null(rands.Converted);
            Assert.Equal("account", rands.Source);

            var house = s.Groups.Single(g => g.Name == "Other assets").Lines.Single();
            Assert.Equal("holding", house.Source);
            Assert.NotNull(house.SourceId);
        }

        [Fact]
        public async Task A_holding_is_created_valued_closed_and_deleted()
        {
            var client = await SignedInAsync();
            var created = await CreateAsync(client, "Car", HoldingKind.Asset, 8000, HoldingCategory.Vehicle);
            var id = created.Holding.Id;

            Assert.Equal(8000m, created.Holding.LatestValue);
            Assert.Equal("First valuation", Assert.Single(created.Valuations).Notes);

            var revalued = await client.PostAsJsonAsync($"/api/v1/holdings/{id}/valuations",
                new ValuationRequest { Date = new DateOnly(2026, 6, 1), Value = 7000.456m, Notes = "Dealer's offer" }, Json);
            Assert.Equal(HttpStatusCode.OK, revalued.StatusCode);

            var detail = (await revalued.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!;
            Assert.Equal(7000.46m, detail.Holding.LatestValue);
            Assert.Equal(2, detail.Valuations.Count);
            Assert.Equal(-999.54m, detail.ChangeSinceFirst);

            var edited = await client.PutAsJsonAsync($"/api/v1/holdings/{id}", new HoldingRequest
            {
                Kind = HoldingKind.Asset,
                Name = "Family car",
                Category = HoldingCategory.Vehicle,
                Currency = Currency.USD
            }, Json);
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
            Assert.Equal("Family car", (await edited.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!.Holding.Name);

            var closed = await client.PostAsync($"/api/v1/holdings/{id}/close?closed=true", null);
            Assert.True((await closed.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!.Holding.IsClosed);
            Assert.Empty((await client.GetFromJsonAsync<NetWorthResponse>("/api/v1/holdings/net-worth", Json))!.Groups);

            var reopened = await client.PostAsync($"/api/v1/holdings/{id}/close?closed=false", null);
            Assert.False((await reopened.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!.Holding.IsClosed);

            var first = detail.Valuations.Last().Id;
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/v1/holdings/{id}/valuations/{first}")).StatusCode);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/holdings/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/holdings/{id}")).StatusCode);
        }

        [Fact]
        public async Task The_last_valuation_and_a_holding_without_a_value_are_refused()
        {
            var client = await SignedInAsync();

            var noValue = await client.PostAsJsonAsync("/api/v1/holdings", new HoldingRequest { Name = "House" }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, noValue.StatusCode);
            Assert.Contains("Enter what it is worth today.", await noValue.Content.ReadAsStringAsync());

            var negative = await client.PostAsJsonAsync($"/api/v1/holdings",
                new HoldingRequest { Name = "House", Value = -5 }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

            var created = await CreateAsync(client, "TV", HoldingKind.Asset, 400, HoldingCategory.Electronics);
            var only = Assert.Single(created.Valuations).Id;

            var last = await client.DeleteAsync($"/api/v1/holdings/{created.Holding.Id}/valuations/{only}");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, last.StatusCode);
            Assert.Contains("Keep at least one valuation", await last.Content.ReadAsStringAsync());

            var bob = await SignedInAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/v1/holdings/{created.Holding.Id}")).StatusCode);
            Assert.Empty((await bob.GetFromJsonAsync<List<HoldingResponse>>("/api/v1/holdings", Json))!);
        }

        [Fact]
        public async Task A_holding_sent_twice_with_one_key_is_added_once()
        {
            var client = await SignedInAsync();
            var key = Guid.NewGuid();

            for (var i = 0; i < 2; i++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/holdings")
                {
                    Content = JsonContent.Create(new HoldingRequest { Name = "Plot", Value = 9000 }, options: Json)
                };
                message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());

                Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(message)).StatusCode);
            }

            Assert.Single((await client.GetFromJsonAsync<List<HoldingResponse>>("/api/v1/holdings", Json))!);
        }

        // ---------- Helpers ----------

        private static async Task<HoldingDetailResponse> CreateAsync(HttpClient client, string name, HoldingKind kind, decimal value, HoldingCategory? category = null)
        {
            var response = await client.PostAsJsonAsync("/api/v1/holdings", new HoldingRequest
            {
                Kind = kind,
                Name = name,
                Category = category ?? (kind == HoldingKind.Asset ? HoldingCategory.Property : HoldingCategory.Loan),
                Currency = Currency.USD,
                Value = value,
                ValuedOn = new DateOnly(2026, 1, 1)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!;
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
