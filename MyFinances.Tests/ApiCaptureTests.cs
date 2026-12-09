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
    /// Phase 8 through the API the phone uses: regular entries waiting
    /// to be confirmed, imports and rules, edit history and undo, the
    /// hide-amounts switch, unrecorded days, privacy, the data download
    /// and closing.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiCaptureTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiCaptureTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task A_regular_entry_with_no_account_says_so_rather_than_naming_the_hidden_account()
        {
            var (client, _) = await SignedInAsync();

            var created = await client.PostAsJsonAsync("/api/v1/recurring", new RecurringEntryRequest
            {
                Name = "Rent", Type = TransactionType.Expense, Amount = 350, AccountId = 0, CategoryId = await CategoryIdAsync(client, "Food and Groceries"),
                Frequency = Frequency.Monthly, Every = 1, NextDate = Today.AddDays(10)
            }, Json);
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());

            var entry = Assert.Single((await client.GetFromJsonAsync<List<RecurringEntryResponse>>("/api/v1/recurring", Json))!);
            Assert.Equal("No account", entry.AccountName);
        }

        [Fact]
        public async Task A_regular_entry_waits_on_the_dashboard_until_it_is_confirmed_once()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var groceries = await CategoryIdAsync(client, "Food and Groceries");

            var created = await client.PostAsJsonAsync("/api/v1/recurring", new RecurringEntryRequest
            {
                Name = "Groceries box", Type = TransactionType.Expense, Amount = 25, AccountId = bank, CategoryId = groceries,
                Frequency = Frequency.Weekly, Every = 2, NextDate = Today
            }, Json);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var entry = (await created.Content.ReadFromJsonAsync<RecurringEntryResponse>(Json))!;
            Assert.True(entry.IsDue);

            // Nothing is posted on its own.
            var pending = (await client.GetFromJsonAsync<RecurringPendingResponse>("/api/v1/recurring/pending", Json))!;
            Assert.Equal(1, pending.Count);
            Assert.Equal(1, (await client.GetFromJsonAsync<DashboardResponse>("/api/v1/dashboard", Json))!.PendingCount);
            Assert.Empty(await TransactionsAsync(client));

            // Confirmed with a change; sent twice by a phone that lost the answer, it is recorded once.
            var confirm = new RecurringConfirmRequest { Date = Today, Amount = 27.5m, ClientId = Guid.NewGuid() };
            var first = await client.PostAsJsonAsync($"/api/v1/recurring/{entry.Id}/confirm", confirm, Json);
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
            var done = (await first.Content.ReadFromJsonAsync<RecurringDone>(Json))!;
            Assert.Equal(Today.AddDays(14), done.Entry.NextDate);

            var again = await client.PostAsJsonAsync($"/api/v1/recurring/{entry.Id}/confirm", confirm, Json);
            Assert.True(again.IsSuccessStatusCode, await again.Content.ReadAsStringAsync());
            var posted = Assert.Single(await TransactionsAsync(client));
            Assert.Equal(27.5m, posted.Amount);
            Assert.Equal(done.TransactionId, posted.Id);
            Assert.Equal(0, (await client.GetFromJsonAsync<RecurringPendingResponse>("/api/v1/recurring/pending", Json))!.Count);

            // A skip records nothing and moves on.
            var skipped = await client.PostAsJsonAsync($"/api/v1/recurring/{entry.Id}/skip", new RecurringSkipRequest { Date = Today.AddDays(14) }, Json);
            Assert.True(skipped.IsSuccessStatusCode, await skipped.Content.ReadAsStringAsync());
            Assert.Equal(Today.AddDays(28), (await skipped.Content.ReadFromJsonAsync<RecurringDone>(Json))!.Entry.NextDate);
            Assert.Single(await TransactionsAsync(client));

            var wrongDate = await client.PostAsJsonAsync($"/api/v1/recurring/{entry.Id}/confirm", new RecurringConfirmRequest { Date = Today.AddDays(3) }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongDate.StatusCode);
        }

        [Fact]
        public async Task Imports_wait_in_review_learn_rules_and_flag_duplicates()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var groceries = await CategoryIdAsync(client, "Food and Groceries");
            var day = Today.AddDays(-3);

            await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = day, Description = "Spar", Amount = 12, AccountId = bank, CategoryId = groceries
            });

            // A CSV with debit and credit columns.
            using var form = new MultipartFormDataContent();
            var csv = new ByteArrayContent(Encoding.UTF8.GetBytes(
                $"Date,Details,Debit,Credit\n{day:dd/MM/yyyy},POS SPAR Avondale,12.00,\n{day:dd/MM/yyyy},Salary ACME,,\"900.00\"\n"));
            csv.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            form.Add(csv, "file", "bank.csv");
            form.Add(new StringContent(bank.ToString()), "accountId");
            var uploaded = await client.PostAsync("/api/v1/imports/upload", form);
            Assert.True(uploaded.IsSuccessStatusCode, await uploaded.Content.ReadAsStringAsync());
            var batch = Assert.Single((await uploaded.Content.ReadFromJsonAsync<List<ImportBatchResponse>>(Json))!);
            Assert.NotNull(batch.Mapping!.Debit);

            var details = (await client.GetFromJsonAsync<ImportDetailsResponse>($"/api/v1/imports/{batch.Id}", Json))!;
            var spar = details.Rows.Single(r => r.Description.Contains("SPAR"));
            var salary = details.Rows.Single(r => r.Description.Contains("Salary"));
            Assert.Equal(TransactionType.Expense, spar.Type);
            Assert.Equal(TransactionType.Income, salary.Type);
            Assert.NotNull(spar.DuplicateOfId);
            Assert.Null(salary.DuplicateOfId);
            Assert.Single(await TransactionsAsync(client));

            // A correction is learned as a rule.
            var edited = await client.PutAsJsonAsync($"/api/v1/imports/{batch.Id}/rows/{spar.Id}",
                new ImportRowRequest { CategoryId = groceries, Counterparty = "Spar" }, Json);
            Assert.True(edited.IsSuccessStatusCode, await edited.Content.ReadAsStringAsync());
            var rule = Assert.Single((await client.GetFromJsonAsync<List<MatchRuleResponse>>("/api/v1/rules", Json))!);
            Assert.True(rule.Learned);
            Assert.Equal(groceries, rule.CategoryId);

            var salaryCategory = await CategoryIdAsync(client, "Salary", CategoryKind.Income);
            await client.PutAsJsonAsync($"/api/v1/imports/{batch.Id}/rows/{salary.Id}", new ImportRowRequest { CategoryId = salaryCategory, Learn = false }, Json);

            // Posting leaves the duplicate waiting unless asked.
            var post = await client.PostAsJsonAsync($"/api/v1/imports/{batch.Id}/post", new ImportPostRequest(), Json);
            Assert.True(post.IsSuccessStatusCode, await post.Content.ReadAsStringAsync());
            var result = (await post.Content.ReadFromJsonAsync<ImportPosted>(Json))!;
            Assert.Equal(1, result.Posted);
            Assert.Equal(1, result.Waiting);
            Assert.Equal(2, (await TransactionsAsync(client)).Count);

            // Pasted text uses the rule.
            var pasted = await client.PostAsJsonAsync("/api/v1/imports/paste",
                new ImportPasteRequest { Text = $"{Today:dd/MM/yyyy} SPAR AVONDALE 8.00 DR", AccountId = bank }, Json);
            Assert.True(pasted.IsSuccessStatusCode, await pasted.Content.ReadAsStringAsync());
            var row = Assert.Single((await pasted.Content.ReadFromJsonAsync<ImportDetailsResponse>(Json))!.Rows);
            Assert.Equal(groceries, row.CategoryId);
            Assert.Equal(rule.Id, row.RuleId);

            // A rule can be made by hand and removed.
            var made = await client.PostAsJsonAsync("/api/v1/rules", new MatchRuleRequest { Contains = "zesa", CategoryId = groceries }, Json);
            Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());
            var hand = (await made.Content.ReadFromJsonAsync<MatchRuleResponse>(Json))!;
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/rules/{hand.Id}")).StatusCode);

            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await client.PostAsJsonAsync("/api/v1/imports/paste", new ImportPasteRequest { Text = "nothing here", AccountId = bank }, Json)).StatusCode);
        }

        [Fact]
        public async Task Undo_and_history_come_through_the_api()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var groceries = await CategoryIdAsync(client, "Food and Groceries");
            var request = new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Bread", Amount = 4, AccountId = bank, CategoryId = groceries
            };

            var saved = await SaveAsync(client, request);
            request.Amount = 6;
            var edit = await client.PutAsJsonAsync($"/api/v1/transactions/{saved.Id}", request, Json);
            Assert.True(edit.IsSuccessStatusCode, await edit.Content.ReadAsStringAsync());

            var history = (await client.GetFromJsonAsync<TransactionHistoryResponse>($"/api/v1/transactions/{saved.Id}/history", Json))!;
            Assert.Equal("phone", history.CreatedBy);
            var amount = Assert.Single(history.Changes, c => c.Field == "Amount");
            Assert.Equal("phone", amount.ChangedBy);
            Assert.True(history.CanUndo);

            // Undo puts the edit back, once.
            var undo = await client.PostAsync($"/api/v1/transactions/{saved.Id}/undo", null);
            Assert.True(undo.IsSuccessStatusCode, await undo.Content.ReadAsStringAsync());
            Assert.False((await undo.Content.ReadFromJsonAsync<UndoResponse>(Json))!.Deleted);
            Assert.Equal(4m, (await client.GetFromJsonAsync<TransactionResponse>($"/api/v1/transactions/{saved.Id}", Json))!.Amount);

            Assert.False((await client.GetFromJsonAsync<TransactionHistoryResponse>($"/api/v1/transactions/{saved.Id}/history", Json))!.CanUndo);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync($"/api/v1/transactions/{saved.Id}/undo", null)).StatusCode);

            // A new entry is taken back altogether.
            var fresh = await SaveAsync(client, request);
            var removed = await client.PostAsync($"/api/v1/transactions/{fresh.Id}/undo", null);
            Assert.True(removed.IsSuccessStatusCode, await removed.Content.ReadAsStringAsync());
            Assert.True((await removed.Content.ReadFromJsonAsync<UndoResponse>(Json))!.Deleted);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/transactions/{fresh.Id}")).StatusCode);
        }

        [Fact]
        public async Task Hiding_amounts_is_a_setting_and_the_api_still_carries_the_figures()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Bread", Amount = 4, AccountId = bank,
                CategoryId = await CategoryIdAsync(client, "Food and Groceries")
            });

            var on = await client.PutAsJsonAsync("/api/v1/settings/hide-amounts", new HideAmountsRequest { Hidden = true }, Json);
            Assert.True(on.IsSuccessStatusCode, await on.Content.ReadAsStringAsync());
            Assert.True((await on.Content.ReadFromJsonAsync<SettingsResponse>(Json))!.HideAmounts);
            Assert.True((await client.GetFromJsonAsync<SettingsResponse>("/api/v1/settings", Json))!.HideAmounts);

            Assert.Equal(4m, Assert.Single(await TransactionsAsync(client)).Amount);
            using (var archive = new ZipArchive(new MemoryStream(await client.GetByteArrayAsync("/api/v1/settings/export"))))
            using (var reader = new StreamReader(archive.GetEntry("transactions.csv")!.Open()))
            {
                var csv = await reader.ReadToEndAsync();
                Assert.Contains("4.00", csv);
                Assert.Contains(Reviews.PersonalDataWarning, csv);
            }

            // The plan month says how many days have nothing recorded.
            var plan = await client.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { Group = CategoryGroup.Needs, Value = 400 }]
            }, Json);
            Assert.True(plan.IsSuccessStatusCode, await plan.Content.ReadAsStringAsync());
            var month = (await client.GetFromJsonAsync<PlanMonthResponse>($"/api/v1/plans/month?date={Today:yyyy-MM-dd}", Json))!;
            Assert.NotNull(month.Unrecorded);
            Assert.DoesNotContain(Today, month.Unrecorded!.Dates);

            var off = await client.PutAsJsonAsync("/api/v1/settings/hide-amounts", new HideAmountsRequest { Hidden = false }, Json);
            Assert.False((await off.Content.ReadFromJsonAsync<SettingsResponse>(Json))!.HideAmounts);
        }

        [Fact]
        public async Task Regular_entries_imports_rules_and_history_are_private_in_the_download_and_go_when_the_account_closes()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();
            var bank = await AccountAsync(mine);
            var groceries = await CategoryIdAsync(mine, "Food and Groceries");

            var entry = (await (await mine.PostAsJsonAsync("/api/v1/recurring", new RecurringEntryRequest
            {
                Name = "Rent", Amount = 300, AccountId = bank, CategoryId = groceries, NextDate = Today
            }, Json)).Content.ReadFromJsonAsync<RecurringEntryResponse>(Json))!;
            var pasted = (await (await mine.PostAsJsonAsync("/api/v1/imports/paste",
                new ImportPasteRequest { Text = $"{Today:dd/MM/yyyy} SPAR 8.00 DR", AccountId = bank }, Json)).Content.ReadFromJsonAsync<ImportDetailsResponse>(Json))!;
            var rule = (await (await mine.PostAsJsonAsync("/api/v1/rules", new MatchRuleRequest { Contains = "spar", CategoryId = groceries }, Json))
                .Content.ReadFromJsonAsync<MatchRuleResponse>(Json))!;
            var saved = await SaveAsync(mine, new TransactionRequest
            {
                Type = TransactionType.Expense, Date = Today, Description = "Bread", Amount = 4, AccountId = bank, CategoryId = groceries
            });

            // Nobody else sees them.
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/recurring/{entry.Id}")).StatusCode);
            var stolen = await theirs.PostAsJsonAsync($"/api/v1/recurring/{entry.Id}/confirm", new RecurringConfirmRequest { Date = Today }, Json);
            Assert.Contains(stolen.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.UnprocessableEntity });
            Assert.Equal(0, (await theirs.GetFromJsonAsync<RecurringPendingResponse>("/api/v1/recurring/pending", Json))!.Count);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/imports/{pasted.Batch.Id}")).StatusCode);
            Assert.Empty((await theirs.GetFromJsonAsync<List<ImportBatchResponse>>("/api/v1/imports", Json))!);
            Assert.Empty((await theirs.GetFromJsonAsync<List<MatchRuleResponse>>("/api/v1/rules", Json))!);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/rules/{rule.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/transactions/{saved.Id}/history")).StatusCode);
            Assert.False((await theirs.PostAsync($"/api/v1/transactions/{saved.Id}/undo", null)).IsSuccessStatusCode);
            Assert.Equal(4m, (await mine.GetFromJsonAsync<TransactionResponse>($"/api/v1/transactions/{saved.Id}", Json))!.Amount);

            // The download has them, with the warning.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            {
                using (var readme = new StreamReader(archive.GetEntry("README.txt")!.Open()))
                    Assert.Contains(Reviews.PersonalDataWarning, await readme.ReadToEndAsync());

                using var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open());
                var root = json.RootElement;
                Assert.Equal(Reviews.PersonalDataWarning, root.GetProperty("Warning").GetString());
                Assert.Equal(1, root.GetProperty("RegularEntries").GetArrayLength());
                Assert.Equal(1, root.GetProperty("Imports").GetArrayLength());
                Assert.Equal(1, root.GetProperty("Imports")[0].GetProperty("Rows").GetArrayLength());
                Assert.Equal(1, root.GetProperty("MatchRules").GetArrayLength());
                Assert.Contains(root.GetProperty("EditHistory").EnumerateArray(), c => c.GetProperty("TransactionId").GetInt32() == saved.Id);
                Assert.True(root.GetProperty("Settings").TryGetProperty("HideAmounts", out _));
            }

            int userId;
            using (var scope = _factory.Services.CreateScope())
                userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;

            var closed = await mine.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.False(await context.RecurringEntries.IgnoreQueryFilters().AnyAsync(r => r.UserId == userId));
                Assert.False(await context.ImportBatches.IgnoreQueryFilters().AnyAsync(b => b.UserId == userId));
                Assert.False(await context.ImportRows.IgnoreQueryFilters().AnyAsync(r => r.UserId == userId));
                Assert.False(await context.MatchRules.IgnoreQueryFilters().AnyAsync(r => r.UserId == userId));
                Assert.False(await context.TransactionChanges.IgnoreQueryFilters().AnyAsync(c => c.UserId == userId));
            }
        }

        // ---------- Helpers ----------

        private static async Task<List<TransactionResponse>> TransactionsAsync(HttpClient client)
        {
            var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/transactions?pageSize=100", Json);
            var items = page.ValueKind == JsonValueKind.Array ? page : page.GetProperty("items");
            return items.Deserialize<List<TransactionResponse>>(Json)!;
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
