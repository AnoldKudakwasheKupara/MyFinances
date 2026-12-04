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
    /// <summary>Household members, who spent it, habit categories and the reports built on them.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiHouseholdTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiHouseholdTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task Everyone_has_an_account_holder_named_from_their_profile()
        {
            var client = await SignedInAsync();

            var members = await MembersAsync(client);
            var holder = Assert.Single(members);
            Assert.Equal("Test Person", holder.Name);
            Assert.Equal(HouseholdRole.AccountHolder, holder.Role);
            Assert.True(holder.IsActive);

            // Nobody else can take the role, and the holder stays.
            var second = await client.PostAsJsonAsync("/api/v1/members", new MemberRequest { Name = "Someone", Role = HouseholdRole.AccountHolder }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.DeleteAsync($"/api/v1/members/{holder.Id}")).StatusCode);

            var hidden = await client.PutAsJsonAsync($"/api/v1/members/{holder.Id}", new MemberRequest { Name = "Me", IsActive = false }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, hidden.StatusCode);

            // Renaming keeps the role, whatever role is sent.
            var renamed = await client.PutAsJsonAsync($"/api/v1/members/{holder.Id}", new MemberRequest { Name = "Anesu", Role = HouseholdRole.Child }, Json);
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
            var after = Assert.Single(await MembersAsync(client));
            Assert.Equal("Anesu", after.Name);
            Assert.True(after.IsAccountHolder);
        }

        [Fact]
        public async Task A_member_is_added_renamed_and_deleted_only_when_unused()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var food = await CategoryIdAsync(client, "Food and Groceries");

            var created = await client.PostAsJsonAsync("/api/v1/members", new MemberRequest { Name = "  Rudo  ", Role = HouseholdRole.Partner }, Json);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var rudo = (await created.Content.ReadFromJsonAsync<MemberResponse>(Json))!;
            Assert.Equal("Rudo", rudo.Name);
            Assert.Equal(HouseholdRole.Partner, rudo.Role);

            // A name already in the household is refused, spacing and case ignored.
            var clash = await client.PostAsJsonAsync("/api/v1/members", new MemberRequest { Name = "rudo" }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, clash.StatusCode);

            var renamed = await client.PutAsJsonAsync($"/api/v1/members/{rudo.Id}", new MemberRequest { Name = "Rudo M", Role = HouseholdRole.Partner }, Json);
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
            Assert.Equal("Rudo M", (await renamed.Content.ReadFromJsonAsync<MemberResponse>(Json))!.Name);

            var spent = await SaveAsync(client, Expense(bank, food, 12.5m, spenderId: rudo.Id));
            Assert.Equal(rudo.Id, spent.SpenderId);
            Assert.Equal("Rudo M", spent.SpenderName);

            // Used, so it cannot be deleted; hidden, it stays on the entry.
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.DeleteAsync($"/api/v1/members/{rudo.Id}")).StatusCode);

            var hidden = await client.PutAsJsonAsync($"/api/v1/members/{rudo.Id}", new MemberRequest { Name = "Rudo M", Role = HouseholdRole.Partner, IsActive = false }, Json);
            Assert.Equal(HttpStatusCode.OK, hidden.StatusCode);

            var page = (await client.GetFromJsonAsync<PageResponse<TransactionResponse>>($"/api/v1/transactions?spenderId={rudo.Id}", Json))!;
            Assert.Equal(1, page.TotalCount);

            // A hidden member is not picked for a new entry by id.
            var refused = await client.PostAsJsonAsync("/api/v1/transactions", Expense(bank, food, 1, spenderId: rudo.Id), Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

            var unused = await client.PostAsJsonAsync("/api/v1/members", new MemberRequest { Name = "Visitor", Role = HouseholdRole.Other }, Json);
            var visitor = (await unused.Content.ReadFromJsonAsync<MemberResponse>(Json))!;
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/members/{visitor.Id}")).StatusCode);
        }

        [Fact]
        public async Task Only_expenses_carry_a_spender_and_none_is_ever_assumed()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var cash = await AccountAsync(client, "Cash");
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var salary = await CategoryIdAsync(client, "Salary", CategoryKind.Income);

            // Saved with nobody picked: not recorded, not the account holder.
            var unrecorded = await SaveAsync(client, Expense(bank, food, 4));
            Assert.Null(unrecorded.SpenderId);

            // The account holder's own name finds them.
            var mine = await SaveAsync(client, Expense(bank, food, 5, spender: "test person"));
            Assert.Equal("Test Person", mine.SpenderName);
            Assert.Single(await MembersAsync(client));

            var entry = await SaveAsync(client, Expense(bank, food, 6, spender: "Chipo"));
            Assert.NotNull(entry.SpenderId);

            // Turned into income, the spender goes.
            var income = await client.PutAsJsonAsync($"/api/v1/transactions/{entry.Id}", new TransactionRequest
            {
                Type = TransactionType.Income, Date = entry.Date, Description = "Refund", Amount = 6,
                AccountId = bank, CategoryId = salary, SpenderId = entry.SpenderId
            }, Json);
            Assert.Equal(HttpStatusCode.OK, income.StatusCode);
            Assert.Null((await income.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.SpenderId);

            // So does a transfer's.
            var again = await SaveAsync(client, Expense(bank, food, 7, spender: "Chipo"));
            var transfer = await client.PutAsJsonAsync($"/api/v1/transactions/{again.Id}", new TransactionRequest
            {
                Type = TransactionType.Transfer, Date = again.Date, Description = "To cash", Amount = 7,
                AccountId = bank, ToAccountId = cash, Spender = "Chipo"
            }, Json);
            Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
            Assert.Null((await transfer.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.SpenderId);

            // A name sent with income adds nobody.
            await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Income, Date = new DateOnly(2026, 3, 5), Description = "Pay", Amount = 100,
                AccountId = bank, CategoryId = salary, Spender = "Somebody new"
            });

            var names = (await MembersAsync(client)).Select(m => m.Name).ToList();
            Assert.Equal(["Test Person", "Chipo"], names);
        }

        [Fact]
        public async Task Someone_elses_member_cannot_be_used()
        {
            var mine = await SignedInAsync();
            var theirs = await SignedInAsync();

            var their = (await MembersAsync(theirs)).Single();

            var response = await mine.PostAsJsonAsync("/api/v1/transactions",
                Expense(await AccountAsync(mine), await CategoryIdAsync(mine, "Food and Groceries"), 10, spenderId: their.Id), Json);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await mine.GetAsync($"/api/v1/members/{their.Id}")).StatusCode);
        }

        [Fact]
        public async Task Habit_fields_round_trip_and_an_older_app_leaves_them_alone()
        {
            var client = await SignedInAsync();
            var entertainment = await CategoryIdAsync(client, "Entertainment");

            var saved = await client.PutAsJsonAsync($"/api/v1/categories/{entertainment}",
                new CategoryRequest { Name = "Entertainment", Kind = CategoryKind.Expense, Icon = "film", IsHabit = true, MonthlyLimit = 40.004m }, Json);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

            var shown = (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/categories/{entertainment}", Json))!;
            Assert.True(shown.IsHabit);
            Assert.Equal(40m, shown.MonthlyLimit);

            var row = (await client.GetFromJsonAsync<List<CategoryRowResponse>>("/api/v1/categories/manage", Json))!.Single(r => r.Id == entertainment);
            Assert.True(row.IsHabit);
            Assert.Equal(40m, row.MonthlyLimit);

            // An app that knows nothing of habits renames it; the habit stays.
            await client.PutAsJsonAsync($"/api/v1/categories/{entertainment}",
                new CategoryRequest { Name = "Going out", Kind = CategoryKind.Expense, Icon = "film" }, Json);
            shown = (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/categories/{entertainment}", Json))!;
            Assert.Equal("Going out", shown.Name);
            Assert.True(shown.IsHabit);
            Assert.Equal(40m, shown.MonthlyLimit);

            // Unmarked, the limit goes with it; income is never a habit.
            await client.PutAsJsonAsync($"/api/v1/categories/{entertainment}",
                new CategoryRequest { Name = "Going out", Kind = CategoryKind.Expense, Icon = "film", IsHabit = false, MonthlyLimit = 10 }, Json);
            shown = (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/categories/{entertainment}", Json))!;
            Assert.False(shown.IsHabit);
            Assert.Null(shown.MonthlyLimit);

            var created = await client.PostAsJsonAsync("/api/v1/categories",
                new CategoryRequest { Name = "Tips", Kind = CategoryKind.Income, Icon = "tag", IsHabit = true, MonthlyLimit = 5 }, Json);
            var tips = (await created.Content.ReadFromJsonAsync<CategoryResponse>(Json))!;
            Assert.False(tips.IsHabit);
            Assert.Null(tips.MonthlyLimit);
        }

        [Fact]
        public async Task The_dashboard_shows_each_habit_this_month_against_its_limit()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var alcohol = await HabitAsync(client, "Alcohol", 40);
            var today = UserPreferences.Today;

            await SaveAsync(client, Expense(bank, alcohol, 60, date: today, spender: "Test Person"));
            await SaveAsync(client, Expense(bank, alcohol, 30, date: today));

            // Earlier in the year counts in the year's total only.
            if (today.Month > 1)
                await SaveAsync(client, Expense(bank, alcohol, 20, date: new DateOnly(today.Year, 1, 15)));

            var dashboard = (await client.GetFromJsonAsync<DashboardResponse>("/api/v1/dashboard", Json))!;
            var habit = Assert.Single(dashboard.Habits!);

            Assert.Equal(90m, habit.ThisMonth);
            Assert.Equal(40m, habit.MonthlyLimit);
            Assert.Equal(50m, habit.Over);
            Assert.Equal(today.Month > 1 ? 110m : 90m, habit.YearToDate);
            Assert.StartsWith("Alcohol came to $90.00 this month against a limit of $40.00.", habit.Sentence);

            // By member: the account holder, then what was not recorded, last.
            Assert.Equal(["Test Person", Household.NotRecorded], habit.ByMember.Select(m => m.Name).ToList());
            Assert.Equal(30m, habit.ByMember[^1].Amount);
        }

        [Fact]
        public async Task The_member_and_habit_reports_add_up_to_the_ledger_to_the_cent()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var church = await CategoryIdAsync(client, "Church and Donations");
            var betting = await HabitAsync(client, "Betting", 25);
            var takeaways = await HabitAsync(client, "Takeaways", null);

            await SaveAsync(client, Expense(bank, food, 120.33m, spender: "Test Person"));
            await SaveAsync(client, Expense(bank, food, 45.10m, spender: "Rudo"));
            await SaveAsync(client, Expense(bank, church, 50, spender: "Rudo"));
            await SaveAsync(client, Expense(bank, betting, 30.25m, spender: "Test Person"));
            await SaveAsync(client, Expense(bank, betting, 10, date: new DateOnly(2026, 4, 2), spender: "Rudo"));
            await SaveAsync(client, Expense(bank, takeaways, 8.99m, date: new DateOnly(2026, 4, 20)));
            await SaveAsync(client, Expense(bank, food, 3.5m));

            const string range = "?from=2026-03-01&to=2026-04-30";

            var expenses = await ReportAsync(client, "expenses" + range);
            var members = await ReportAsync(client, "spending-by-member" + range);
            var last = members.Columns.Count - 2;

            Assert.Equal(Total(expenses, 2), Total(members, last));
            Assert.Equal(268.17m, Total(members, last));
            Assert.Equal(["Test Person", "Rudo", Household.NotRecorded], members.Rows.Select(r => r[0].Text).ToList());
            Assert.Equal(150.58m, members.Rows[0][last].Value);
            Assert.Equal(12.49m, members.Rows[^1][last].Value);

            // Each member's groups add up to their total.
            foreach (var row in members.Rows)
                Assert.Equal(row[last].Value, row.Skip(1).Take(last - 1).Sum(c => c.Value));

            var habits = await ReportAsync(client, "habit-spending" + range);
            var habitTotal = expenses.Rows.Where(r => r[0].Text is "Betting" or "Takeaways").Sum(r => r[2].Value);
            Assert.Equal(habitTotal, Total(habits, 2));
            Assert.Equal(49.24m, Total(habits, 2));

            // Two months by two habits; betting was above its limit in March only.
            Assert.Equal(4, habits.Rows.Count);
            var march = habits.Rows.Single(r => r[0].Text == "Mar 2026" && r[1].Text == "Betting");
            Assert.Equal(5.25m, march[4].Value);
            Assert.Equal(5.25m, Total(habits, 4));
            Assert.Equal("no limit", habits.Rows.Single(r => r[0].Text == "Apr 2026" && r[1].Text == "Takeaways")[3].Text);
        }

        // ---------- Helpers ----------

        private static TransactionRequest Expense(int account, int category, decimal amount, DateOnly? date = null, string? spender = null, int? spenderId = null) => new()
        {
            Type = TransactionType.Expense, Date = date ?? new DateOnly(2026, 3, 10), Description = "Spent",
            Amount = amount, AccountId = account, CategoryId = category, Spender = spender, SpenderId = spenderId
        };

        private static decimal Total(ReportResponse report, int column) => report.Totals![column].Value!.Value;

        private static async Task<ReportResponse> ReportAsync(HttpClient client, string keyAndRange) =>
            (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/{keyAndRange}", Json))!;

        private static async Task<List<MemberResponse>> MembersAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<List<MemberResponse>>("/api/v1/members", Json))!;

        private static async Task<int> HabitAsync(HttpClient client, string name, decimal? limit)
        {
            var response = await client.PostAsJsonAsync("/api/v1/categories",
                new CategoryRequest { Name = name, Kind = CategoryKind.Expense, Icon = "tag", IsHabit = true, MonthlyLimit = limit }, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<CategoryResponse>(Json))!.Id;
        }

        private static async Task<TransactionResponse> SaveAsync(HttpClient client, TransactionRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/transactions", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TransactionResponse>(Json))!;
        }

        private static async Task<int> AccountAsync(HttpClient client, string name = "Bank", decimal opening = 0)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name, Type = AccountType.Bank, Currency = Currency.USD,
                OpeningBalance = opening, OpeningDate = new DateOnly(2026, 1, 1)
            }, Json);

            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }

        private static async Task<int> CategoryIdAsync(HttpClient client, string name, CategoryKind kind = CategoryKind.Expense) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .Single(c => c.Name == name && c.Kind == kind).Id;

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
