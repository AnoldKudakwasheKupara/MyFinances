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
    /// <summary>Settings, reminders, the data download, closing the account, and sending a change twice.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiSettingsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiSettingsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task Settings_are_read_and_saved_with_the_websites_rules()
        {
            var (client, _, _) = await SignedInAsync("Rudo Chari");

            var settings = await client.GetFromJsonAsync<SettingsResponse>("/api/v1/settings", Json);
            Assert.Equal("Rudo Chari", settings!.FullName);
            Assert.Contains(settings.DateFormat, settings.DateFormats);

            var request = new SettingsRequest
            {
                FullName = "Rudo Moyo",
                ReportingCurrency = settings.ReportingCurrency,
                DateFormat = settings.DateFormats[^1],
                FinancialYearStartMonth = 3,
                BudgetWarningPercent = 70,
                BudgetLimitPercent = 100,
                Theme = ThemePreference.Dark,
                BillReminderDays = 5
            };

            var saved = await client.PutAsJsonAsync("/api/v1/settings", request, Json);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

            var me = await client.GetFromJsonAsync<MeResponse>("/api/v1/me", Json);
            Assert.Equal("Rudo Moyo", me!.FullName);
            Assert.Equal(ThemePreference.Dark, me.Theme);
            Assert.Equal(settings.DateFormats[^1], me.DateFormat);

            // The warning must come before the limit.
            request.BudgetWarningPercent = 100;
            var refused = await client.PutAsJsonAsync("/api/v1/settings", request, Json);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        [Fact]
        public async Task Reminders_list_an_overdue_bill_with_its_record()
        {
            var (client, _, userId) = await SignedInAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                using var acting = scope.ServiceProvider.GetRequiredService<CurrentUser>().ActAs(userId);
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var category = context.Categories.First(c => c.Kind == CategoryKind.Expense);

                context.Bills.Add(new Bill
                {
                    Name = "ZESA",
                    Amount = 40,
                    Currency = Currency.USD,
                    CategoryId = category.Id,
                    Frequency = Frequency.Monthly,
                    NextDueDate = UserPreferences.Today.AddDays(-3)
                });

                await context.SaveChangesAsync();
            }

            var reminders = await client.GetFromJsonAsync<List<ReminderResponse>>("/api/v1/reminders", Json);
            var bill = Assert.Single(reminders!, r => r.Kind == "bills");

            Assert.Equal(ReminderLevelCode.Urgent, bill.Level);
            Assert.NotNull(bill.Id);
            Assert.Contains("ZESA", bill.Title);
        }

        [Fact]
        public async Task The_data_download_is_a_zip()
        {
            var (client, _, _) = await SignedInAsync();

            var response = await client.GetAsync("/api/v1/settings/export");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);

            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal((byte)'P', bytes[0]);
            Assert.Equal((byte)'K', bytes[1]);
        }

        [Fact]
        public async Task Closing_the_account_needs_the_password_then_signs_out_for_good()
        {
            var (client, email, userId) = await SignedInAsync();

            // The household goes too: the account holder and anyone added.
            var members = await client.GetFromJsonAsync<List<MemberResponse>>("/api/v1/members", Json);
            Assert.Single(members!);
            await client.PostAsJsonAsync("/api/v1/members", new MemberRequest { Name = "Rudo", Role = HouseholdRole.Partner }, Json);

            // And the plan, with its incomes and lines.
            var categories = await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json);
            var plan = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 900 }],
                Lines = [new PlanLineRequest { CategoryId = categories!.First(c => c.Kind == CategoryKind.Expense).Id, Value = 100 }]
            }, Json);
            Assert.Equal(HttpStatusCode.Created, plan.StatusCode);

            var wrong = await client.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = "nope" }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);

            var closed = await client.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            using var scope = _factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await users.FindByEmailAsync(email));

            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await context.HouseholdMembers.IgnoreQueryFilters().AnyAsync(m => m.UserId == userId));
            Assert.False(await context.Plans.IgnoreQueryFilters().AnyAsync(p => p.UserId == userId));
            Assert.False(await context.PlanIncomes.IgnoreQueryFilters().AnyAsync(i => i.UserId == userId));
            Assert.False(await context.PlanLines.IgnoreQueryFilters().AnyAsync(l => l.UserId == userId));
        }

        [Fact]
        public async Task A_change_sent_twice_with_one_key_is_made_once()
        {
            var (client, _, _) = await SignedInAsync();

            var account = await (await client.PostAsJsonAsync("/api/v1/accounts",
                new AccountRequest { Name = "Wallet", Type = AccountType.Cash, OpeningDate = UserPreferences.Today }, Json))
                .Content.ReadFromJsonAsync<AccountResponse>(Json);

            var categories = await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json);
            var key = Guid.NewGuid();
            var expense = new TransactionRequest
            {
                Type = TransactionType.Expense,
                Date = UserPreferences.Today,
                Description = "Bread",
                Amount = 1.5m,
                AccountId = account!.Id,
                CategoryId = categories!.First(c => c.Kind == CategoryKind.Expense).Id
            };

            async Task<HttpResponseMessage> SendAsync()
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transactions")
                {
                    Content = JsonContent.Create(expense, options: Json)
                };
                request.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());
                return await client.SendAsync(request);
            }

            var first = await SendAsync();
            var second = await SendAsync();

            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
            Assert.Equal(first.StatusCode, second.StatusCode);
            Assert.True(second.Headers.Contains(ApiHeaders.Replayed));

            var a = await first.Content.ReadFromJsonAsync<TransactionResponse>(Json);
            var b = await second.Content.ReadFromJsonAsync<TransactionResponse>(Json);
            Assert.Equal(a!.Id, b!.Id);

            var list = await client.GetFromJsonAsync<PageResponse<TransactionResponse>>("/api/v1/transactions", Json);
            Assert.Single(list!.Items, t => t.Description == "Bread");
        }

        [Fact]
        public async Task A_refused_change_is_refused_again_without_being_tried()
        {
            var (client, _, _) = await SignedInAsync();
            var key = Guid.NewGuid();

            async Task<HttpResponseMessage> SendAsync()
            {
                var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/accounts/999999");
                request.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());
                return await client.SendAsync(request);
            }

            var first = await SendAsync();
            var second = await SendAsync();

            Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
            Assert.True(second.Headers.Contains(ApiHeaders.Replayed));
        }

        // ---------- Helpers ----------

        private const string Password = "Test-password-1";

        private HttpClient Client() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        private async Task<(HttpClient Client, string Email, int UserId)> SignedInAsync(string name = "Test Person")
        {
            var email = $"{Guid.NewGuid():N}@test.local";
            int userId;

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { UserName = email, Email = email, FullName = name };

                var created = await users.CreateAsync(user, Password);
                Assert.True(created.Succeeded, string.Join(" ", created.Errors.Select(e => e.Description)));

                await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
                userId = user.Id;
            }

            var client = Client();
            var response = await client.PostAsJsonAsync("/api/v1/auth/token", new SignInRequest(email, Password), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var tokens = (await response.Content.ReadFromJsonAsync<TokenResponse>(Json))!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            return (client, email, userId);
        }
    }
}
