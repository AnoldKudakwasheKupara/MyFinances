using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
    /// Phase 7 through the API the phone uses: the intent tag kept by
    /// older apps, the watch list and its settings, reviews (and the
    /// year-end PDF), tips, privacy, the data download and closing.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiReviewsTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiReviewsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task The_intent_tag_round_trips_and_an_older_app_keeps_it()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var shopping = await CategoryIdAsync(client, "Shopping");

            var saved = await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Shoes", Amount = 40, AccountId = bank, CategoryId = shopping,
                Intent = TransactionIntent.Impulse
            });
            Assert.Equal(TransactionIntent.Impulse, saved.Intent);
            Assert.Equal(TransactionIntent.Impulse, (await client.GetFromJsonAsync<TransactionResponse>($"/api/v1/transactions/{saved.Id}", Json))!.Intent);

            // An older app sends no intent at all: the tag stays.
            var older = await client.PutAsync($"/api/v1/transactions/{saved.Id}", new StringContent(
                $$"""{"type":"Expense","date":"{{Today:yyyy-MM-dd}}","description":"Shoes","amount":45,"accountId":{{bank}},"categoryId":{{shopping}}}""",
                Encoding.UTF8, "application/json"));
            Assert.True(older.IsSuccessStatusCode, await older.Content.ReadAsStringAsync());
            var kept = (await older.Content.ReadFromJsonAsync<TransactionResponse>(Json))!;
            Assert.Equal(45m, kept.Amount);
            Assert.Equal(TransactionIntent.Impulse, kept.Intent);

            // "None" clears it.
            var cleared = await client.PutAsJsonAsync($"/api/v1/transactions/{saved.Id}", new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Shoes", Amount = 45, AccountId = bank, CategoryId = shopping,
                Intent = TransactionIntent.None
            }, Json);
            Assert.Null((await cleared.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.Intent);

            // Income is never tagged.
            var income = await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Income, Date = Today, Description = "Pay", Amount = 100, AccountId = bank,
                CategoryId = await CategoryIdAsync(client, "Salary", CategoryKind.Income), Intent = TransactionIntent.Planned
            });
            Assert.Null(income.Intent);

            // The intent report is there, with its months.
            var report = await client.GetAsync("/api/v1/reports/intent");
            Assert.True(report.IsSuccessStatusCode, await report.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task The_watch_list_its_settings_and_muting_work_through_the_api()
        {
            var (client, _) = await SignedInAsync();
            await PlanAsync(client);

            // Watched from the first day of the cycle, so it shows whatever today is.
            var first = await client.PutAsJsonAsync($"/api/v1/watch/settings/{Watch.IncomeLate}", new WatchRuleRequest { Threshold = 1 }, Json);
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());

            var list = (await client.GetFromJsonAsync<WatchListResponse>("/api/v1/watch", Json))!;
            var late = Assert.Single(list.Items, i => i.Rule == Watch.IncomeLate);
            Assert.False(string.IsNullOrEmpty(late.Reason));
            Assert.NotEmpty(late.Figures);

            var dashboard = (await client.GetFromJsonAsync<DashboardResponse>("/api/v1/dashboard", Json))!;
            Assert.NotNull(dashboard.Watch);

            var rules = (await client.GetFromJsonAsync<List<WatchRuleResponse>>("/api/v1/watch/settings", Json))!;
            Assert.Equal(Watch.Rules.Select(r => r.Rule), rules.Select(r => r.Rule));

            var tooHigh = await client.PutAsJsonAsync($"/api/v1/watch/settings/{Watch.IncomeLate}", new WatchRuleRequest { Threshold = 99 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooHigh.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/watch/no-such-rule/mute", null)).StatusCode);

            var set = await client.PutAsJsonAsync($"/api/v1/watch/settings/{Watch.IncomeLate}", new WatchRuleRequest { Threshold = 7 }, Json);
            Assert.True(set.IsSuccessStatusCode, await set.Content.ReadAsStringAsync());
            Assert.Equal(7m, (await set.Content.ReadFromJsonAsync<List<WatchRuleResponse>>(Json))!.Single(r => r.Rule == Watch.IncomeLate).Threshold);

            var muted = await client.PostAsync($"/api/v1/watch/{Watch.IncomeLate}/mute", null);
            Assert.True(muted.IsSuccessStatusCode);
            var after = (await muted.Content.ReadFromJsonAsync<WatchListResponse>(Json))!;
            Assert.DoesNotContain(after.Items, i => i.Rule == Watch.IncomeLate);
            Assert.Equal(1, after.Muted);
        }

        [Fact]
        public async Task Reviews_and_the_year_pdf_come_through_the_api()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            await PlanAsync(client);
            await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Food", Amount = 20, AccountId = bank,
                CategoryId = await CategoryIdAsync(client, "Food and Groceries"), Intent = TransactionIntent.Planned
            });

            var month = (await client.GetFromJsonAsync<ReviewResponse>($"/api/v1/reviews/month?date={Today:yyyy-MM-dd}", Json))!;
            Assert.True(month.HasPlan);
            Assert.Equal(20m, month.Intent.Planned);

            // The running cycle, before its last days, cannot be marked reviewed.
            var done = await client.PostAsJsonAsync("/api/v1/reviews/month", new ReviewDoneRequest { CycleStart = month.CycleStart }, Json);
            Assert.Equal(month.CanReview ? HttpStatusCode.OK : HttpStatusCode.UnprocessableEntity, done.StatusCode);

            var year = (await client.GetFromJsonAsync<YearReviewResponse>($"/api/v1/reviews/year?year={Today.Year}", Json))!;
            Assert.Equal(20m, year.TotalOut);
            Assert.Equal(Reviews.PersonalDataWarning, year.Warning);

            var pdf = await client.GetAsync($"/api/v1/reviews/year/pdf?year={Today.Year}");
            Assert.True(pdf.IsSuccessStatusCode, await pdf.Content.ReadAsStringAsync());
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
            var bytes = await pdf.Content.ReadAsByteArrayAsync();
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        }

        [Fact]
        public async Task Tips_wait_for_data_and_can_be_switched_off()
        {
            var (client, _) = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/v1/tips/current")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/tips/no-such-kind/snooze", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/v1/tips/{Tips.Jar}/mute", null)).StatusCode);

            var settings = (await client.GetFromJsonAsync<SettingsResponse>("/api/v1/settings", Json))!;
            Assert.True(settings.TipsEnabled);

            var off = await client.PutAsJsonAsync("/api/v1/settings", Request(settings, false), Json);
            Assert.True(off.IsSuccessStatusCode, await off.Content.ReadAsStringAsync());
            Assert.False((await client.GetFromJsonAsync<SettingsResponse>("/api/v1/settings", Json))!.TipsEnabled);

            // An older app sends no TipsEnabled: it stays off.
            var older = await client.PutAsJsonAsync("/api/v1/settings", Request(settings, null), Json);
            Assert.True(older.IsSuccessStatusCode);
            Assert.False((await client.GetFromJsonAsync<SettingsResponse>("/api/v1/settings", Json))!.TipsEnabled);
        }

        [Fact]
        public async Task Watch_settings_reviews_and_tips_are_private_in_the_download_and_go_when_the_account_closes()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();
            var bank = await AccountAsync(mine);
            await PlanAsync(mine);

            await SaveAsync(mine, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Sweets", Amount = 3, AccountId = bank,
                CategoryId = await CategoryIdAsync(mine, "Food and Groceries"), Intent = TransactionIntent.Impulse
            });
            await mine.PutAsJsonAsync($"/api/v1/watch/settings/{Watch.NoEntries}", new WatchRuleRequest { Threshold = 9 }, Json);
            await mine.PostAsync($"/api/v1/watch/{Watch.IncomeLate}/mute", null);
            await mine.PostAsync($"/api/v1/tips/{Tips.Jar}/mute", null);

            int userId;
            using (var scope = _factory.Services.CreateScope())
            {
                userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                // A past review, as the database would hold it (the context only writes for a signed-in user).
                var start = Today.AddMonths(-1);
                var end = Today.AddDays(-1);
                var at = DateTime.UtcNow;
                await context.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO \"Reviews\" (\"UserId\", \"CycleStart\", \"CycleEnd\", \"DoneAt\", \"Decisions\", \"CreatedAt\", \"UpdatedAt\") VALUES ({userId}, {start}, {end}, {at}, {"1:Hold"}, {at}, {at})");
            }

            // Nobody else sees them.
            Assert.All((await theirs.GetFromJsonAsync<List<WatchRuleResponse>>("/api/v1/watch/settings", Json))!, r =>
            {
                Assert.False(r.Muted);
                Assert.Equal(r.DefaultThreshold, r.Threshold);
            });
            Assert.Equal(0, (await theirs.GetFromJsonAsync<WatchListResponse>("/api/v1/watch", Json))!.Muted);
            Assert.Null((await theirs.GetFromJsonAsync<ReviewResponse>($"/api/v1/reviews/month?date={Today.AddMonths(-1):yyyy-MM-dd}", Json))!.DoneAt);

            // The download has them.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            using (var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open()))
            {
                var root = json.RootElement;
                Assert.Equal(2, root.GetProperty("WatchListSettings").GetArrayLength());
                Assert.Equal(1, root.GetProperty("Reviews").GetArrayLength());
                Assert.Equal("1:Hold", root.GetProperty("Reviews")[0].GetProperty("Decisions").GetString());
                Assert.True(root.GetProperty("Tips")[0].GetProperty("IsMuted").GetBoolean());
                Assert.Contains(root.GetProperty("Transactions").EnumerateArray(), t => t.GetProperty("Intent").ValueKind != JsonValueKind.Null);
                Assert.True(root.GetProperty("Settings").TryGetProperty("TipsEnabled", out _));
            }

            var closed = await mine.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.False(await context.WatchSettings.IgnoreQueryFilters().AnyAsync(w => w.UserId == userId));
                Assert.False(await context.Reviews.IgnoreQueryFilters().AnyAsync(r => r.UserId == userId));
                Assert.False(await context.Tips.IgnoreQueryFilters().AnyAsync(t => t.UserId == userId));
            }
        }

        // ---------- Helpers ----------

        private static SettingsRequest Request(SettingsResponse s, bool? tips) => new()
        {
            FullName = s.FullName,
            ReportingCurrency = s.ReportingCurrency,
            DateFormat = s.DateFormat,
            FinancialYearStartMonth = s.FinancialYearStartMonth,
            DefaultDashboardPeriod = s.DefaultDashboardPeriod,
            BudgetWarningPercent = s.BudgetWarningPercent,
            BudgetLimitPercent = s.BudgetLimitPercent,
            Theme = s.Theme,
            BillReminderDays = s.BillReminderDays,
            EmailReminders = s.EmailReminders,
            ShowArchivedAccounts = s.ShowArchivedAccounts,
            DefaultAccountId = s.DefaultAccountId,
            TipsEnabled = tips
        };

        private static async Task PlanAsync(HttpClient client)
        {
            var response = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400 }]
            }, Json);

            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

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
                Name = "Bank", Type = AccountType.Bank, Currency = Currency.USD, OpeningBalance = 500, OpeningDate = Periods.MonthStart(Today).AddMonths(-1)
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
