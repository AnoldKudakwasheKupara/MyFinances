using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The starting position, covers and money coming in through the API
    /// the phone uses: older apps keep what they do not send, nobody sees
    /// anyone else's covers or starting position, the data download has
    /// the new tables and closing an account takes them with it.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiStartAndCoverTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiStartAndCoverTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task An_older_app_that_sends_no_kind_frequency_or_lowest_amount_keeps_what_the_plan_had()
        {
            var (client, _) = await SignedInAsync();

            var first = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes =
                [
                    new PlanIncomeRequest { Source = "Shop", Kind = IncomeKind.Business, HowOften = IncomeFrequency.Fortnightly, ExpectedAmount = 1000, LowestUsualAmount = 600 },
                    new PlanIncomeRequest { Source = "Gran", Kind = IncomeKind.Support, IsGuaranteed = false, ExpectedAmount = 50 }
                ],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 500 }]
            }, Json);
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
            var plan = (await first.Content.ReadFromJsonAsync<PlanResponse>(Json))!;
            var shop = plan.Incomes.Single(i => i.Source == "Shop");

            // Older apps see the nearest frequency they know, and the real one beside it.
            Assert.Equal(Frequency.Weekly, shop.Frequency);
            Assert.Equal(IncomeFrequency.Fortnightly, shop.HowOften);
            Assert.Equal(1300m, shop.Monthly);                   // 600 × 26 ÷ 12
            Assert.Equal(1300m, plan.GuaranteedIncome);

            // An older app saves the plan back with only the fields it knows.
            var old = await client.PutAsJsonAsync($"/api/v1/plans/{plan.Id}", new PlanRequest
            {
                Incomes =
                [
                    new PlanIncomeRequest { CounterpartyId = shop.CounterpartyId, Frequency = Frequency.Weekly, ExpectedAmount = 1000 },
                    new PlanIncomeRequest { Source = "Gran", Frequency = Frequency.Monthly, IsGuaranteed = false, ExpectedAmount = 60 }
                ],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 500 }]
            }, Json);
            Assert.True(old.IsSuccessStatusCode, await old.Content.ReadAsStringAsync());
            var kept = (await old.Content.ReadFromJsonAsync<PlanResponse>(Json))!.Incomes.ToDictionary(i => i.Source);
            Assert.Equal(IncomeKind.Business, kept["Shop"].Kind);
            Assert.Equal(IncomeFrequency.Fortnightly, kept["Shop"].HowOften);
            Assert.Equal(600m, kept["Shop"].LowestUsualAmount);
            Assert.Equal(IncomeKind.Support, kept["Gran"].Kind);
            Assert.Equal(60m, kept["Gran"].ExpectedAmount);

            // When the older app does change the frequency, the change is kept.
            var changed = await client.PutAsJsonAsync($"/api/v1/plans/{plan.Id}", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { CounterpartyId = shop.CounterpartyId, Frequency = Frequency.Monthly, ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 500 }]
            }, Json);
            var monthly = (await changed.Content.ReadFromJsonAsync<PlanResponse>(Json))!.Incomes.Single();
            Assert.Equal(IncomeFrequency.Monthly, monthly.HowOften);
            Assert.Equal(600m, monthly.LowestUsualAmount);

            // A holding's amount put in is kept by an app that does not send it.
            var created = await client.PostAsJsonAsync("/api/v1/holdings", new HoldingRequest
            {
                Name = "Shares", Category = HoldingCategory.Investment, Value = 500, AmountPutIn = 400
            }, Json);
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
            var holding = (await created.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!.Holding;
            Assert.Equal(400m, holding.AmountPutIn);
            var renamed = await client.PutAsJsonAsync($"/api/v1/holdings/{holding.Id}", new HoldingRequest { Name = "My shares", Category = HoldingCategory.Investment }, Json);
            Assert.Equal(400m, (await renamed.Content.ReadFromJsonAsync<HoldingDetailResponse>(Json))!.Holding.AmountPutIn);

            Assert.Equal(8, (await client.GetFromJsonAsync<List<IncomeKindInfo>>("/api/v1/plans/income-kinds", Json))!.Count);
        }

        [Fact]
        public async Task Covers_and_the_starting_position_are_private_downloaded_and_closed_with_the_account()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();

            var bank = await AccountAsync(mine, "Bank", AccountType.Bank, 2000);
            var savings = await AccountAsync(mine, "Savings", AccountType.Savings, 1000);
            var food = (await mine.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .Single(c => c.Name == "Food and Groceries" && c.Kind == CategoryKind.Expense).Id;

            var plan = await mine.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", Kind = IncomeKind.Job, ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { CategoryId = food, Value = 300, Behaviour = PlanLineBehaviour.Lumpy }]
            }, Json);
            Assert.True(plan.IsSuccessStatusCode, await plan.Content.ReadAsStringAsync());

            var fund = await GoalAsync(mine, new GoalRequest { Name = "Emergency fund", TargetAmount = 3000, Kind = GoalKind.Emergency });

            // The starting position: records start today, 500 already saved in the savings account.
            var start = await mine.PutAsJsonAsync("/api/v1/start", new StartingPositionRequest
            {
                LedgerStart = Today,
                Goals = [new StartGoalRequest { GoalId = fund.Id, AlreadySaved = 500, AccountId = savings }]
            }, Json);
            Assert.True(start.IsSuccessStatusCode, await start.Content.ReadAsStringAsync());
            var position = (await start.Content.ReadFromJsonAsync<StartingPositionSaved>(Json))!.Position;
            Assert.Equal(Today, position.LedgerStart);
            Assert.Equal(500m, position.Earmarks.Single(e => e.AccountId == savings).Earmarked);
            Assert.Equal(500m, position.Earmarks.Single(e => e.AccountId == savings).NotSetAside);

            // Too much for the account is refused.
            var tooMuch = await mine.PutAsJsonAsync("/api/v1/start", new StartingPositionRequest
            {
                Goals = [new StartGoalRequest { GoalId = fund.Id, AlreadySaved = 1500, AccountId = savings }]
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.StatusCode);

            // An expense past its line, the offer after saving, and a cover from the emergency fund.
            var spent = await mine.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Groceries", Amount = 350, AccountId = bank, CategoryId = food
            }, Json);
            Assert.True(spent.IsSuccessStatusCode, await spent.Content.ReadAsStringAsync());
            var entry = (await spent.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.Id;

            var effect = (await mine.GetFromJsonAsync<PlanEntryEffect>($"/api/v1/plans/effect?transactionId={entry}", Json))!;
            Assert.Equal(50m, effect.Cover!.Extra);
            Assert.Equal(fund.Id, effect.Cover.Emergency!.GoalId);

            var covered = await mine.PostAsJsonAsync("/api/v1/plans/cover", new CoverRequest { TransactionId = entry, Choice = CoverChoice.EmergencyFund }, Json);
            Assert.True(covered.IsSuccessStatusCode, await covered.Content.ReadAsStringAsync());
            var done = (await covered.Content.ReadFromJsonAsync<CoverDone>(Json))!;
            var drawdown = done.Drawdown!;
            Assert.Equal(0m, done.Offer!.Extra);

            var goal = (await mine.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{fund.Id}", Json))!;
            Assert.Equal(450m, goal.Goal.Saved);
            Assert.Single(goal.Drawdowns!);
            Assert.Contains(goal.Contributions, c => c.IsOpening && c.Amount == 500);
            Assert.Contains(goal.Contributions, c => c.DrawdownId == drawdown.Id && c.Amount == -50);

            var month = (await mine.GetFromJsonAsync<PlanMonthResponse>("/api/v1/plans/month", Json))!;
            Assert.Equal("On track, with $50.00 drawn from savings", month.VerdictText);

            // Nobody else can see, repay or take back the cover, or cover the entry themselves.
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/plans/cover?transactionId={entry}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsync($"/api/v1/plans/cover/{drawdown.Id}/repay", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/plans/cover/{drawdown.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await theirs.PostAsJsonAsync("/api/v1/plans/cover", new CoverRequest { TransactionId = entry, Choice = CoverChoice.NextCycle }, Json)).StatusCode);
            var other = (await theirs.GetFromJsonAsync<StartingPositionResponse>("/api/v1/start", Json))!;
            Assert.Null(other.LedgerStart);
            Assert.Empty(other.Goals);
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await theirs.PutAsJsonAsync("/api/v1/start", new StartingPositionRequest { Goals = [new StartGoalRequest { GoalId = fund.Id, AlreadySaved = 1 }] }, Json)).StatusCode);

            // Put it back, through the API.
            var repaid = await mine.PostAsync($"/api/v1/plans/cover/{drawdown.Id}/repay", null);
            Assert.True(repaid.IsSuccessStatusCode, await repaid.Content.ReadAsStringAsync());
            Assert.Equal(500m, (await mine.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{fund.Id}", Json))!.Goal.Saved);

            // The download has them.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            using (var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open()))
            {
                var root = json.RootElement;
                var row = Assert.Single(root.GetProperty("Drawdowns").EnumerateArray());
                Assert.Equal("Goal", row.GetProperty("Source").GetString());
                Assert.Equal(50m, row.GetProperty("Amount").GetDecimal());
                Assert.True(row.TryGetProperty("RepaidOn", out var on) && on.ValueKind == JsonValueKind.String);
                Assert.Equal(Today.ToString("yyyy-MM-dd"), root.GetProperty("Settings").GetProperty("LedgerStartDate").GetString());
                Assert.Contains(root.GetProperty("SavingsGoals")[0].GetProperty("Contributions").EnumerateArray(), c => c.GetProperty("IsOpening").GetBoolean());
                Assert.Equal("Job", root.GetProperty("Plans")[0].GetProperty("Incomes")[0].GetProperty("Kind").GetString());
            }

            // Closing the account takes them with it.
            int userId;
            using (var scope = _factory.Services.CreateScope())
                userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;

            var closed = await mine.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.False(await context.Drawdowns.IgnoreQueryFilters().AnyAsync(d => d.UserId == userId));
                Assert.False(await context.GoalContributions.IgnoreQueryFilters().AnyAsync(c => c.UserId == userId));
                Assert.False(await context.PlanIncomes.IgnoreQueryFilters().AnyAsync(i => i.UserId == userId));
            }
        }

        // ---------- Helpers ----------

        private static async Task<GoalResponse> GoalAsync(HttpClient client, GoalRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/goals", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal;
        }

        private static async Task<int> AccountAsync(HttpClient client, string name, AccountType type, decimal opening)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name, Type = type, Currency = Currency.USD, OpeningBalance = opening, OpeningDate = Periods.MonthStart(Today).AddMonths(-1)
            }, Json);

            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }

        private async Task<(HttpClient Client, string Email)> SignedInAsync()
        {
            var email = $"{Guid.NewGuid():N}@test.local";

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { UserName = email, Email = email, FullName = "Test Person" };

                Assert.True((await users.CreateAsync(user, Password)).Succeeded);
                await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
            }

            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var response = await client.PostAsJsonAsync("/api/v1/auth/token", new SignInRequest(email, Password), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var tokens = (await response.Content.ReadFromJsonAsync<TokenResponse>(Json))!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            return (client, email);
        }
    }
}
