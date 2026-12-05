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
    /// Savings and goal timelines through the API the phone uses: the Save
    /// view, ordered goals, kinds kept for older apps, the payday transfer
    /// confirmed through bills, extra income, the note after an expense,
    /// privacy, the data download and closing an account.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiSavingsTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiSavingsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task Goals_come_in_order_with_dates_and_an_older_app_keeps_their_kind()
        {
            var (client, _) = await SignedInAsync();
            await PlanAsync(client, 1000, 400);

            var car = await GoalAsync(client, new GoalRequest { Name = "Car", TargetAmount = 1200 });
            var fees = await GoalAsync(client, new GoalRequest { Name = "School fees", TargetAmount = 600, Kind = GoalKind.SinkingFund, DueDate = Today.AddMonths(3), Icon = "mortarboard" });
            var fund = await GoalAsync(client, new GoalRequest { Name = "Emergency", TargetAmount = 1800, Kind = GoalKind.Emergency });

            var list = (await client.GetFromJsonAsync<List<GoalResponse>>("/api/v1/goals", Json))!;
            Assert.Equal([fund.Id, car.Id, fees.Id], list.Select(g => g.Id));
            Assert.Equal(GoalKind.SinkingFund, list[2].Kind);
            Assert.Equal("mortarboard", list[2].Icon);
            Assert.Equal(200m, list[2].MonthlySetAside);
            Assert.Equal(3, list[0].CoverMonths);

            // 600 planned, 200 for the sinking fund: 400 a month reaches the emergency fund in 4.5 months, then the car.
            Assert.Equal(4.5m, list[0].Timeline!.PlanMonths);
            Assert.Equal(7.5m, list[1].Timeline!.PlanMonths);
            Assert.Equal("Not enough history yet", list[1].Timeline!.PaceText);

            // An older app sends no kind, due date or cover: they stay as they were.
            var update = await client.PutAsJsonAsync($"/api/v1/goals/{fees.Id}", new GoalRequest { Name = "School fees", TargetAmount = 650, Icon = "mortarboard" }, Json);
            Assert.True(update.IsSuccessStatusCode, await update.Content.ReadAsStringAsync());
            var detail = (await update.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!;
            Assert.Equal(GoalKind.SinkingFund, detail.Goal.Kind);
            Assert.Equal(Today.AddMonths(3), detail.Goal.DueDate);
            Assert.Equal(600m, detail.TargetChanges!.Single().OldTarget);

            // A new order.
            var ordered = await client.PutAsJsonAsync("/api/v1/goals/order", new GoalOrderRequest { Ids = [car.Id] }, Json);
            Assert.Equal(HttpStatusCode.OK, ordered.StatusCode);
            Assert.Equal(car.Id, (await ordered.Content.ReadFromJsonAsync<List<GoalResponse>>(Json))![0].Id);

            // Pause and resume.
            var paused = await client.PostAsync($"/api/v1/goals/{car.Id}/pause", null);
            Assert.Equal(GoalStatus.Paused, (await paused.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal.Status);
            var resumed = await client.PostAsync($"/api/v1/goals/{car.Id}/resume", null);
            Assert.Equal(GoalStatus.Active, (await resumed.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal.Status);

            Assert.Equal(7, (await client.GetFromJsonAsync<List<SinkingFundTemplate>>("/api/v1/goals/templates", Json))!.Count);
        }

        [Fact]
        public async Task A_payday_transfer_is_a_bill_that_waits_and_one_tap_puts_the_money_towards_the_goal()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", AccountType.Bank, 1000);
            var savings = await AccountAsync(client, "Savings", AccountType.Savings, 0);
            var house = await GoalAsync(client, new GoalRequest { Name = "House", TargetAmount = 5000, AccountId = savings });

            var set = await client.PutAsJsonAsync($"/api/v1/goals/{house.Id}/payday",
                new PaydayTransferRequest { Amount = 250, FromAccountId = bank, NextDueDate = Today }, Json);
            Assert.True(set.IsSuccessStatusCode, await set.Content.ReadAsStringAsync());
            var billId = (await set.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal.PaydayBillId!.Value;

            // It shows with the bills, for the goal, and on the Save view as due; nothing has moved.
            var bill = (await client.GetFromJsonAsync<List<BillResponse>>("/api/v1/bills", Json))!.Single(b => b.Id == billId);
            Assert.Equal(house.Id, bill.GoalId);
            Assert.Equal("House", bill.GoalName);
            var view = (await client.GetFromJsonAsync<SavingsResponse>("/api/v1/savings", Json))!;
            Assert.True(view.Transfers.Single().IsDue);
            Assert.Equal(0m, view.Goals.Single().Saved);

            var paid = await client.PostAsJsonAsync($"/api/v1/bills/{billId}/pay",
                new BillPaymentRequest { DueDate = Today, PaidDate = Today, Amount = 250 }, Json);
            Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync());

            var goal = (await client.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{house.Id}", Json))!;
            Assert.Equal(250m, goal.Goal.Saved);
            Assert.True(goal.Contributions.Single().MovedMoney);
            Assert.False((await client.GetFromJsonAsync<SavingsResponse>("/api/v1/savings", Json))!.Transfers.Single().IsDue);
        }

        [Fact]
        public async Task The_note_after_an_expense_names_the_line_and_the_days_and_extra_income_can_be_placed()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", AccountType.Bank, 0);
            var family = await CategoryIdAsync(client, "Family Support");

            var plan = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1500 }],
                Lines =
                [
                    new PlanLineRequest { Group = CategoryGroup.Needs, Value = 830, Behaviour = PlanLineBehaviour.Fixed },
                    new PlanLineRequest { CategoryId = family, Value = 100, Ceiling = 160, Behaviour = PlanLineBehaviour.Lumpy }
                ]
            }, Json);
            Assert.True(plan.IsSuccessStatusCode, await plan.Content.ReadAsStringAsync());
            await GoalAsync(client, new GoalRequest { Name = "Goal A", TargetAmount = 3000 });

            var clientId = Guid.NewGuid();
            await SaveAsync(client, new TransactionRequest
            {
                ClientId = clientId, Type = TransactionType.Expense, Date = Today, Description = "Gogo", Amount = 160, AccountId = bank, CategoryId = family
            });

            var effect = (await client.GetFromJsonAsync<PlanEntryEffect>($"/api/v1/plans/effect?clientId={clientId}", Json))!;
            Assert.Equal("Family Support is $60.00 above plan, within its ceiling. This delays Goal A by about 3 days.", effect.Text);

            // Extra income: a bonus from someone the plan does not count on.
            await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Income, Date = Today, Description = "Bonus", Amount = 200, AccountId = bank,
                CategoryId = await CategoryIdAsync(client, "Other Income", CategoryKind.Income), Counterparty = "Side job"
            });

            var view = (await client.GetFromJsonAsync<SavingsResponse>("/api/v1/savings", Json))!;
            Assert.Equal(200m, view.Extra!.Available);

            var placed = await client.PostAsJsonAsync("/api/v1/savings/allocations", new IncomeAllocationRequest { GoalId = view.Goals.Single().Id, Amount = 120 }, Json);
            Assert.True(placed.IsSuccessStatusCode, await placed.Content.ReadAsStringAsync());
            var after = (await placed.Content.ReadFromJsonAsync<SavingsResponse>(Json))!;
            Assert.Equal(80m, after.Extra!.Available);
            Assert.Equal(120m, after.Goals.Single().Saved);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/savings/allocations/{after.Extra.Allocations.Single().Id}")).StatusCode);
            Assert.Equal(0m, (await client.GetFromJsonAsync<SavingsResponse>("/api/v1/savings", Json))!.Goals.Single().Saved);
        }

        [Fact]
        public async Task Savings_records_are_private_in_the_download_and_go_when_the_account_closes()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();
            var bank = await AccountAsync(mine, "Bank", AccountType.Bank, 0);
            await PlanAsync(mine, 1000, 400);

            var goal = await GoalAsync(mine, new GoalRequest { Name = "Holiday", TargetAmount = 1000 });
            await mine.PutAsJsonAsync($"/api/v1/goals/{goal.Id}", new GoalRequest { Name = "Holiday", TargetAmount = 1200 }, Json);
            await mine.PutAsJsonAsync($"/api/v1/goals/{goal.Id}/payday", new PaydayTransferRequest { Amount = 100, NextDueDate = Today.AddDays(3) }, Json);
            await SaveAsync(mine, new TransactionRequest
            {
                Type = TransactionType.Income, Date = Today, Description = "Gift", Amount = 50, AccountId = bank,
                CategoryId = await CategoryIdAsync(mine, "Gifts Received", CategoryKind.Income)
            });
            var placed = await mine.PostAsJsonAsync("/api/v1/savings/allocations", new IncomeAllocationRequest { GoalId = goal.Id, Amount = 50 }, Json);
            Assert.True(placed.IsSuccessStatusCode, await placed.Content.ReadAsStringAsync());
            var allocation = (await placed.Content.ReadFromJsonAsync<SavingsResponse>(Json))!.Extra!.Allocations.Single().Id;

            // Nobody else can see or touch them.
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/goals/{goal.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsync($"/api/v1/goals/{goal.Id}/pause", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PutAsJsonAsync($"/api/v1/goals/{goal.Id}/payday", new PaydayTransferRequest { Amount = 1, NextDueDate = Today }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await theirs.PutAsJsonAsync("/api/v1/goals/order", new GoalOrderRequest { Ids = [goal.Id] }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/savings/allocations/{allocation}")).StatusCode);
            Assert.Empty((await theirs.GetFromJsonAsync<SavingsResponse>("/api/v1/savings", Json))!.Goals);
            Assert.Empty((await theirs.GetFromJsonAsync<List<BillResponse>>("/api/v1/bills", Json))!);

            // The download has them.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            using (var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open()))
            {
                var root = json.RootElement;
                Assert.Equal(1, root.GetProperty("GoalTargetChanges").GetArrayLength());
                Assert.Equal(1000m, root.GetProperty("GoalTargetChanges")[0].GetProperty("OldTarget").GetDecimal());
                Assert.Equal(1, root.GetProperty("ExtraIncomeAllocations").GetArrayLength());
                var saved = root.GetProperty("SavingsGoals")[0];
                Assert.Equal(0, saved.GetProperty("Order").GetInt32());
                Assert.True(saved.TryGetProperty("Kind", out _));
                Assert.True(saved.TryGetProperty("ReviewedOn", out _));
                Assert.Equal(goal.Id, root.GetProperty("Bills")[0].GetProperty("GoalId").GetInt32());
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
                Assert.False(await context.SavingsGoals.IgnoreQueryFilters().AnyAsync(g => g.UserId == userId));
                Assert.False(await context.GoalTargetChanges.IgnoreQueryFilters().AnyAsync(c => c.UserId == userId));
                Assert.False(await context.IncomeAllocations.IgnoreQueryFilters().AnyAsync(a => a.UserId == userId));
                Assert.False(await context.Bills.IgnoreQueryFilters().AnyAsync(b => b.UserId == userId));
            }
        }

        // ---------- Helpers ----------

        private static async Task PlanAsync(HttpClient client, decimal income, decimal needs)
        {
            var categories = await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json);
            var response = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = income }],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = needs }]
            }, Json);

            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        private static async Task<GoalResponse> GoalAsync(HttpClient client, GoalRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/goals", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal;
        }

        private static async Task<TransactionResponse> SaveAsync(HttpClient client, TransactionRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/transactions", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TransactionResponse>(Json))!;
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

        private static async Task<int> CategoryIdAsync(HttpClient client, string name, CategoryKind kind = CategoryKind.Expense) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .Single(c => c.Name == name && c.Kind == kind).Id;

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
