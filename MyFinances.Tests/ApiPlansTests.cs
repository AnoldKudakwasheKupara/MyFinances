using System.IO.Compression;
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
    /// <summary>The plan through the API the phone uses: versions, the month view, budgets, the report, the download and privacy.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiPlansTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiPlansTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        private static DateOnly MonthStart => Periods.MonthStart(Today);

        [Fact]
        public async Task A_plan_is_saved_from_this_cycle_and_its_saving_is_worked_out()
        {
            var client = await SignedInAsync();
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var church = await CategoryIdAsync(client, "Church and Donations");

            var empty = (await client.GetFromJsonAsync<PlansResponse>("/api/v1/plans", Json))!;
            Assert.Null(empty.Current);
            Assert.False(empty.HasBudgets);
            Assert.False((await MonthAsync(client)).AnyPlan);

            var response = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Name = "Our plan",
                Incomes =
                [
                    new PlanIncomeRequest { Key = "job", Source = "Employer", ExpectedAmount = 1500 },
                    new PlanIncomeRequest { Key = "side", Source = "Side work", ExpectedAmount = 200, IsGuaranteed = false }
                ],
                Lines =
                [
                    new PlanLineRequest { CategoryId = church, Mode = PlanLineMode.PercentOfIncome, Value = 10, SourceKey = "job" },
                    new PlanLineRequest { CategoryId = food, Value = 120, Ceiling = 150 },
                    new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400, Behaviour = PlanLineBehaviour.Fixed }
                ]
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var plan = (await response.Content.ReadFromJsonAsync<PlanResponse>(Json))!;

            Assert.Equal("Our plan", plan.Name);
            Assert.Equal(MonthStart, plan.EffectiveFrom);
            Assert.Equal(Currency.USD, plan.Currency);
            Assert.Equal(1500m, plan.GuaranteedIncome);
            Assert.Equal(670m, plan.PlannedLines);
            Assert.Equal(830m, plan.PlannedSaving);
            Assert.Equal(plan.Incomes[0].Key, plan.Lines[0].SourceKey);
            Assert.Equal(150m, plan.Lines[0].Amount);

            // The month view, through the cycle selector's date.
            var bank = await AccountAsync(client);
            await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = MonthStart, Description = "Groceries", Amount = 130.5m, AccountId = bank, CategoryId = food
            });

            var month = await MonthAsync(client, Today);
            Assert.True(month.HasPlan);
            Assert.Equal(plan.Id, month.PlanId);
            Assert.Equal(130.5m, month.Lines[1].Spent);
            Assert.Equal(PlanLineStatus.Stretch, month.Lines[1].Status);
            Assert.Equal(MonthStart.AddDays(-1), month.Previous);

            var previous = await MonthAsync(client, month.Previous);
            Assert.True(previous.AnyPlan);
            Assert.False(previous.HasPlan);

            // The dashboard carries the cycle in short.
            var dashboard = (await client.GetFromJsonAsync<DashboardResponse>("/api/v1/dashboard", Json))!;
            Assert.NotNull(dashboard.Cycle);
            Assert.Equal(month.LeftToSpend, dashboard.Cycle!.LeftToSpend);
            Assert.Equal(month.Verdict, dashboard.Cycle.Verdict);
        }

        [Fact]
        public async Task A_change_for_the_next_cycle_is_a_new_version_and_past_versions_cannot_change()
        {
            var client = await SignedInAsync();
            var food = await CategoryIdAsync(client, "Food and Groceries");

            var first = await PlanAsync(client, Plan(food, 100));

            var change = Plan(food, 150);
            change.From = PlanStart.NextCycle;
            var next = await PlanAsync(client, change);

            Assert.NotEqual(first.Id, next.Id);
            Assert.Equal(MonthStart.AddMonths(1), next.EffectiveFrom);

            var overview = (await client.GetFromJsonAsync<PlansResponse>("/api/v1/plans", Json))!;
            Assert.Equal(first.Id, overview.Current!.Id);
            Assert.Equal(2, overview.Versions.Count);
            Assert.Equal(MonthStart.AddMonths(1).AddDays(-1), overview.Versions.Single(v => v.Id == first.Id).EffectiveTo);

            Assert.Equal(100m, (await MonthAsync(client, Today)).Lines.Single().Planned);
            Assert.Equal(150m, (await MonthAsync(client, MonthStart.AddMonths(1))).Lines.Single().Planned);

            // Both have not run a past cycle yet, so both can change in place.
            var put = await client.PutAsJsonAsync($"/api/v1/plans/{first.Id}", Plan(food, 110), Json);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal(110m, (await MonthAsync(client, Today)).Lines.Single().Planned);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/plans/{next.Id}")).StatusCode);
            Assert.Equal(110m, (await MonthAsync(client, MonthStart.AddMonths(1))).Lines.Single().Planned);

            var refused = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest { PayDay = 30 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }

        [Fact]
        public async Task Budgets_start_a_plan_once_and_keep_working_for_older_apps()
        {
            var client = await SignedInAsync();
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var fuel = await CategoryIdAsync(client, "Transport and Fuel");

            var budget = await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest { CategoryId = food, Amount = 240, Currency = Currency.USD, StartDate = MonthStart }, Json);
            Assert.Equal(HttpStatusCode.Created, budget.StatusCode);
            await client.PostAsJsonAsync("/api/v1/budgets", new BudgetRequest { CategoryId = fuel, Amount = 600, Period = BudgetPeriod.Yearly, Currency = Currency.USD, StartDate = MonthStart }, Json);

            Assert.True((await client.GetFromJsonAsync<PlansResponse>("/api/v1/plans", Json))!.HasBudgets);

            var made = await client.PostAsync("/api/v1/plans/from-budgets", null);
            Assert.Equal(HttpStatusCode.Created, made.StatusCode);
            var plan = (await made.Content.ReadFromJsonAsync<PlanResponse>(Json))!;

            Assert.Equal(2, plan.Lines.Count);
            Assert.Equal(240m, plan.Lines.Single(l => l.CategoryId == food).Amount);
            Assert.Equal(50m, plan.Lines.Single(l => l.CategoryId == fuel).Amount);
            Assert.Contains("divided by 12", plan.Lines.Single(l => l.CategoryId == fuel).Notes);
            Assert.Null(plan.PlannedSaving);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync("/api/v1/plans/from-budgets", null)).StatusCode);

            // The budgets API carries on as before.
            var budgets = (await client.GetFromJsonAsync<BudgetListResponse>("/api/v1/budgets", Json))!;
            Assert.Equal(2, budgets.Items.Count);
        }

        [Fact]
        public async Task The_plan_vs_actual_report_matches_the_ledger()
        {
            var client = await SignedInAsync();
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var bank = await AccountAsync(client);
            await PlanAsync(client, Plan(food, 100));

            await SaveAsync(client, new TransactionRequest { Type = TransactionType.Expense, Date = MonthStart, Description = "Food", Amount = 40.25m, AccountId = bank, CategoryId = food });
            await SaveAsync(client, new TransactionRequest { Type = TransactionType.Expense, Date = Today, Description = "Film", Amount = 9.99m, AccountId = bank, CategoryId = await CategoryIdAsync(client, "Entertainment") });

            var range = $"from={MonthStart:yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
            var report = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/plan-vs-actual?{range}", Json))!;
            var expenses = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/expenses?{range}", Json))!;

            Assert.Equal(2, report.Rows.Count);
            Assert.Equal(Plans.NotInPlan, report.Rows[1][1].Text);
            Assert.Equal(100m, report.Totals![2].Value);
            Assert.Equal(50.24m, report.Totals[3].Value);
            Assert.Equal(expenses.Totals![2].Value, report.Totals[3].Value);
            Assert.Equal(49.76m, report.Totals[4].Value);
        }

        [Fact]
        public async Task Plans_are_private_and_in_the_data_download()
        {
            var mine = await SignedInAsync();
            var theirs = await SignedInAsync();
            var plan = await PlanAsync(mine, Plan(await CategoryIdAsync(mine, "Food and Groceries"), 100));

            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/plans/{plan.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PutAsJsonAsync($"/api/v1/plans/{plan.Id}", new PlanRequest(), Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/plans/{plan.Id}")).StatusCode);
            Assert.Null((await theirs.GetFromJsonAsync<PlansResponse>("/api/v1/plans", Json))!.Current);
            Assert.False((await MonthAsync(theirs)).AnyPlan);

            // A plan cannot point at someone else's category.
            var foreign = await theirs.PostAsJsonAsync("/api/v1/plans", Plan(plan.Lines[0].CategoryId!.Value, 5), Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, foreign.StatusCode);

            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using var archive = new ZipArchive(new MemoryStream(zip));
            using var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open());
            var plans = json.RootElement.GetProperty("Plans");
            Assert.Equal(1, plans.GetArrayLength());
            Assert.Equal(1, plans[0].GetProperty("Lines").GetArrayLength());
            Assert.Equal(1, plans[0].GetProperty("Incomes").GetArrayLength());
            Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("PlanAdjustments").ValueKind);
        }

        // ---------- Helpers ----------

        private static PlanRequest Plan(int category, decimal amount) => new()
        {
            Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
            Lines = [new PlanLineRequest { CategoryId = category, Value = amount }]
        };

        private static async Task<PlanResponse> PlanAsync(HttpClient client, PlanRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/plans", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PlanResponse>(Json))!;
        }

        private static async Task<PlanMonthResponse> MonthAsync(HttpClient client, DateOnly? date = null) =>
            (await client.GetFromJsonAsync<PlanMonthResponse>("/api/v1/plans/month" + (date == null ? "" : $"?date={date:yyyy-MM-dd}"), Json))!;

        private static async Task<TransactionResponse> SaveAsync(HttpClient client, TransactionRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/transactions", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TransactionResponse>(Json))!;
        }

        private static async Task<int> AccountAsync(HttpClient client)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = "Bank", Type = AccountType.Bank, Currency = Currency.USD, OpeningDate = MonthStart.AddMonths(-1)
            }, Json);

            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }

        private static async Task<int> CategoryIdAsync(HttpClient client, string name) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .Single(c => c.Name == name && c.Kind == CategoryKind.Expense).Id;

        private HttpClient Client() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        private async Task<HttpClient> SignedInAsync()
        {
            var email = $"{Guid.NewGuid():N}@test.local";
            const string password = "Test-password-1";

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { UserName = email, Email = email, FullName = "Test Person" };

                Assert.True((await users.CreateAsync(user, password)).Succeeded);
                await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
            }

            var client = Client();
            var response = await client.PostAsJsonAsync("/api/v1/auth/token", new SignInRequest(email, password), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var tokens = (await response.Content.ReadFromJsonAsync<TokenResponse>(Json))!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            return client;
        }
    }
}
