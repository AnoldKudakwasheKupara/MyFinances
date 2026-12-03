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
    /// <summary>The app's budgets, called over HTTP as the Android app calls them.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiBudgetsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiBudgetsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => DateOnly.FromDateTime(Clock.Now);

        private static DateOnly ThisMonth => new(Today.Year, Today.Month, 1);

        [Fact]
        public async Task A_budget_shows_this_period_s_spending_and_its_history()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 1000);
            var groceries = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense);

            var created = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest
            {
                CategoryId = groceries.Id,
                Amount = 200,
                Currency = Currency.USD,
                StartDate = ThisMonth.AddMonths(-2)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var budget = (await created.Content.ReadFromJsonAsync<BudgetDetailResponse>(Json))!;
            Assert.Equal(groceries.Name, budget.Budget.Name);

            await ExpenseAsync(client, bank, groceries.Id, 170, ThisMonth);
            await ExpenseAsync(client, bank, groceries.Id, 50, ThisMonth.AddMonths(-1));

            var list = (await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!;
            var status = Assert.Single(list.Items);

            Assert.True(list.AnyBudgets);
            Assert.Equal(80, list.WarningPercent);
            Assert.Equal(100, list.LimitPercent);
            Assert.True(status.Running);
            Assert.Equal(170m, status.Period.Spent);
            Assert.Equal(30m, status.Period.Remaining);
            Assert.Equal(85m, status.Period.Percent);
            Assert.Equal(BudgetState.Warning, status.Period.State);
            Assert.Equal(ThisMonth, status.Period.From);

            var detail = (await client.GetFromJsonAsync<BudgetDetailResponse>($"/api/v1/budgets/{budget.Budget.Id}", Json))!;

            Assert.Equal(3, detail.History.Count);
            Assert.Equal(170m, detail.History[0].Spent);
            Assert.Equal(50m, detail.History[1].Spent);
            Assert.Equal(BudgetState.OnTrack, detail.History[1].State);

            // Another month can be looked back on.
            var last = (await client.GetFromJsonAsync<BudgetListResponse>($"/api/v1/budgets?month={ThisMonth.AddMonths(-1):yyyy-MM}", Json))!;
            Assert.Equal(50m, Assert.Single(last.Items).Period.Spent);
        }

        [Fact]
        public async Task A_budget_can_be_changed_and_deleted()
        {
            var client = await SignedInAsync();
            var category = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense);
            var id = await BudgetAsync(client, category.Id, 300);

            var updated = await client.PutAsJsonAsync($"/api/v1/budgets/{id}", new BudgetRequest
            {
                Name = "Food",
                CategoryId = category.Id,
                Period = BudgetPeriod.Quarterly,
                Amount = 900,
                Currency = Currency.USD,
                StartDate = ThisMonth,
                Notes = "Family of four"
            }, Json);

            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            var b = (await updated.Content.ReadFromJsonAsync<BudgetDetailResponse>(Json))!.Budget;
            Assert.Equal("Food", b.Name);
            Assert.Equal(BudgetPeriod.Quarterly, b.Period);
            Assert.Equal(900m, b.Amount);
            Assert.Equal("Family of four", b.Notes);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/budgets/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/budgets/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/budgets/{id}")).StatusCode);
            Assert.False((await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!.AnyBudgets);
        }

        [Fact]
        public async Task Budgets_are_refused_as_on_the_website()
        {
            var client = await SignedInAsync();
            var categories = await CategoriesAsync(client);
            var income = categories.First(c => c.Kind == CategoryKind.Income);
            var expense = categories.First(c => c.Kind == CategoryKind.Expense);

            var onIncome = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest { CategoryId = income.Id, Amount = 100 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, onIncome.StatusCode);
            Assert.Equal("Budgets are set on an expense category.",
                (await onIncome.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("title").GetString());

            var backwards = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest
            {
                CategoryId = expense.Id,
                Amount = 100,
                StartDate = ThisMonth,
                EndDate = ThisMonth.AddDays(-1)
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, backwards.StatusCode);

            var nothing = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest { CategoryId = expense.Id, Amount = 0 }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, nothing.StatusCode);

            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/v1/budgets/999999",
                new BudgetRequest { CategoryId = expense.Id, Amount = 10 }, Json)).StatusCode);

            Assert.False((await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!.AnyBudgets);
        }

        [Fact]
        public async Task Ended_budgets_are_listed_only_when_asked_for()
        {
            var client = await SignedInAsync();
            var category = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense);

            var response = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest
            {
                Name = "Old one",
                CategoryId = category.Id,
                Amount = 50,
                StartDate = ThisMonth.AddMonths(-6),
                EndDate = ThisMonth.AddMonths(-3)
            }, Json);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            var running = (await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!;
            Assert.Empty(running.Items);
            Assert.True(running.AnyBudgets);

            var all = (await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets?includeEnded=true", Json))!;
            Assert.False(Assert.Single(all.Items).Running);
        }

        [Fact]
        public async Task A_budget_sent_twice_with_one_key_is_made_once()
        {
            var client = await SignedInAsync();
            var category = (await CategoriesAsync(client)).First(c => c.Kind == CategoryKind.Expense);
            var key = Guid.NewGuid();

            async Task<HttpResponseMessage> SendAsync()
            {
                var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/budgets")
                {
                    Content = JsonContent.Create(new BudgetRequest { CategoryId = category.Id, Amount = 120 }, options: Json)
                };
                message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());
                return await client.SendAsync(message);
            }

            var first = await SendAsync();
            var second = await SendAsync();

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.Equal(first.StatusCode, second.StatusCode);
            Assert.Equal(
                (await first.Content.ReadFromJsonAsync<BudgetDetailResponse>(Json))!.Budget.Id,
                (await second.Content.ReadFromJsonAsync<BudgetDetailResponse>(Json))!.Budget.Id);

            Assert.Single((await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!.Items);
        }

        [Fact]
        public async Task Someone_else_s_budget_is_not_found()
        {
            var alice = await SignedInAsync();
            var category = (await CategoriesAsync(alice)).First(c => c.Kind == CategoryKind.Expense);
            var id = await BudgetAsync(alice, category.Id, 100);

            var bob = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/v1/budgets/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/v1/budgets/{id}")).StatusCode);
            Assert.Empty((await bob.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!.Items);
        }

        // ---------- Helpers ----------

        private static async Task<int> BudgetAsync(HttpClient client, int categoryId, decimal amount)
        {
            var response = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest
            {
                CategoryId = categoryId,
                Amount = amount,
                Currency = Currency.USD
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<BudgetDetailResponse>(Json))!.Budget.Id;
        }

        private static async Task ExpenseAsync(HttpClient client, int account, int category, decimal amount, DateOnly on)
        {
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

        private static async Task<int> AccountAsync(HttpClient client, string name, decimal opening)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name,
                OpeningBalance = opening,
                OpeningDate = new DateOnly(2020, 1, 1)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }

        private static async Task<List<CategoryResponse>> CategoriesAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!;
    }
}
