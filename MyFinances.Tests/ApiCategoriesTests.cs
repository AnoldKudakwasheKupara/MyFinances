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
    /// <summary>Managing categories over the app's API.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiCategoriesTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiCategoriesTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task A_category_is_added_changed_deactivated_and_deleted()
        {
            var client = await SignedInAsync();

            var created = await client.PostAsJsonAsync("/api/v1/categories",
                new CategoryRequest { Name = " Pets ", Kind = CategoryKind.Expense, Icon = "paw" }, Json);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var pets = (await created.Content.ReadFromJsonAsync<CategoryResponse>(Json))!;
            Assert.Equal("Pets", pets.Name);
            Assert.Equal("paw", pets.Icon);

            var changed = await client.PutAsJsonAsync($"/api/v1/categories/{pets.Id}",
                new CategoryRequest { Name = "Pet care", Kind = CategoryKind.Expense, Icon = "heart" }, Json);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Equal("Pet care", (await changed.Content.ReadFromJsonAsync<CategoryResponse>(Json))!.Name);

            var off = await client.PostAsync($"/api/v1/categories/{pets.Id}/active?active=false", null);
            Assert.False((await off.Content.ReadFromJsonAsync<CategoryResponse>(Json))!.IsActive);

            var row = (await client.GetFromJsonAsync<List<CategoryRowResponse>>("/api/v1/categories/manage", Json))!
                .Single(r => r.Id == pets.Id);
            Assert.False(row.IsActive);
            Assert.Equal(0, row.TransactionCount);

            Assert.Contains("paw", (await client.GetFromJsonAsync<List<string>>("/api/v1/categories/icons", Json))!);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/categories/{pets.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/categories/{pets.Id}")).StatusCode);
        }

        [Fact]
        public async Task Clashes_unknown_icons_and_deleting_one_in_use_are_refused()
        {
            var client = await SignedInAsync();
            var groceries = (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .First(c => c.Kind == CategoryKind.Expense);

            var clash = await client.PostAsJsonAsync("/api/v1/categories",
                new CategoryRequest { Name = groceries.Name.ToUpper(), Kind = CategoryKind.Expense }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, clash.StatusCode);
            Assert.Contains("already an expense category", await clash.Content.ReadAsStringAsync());

            var icon = await client.PostAsJsonAsync("/api/v1/categories",
                new CategoryRequest { Name = "Odd", Kind = CategoryKind.Expense, Icon = "rocket" }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, icon.StatusCode);
            Assert.Contains("Pick an icon from the list.", await icon.Content.ReadAsStringAsync());

            var noName = await client.PostAsJsonAsync("/api/v1/categories", new CategoryRequest { Name = "" }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);

            // Used by a transaction: it can only be deactivated, and keeps its kind.
            var bank = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = "Bank",
                OpeningBalance = 100,
                OpeningDate = new DateOnly(2026, 1, 1)
            }, Json);
            var bankId = (await bank.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;

            var spent = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Expense,
                Date = new DateOnly(2026, 11, 1),
                Description = "Bread",
                Amount = 5,
                AccountId = bankId,
                CategoryId = groceries.Id
            }, Json);
            Assert.Equal(HttpStatusCode.Created, spent.StatusCode);

            var delete = await client.DeleteAsync($"/api/v1/categories/{groceries.Id}");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, delete.StatusCode);
            Assert.Contains("can only be deactivated", await delete.Content.ReadAsStringAsync());

            var switchKind = await client.PutAsJsonAsync($"/api/v1/categories/{groceries.Id}",
                new CategoryRequest { Name = groceries.Name, Kind = CategoryKind.Income, Icon = groceries.Icon }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, switchKind.StatusCode);

            var row = (await client.GetFromJsonAsync<List<CategoryRowResponse>>("/api/v1/categories/manage", Json))!
                .Single(r => r.Id == groceries.Id);
            Assert.Equal(1, row.TransactionCount);

            var bob = await SignedInAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/v1/categories/{groceries.Id}")).StatusCode);
        }

        [Fact]
        public async Task A_category_sent_twice_with_one_key_is_added_once()
        {
            var client = await SignedInAsync();
            var key = Guid.NewGuid();

            for (var i = 0; i < 2; i++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/categories")
                {
                    Content = JsonContent.Create(new CategoryRequest { Name = "Hobbies", Kind = CategoryKind.Expense, Icon = "music-note" }, options: Json)
                };
                message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());

                Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(message)).StatusCode);
            }

            Assert.Single((await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!, c => c.Name == "Hobbies");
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
