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
    /// Projects and investments through the API the phone uses: tagging
    /// in the entry the phone sends, the project screen, the asset's cost
    /// and gain, net worth by month, the two reports agreeing with the
    /// ledger, nobody seeing anyone else's projects, the data download
    /// and closing an account.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiProjectsTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiProjectsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task A_project_built_through_the_api_adds_to_its_assets_cost_and_both_reports_match_the_ledger()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 10_000);
            var till = await AccountAsync(client, "Till", 0);
            var shopping = await CategoryAsync(client, "Shopping");
            var sales = await CategoryAsync(client, "Business Income");

            var holding = await PostAsync<HoldingDetailResponse>(client, "/api/v1/holdings", new HoldingRequest
            {
                Kind = HoldingKind.Asset, Name = "Cottage", Category = HoldingCategory.Property, Currency = Currency.USD,
                Value = 6000, ValuedOn = Today, AcquiredOn = Periods.MonthStart(Today).AddMonths(-1), AmountPutIn = 1000
            });
            var house = holding.Holding.Id;

            var project = await PostAsync<ProjectDetailResponse>(client, "/api/v1/projects", new ProjectRequest
            {
                Name = "Building", Budget = 3000, Currency = Currency.USD, HoldingId = house
            });
            var id = project.Project.Id;
            Assert.Equal("Cottage", project.Project.HoldingName);

            // Tagged the way the phone sends it.
            var first = await PostAsync<TransactionResponse>(client, "/api/v1/transactions", Expense(bank, shopping, 1200, Today.AddDays(-1), id));
            Assert.Equal(id, first.ProjectId);
            Assert.Equal("Building", first.ProjectName);
            var second = await PostAsync<TransactionResponse>(client, "/api/v1/transactions", Expense(bank, shopping, 300, Today, id));
            await PostAsync<TransactionResponse>(client, "/api/v1/transactions", Expense(bank, shopping, 99, Today, null));

            // A transfer never keeps it.
            var transfer = await PostAsync<TransactionResponse>(client, "/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Transfer, Date = Today, Description = "Float", Amount = 50, AccountId = bank, ToAccountId = till, ProjectId = id
            });
            Assert.Null(transfer.ProjectId);

            // An older app's edit sends no project and keeps it.
            var older = Expense(bank, shopping, 300, Today, null);
            var edited = await client.PutAsJsonAsync($"/api/v1/transactions/{second.Id}", older, Json);
            Assert.True(edited.IsSuccessStatusCode, await edited.Content.ReadAsStringAsync());
            Assert.Equal(id, (await edited.Content.ReadFromJsonAsync<TransactionResponse>(Json))!.ProjectId);

            // A personal project takes no sales.
            var refused = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
            {
                Type = TransactionType.Income, Date = Today, Description = "Sale", Amount = 10, AccountId = till, CategoryId = sales, ProjectId = id
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

            // The project screen.
            var detail = (await client.GetFromJsonAsync<ProjectDetailResponse>($"/api/v1/projects/{id}", Json))!;
            Assert.Equal(1500m, detail.Project.Spent);
            Assert.Equal(1500m, detail.Project.Left);
            Assert.Equal(2, detail.Entries.Count);

            // Items through the API.
            var withItem = await PostAsync<ProjectDetailResponse>(client, $"/api/v1/projects/{id}/items",
                new ProjectItemRequest { Description = "Roof sheets", Quantity = 20, QuantityOnHand = 5, PlannedAmount = 400 });
            Assert.Equal(300m, withItem.Project.StillToBuy);

            // The search filter.
            var page = (await client.GetFromJsonAsync<PageResponse<TransactionResponse>>($"/api/v1/transactions?projectId={id}", Json))!;
            Assert.Equal(2, page.TotalCount);

            // The asset: cost is what was put in plus the project's spending.
            var asset = (await client.GetFromJsonAsync<HoldingDetailResponse>($"/api/v1/holdings/{house}", Json))!;
            var cost = asset.Holding.Cost!;
            Assert.Equal(1000m, cost.AmountPutIn);
            Assert.Equal(1500m, cost.FromProjects);
            Assert.Equal(2500m, cost.Cost);
            Assert.Equal(3500m, cost.Gain);
            Assert.Equal(140m, cost.GainPercent);
            Assert.Equal(id, Assert.Single(asset.Projects!).Id);

            var list = (await client.GetFromJsonAsync<List<HoldingResponse>>("/api/v1/holdings", Json))!;
            Assert.Equal(2500m, list.Single(h => h.Id == house).Cost!.Cost);

            // Active projects for the quick-add chips.
            Assert.Single((await client.GetFromJsonAsync<List<ProjectResponse>>("/api/v1/projects?active=true", Json))!);
            var paused = await client.PostAsJsonAsync($"/api/v1/projects/{id}/status", new ProjectStatusRequest { Status = ProjectStatus.Paused }, Json);
            Assert.True(paused.IsSuccessStatusCode);
            Assert.Empty((await client.GetFromJsonAsync<List<ProjectResponse>>("/api/v1/projects?active=true", Json))!);

            // Net worth by month.
            var trend = (await client.GetFromJsonAsync<NetWorthTrendResponse>("/api/v1/holdings/net-worth/trend?months=2", Json))!;
            Assert.Equal(2, trend.Months.Count);
            Assert.Equal(Today, trend.Months[^1].AsOf);
            Assert.Equal(Periods.MonthStart(Today).AddDays(-1), trend.Months[0].AsOf);
            var statement = (await client.GetFromJsonAsync<NetWorthResponse>("/api/v1/holdings/net-worth", Json))!;
            Assert.Equal(statement.NetWorth, trend.Months[^1].NetWorth);

            // The projects report adds up to the tagged spending in the ledger.
            var range = $"from={Periods.MonthStart(Today).AddMonths(-1):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
            var projects = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/projects?{range}", Json))!;
            var ledger = await LedgerTotalAsync(client, id, Periods.MonthStart(Today).AddMonths(-1), Today);
            Assert.Equal(1500m, ledger);
            Assert.Equal(ledger, projects.Rows.Where(r => r[0].Text == "Building").Sum(r => r[2].Value));
            Assert.Equal(ledger, projects.Totals![2].Value);
            Assert.Equal(1500m, projects.Rows.Last(r => r[0].Text == "Building")[4].Value);
            Assert.Equal(1500m, projects.Rows.Last(r => r[0].Text == "Building")[6].Value);

            // The investments report: what went in adds up to the cost, and the last row is the asset's cost and gain.
            var investments = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/investments?{range}", Json))!;
            var rows = investments.Rows.Where(r => r[0].Text == "Cottage").ToList();
            Assert.Equal(cost.Cost, rows.Sum(r => r[2].Value));
            Assert.Equal(cost.FromProjects, rows.Sum(r => r[3].Value));
            Assert.Equal(cost.Cost, rows[^1][4].Value);
            Assert.Equal(cost.Gain, rows[^1][6].Value);
        }

        [Fact]
        public async Task Nobody_sees_anyone_elses_projects_the_download_has_them_and_closing_takes_them()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();
            var bank = await AccountAsync(mine, "Bank", 1000);
            var shopping = await CategoryAsync(mine, "Shopping");

            var project = (await PostAsync<ProjectDetailResponse>(mine, "/api/v1/projects", new ProjectRequest { Name = "Wedding", Budget = 500, Currency = Currency.USD })).Project.Id;
            await PostAsync<ProjectDetailResponse>(mine, $"/api/v1/projects/{project}/items", new ProjectItemRequest { Description = "Chairs", Quantity = 50, PlannedAmount = 100 });
            var entry = await PostAsync<TransactionResponse>(mine, "/api/v1/transactions", Expense(bank, shopping, 80, Today, project));

            // Someone else cannot see it, change it or tag to it.
            Assert.Empty((await theirs.GetFromJsonAsync<List<ProjectResponse>>("/api/v1/projects", Json))!);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/projects/{project}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PutAsJsonAsync($"/api/v1/projects/{project}", new ProjectRequest { Name = "Mine now" }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/projects/{project}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await theirs.PostAsJsonAsync($"/api/v1/projects/{project}/items", new ProjectItemRequest { Description = "Tables" }, Json)).StatusCode);

            var theirBank = await AccountAsync(theirs, "Bank", 100);
            var theirShopping = await CategoryAsync(theirs, "Shopping");
            var tagged = await theirs.PostAsJsonAsync("/api/v1/transactions", Expense(theirBank, theirShopping, 5, Today, project), Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tagged.StatusCode);
            Assert.Empty((await theirs.GetFromJsonAsync<PageResponse<TransactionResponse>>($"/api/v1/transactions?projectId={project}", Json))!.Items);

            // The download has the projects, their items and the tag on the entry.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            using (var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open()))
            {
                var root = json.RootElement;
                var row = Assert.Single(root.GetProperty("Projects").EnumerateArray());
                Assert.Equal("Wedding", row.GetProperty("Name").GetString());
                Assert.Equal("Active", row.GetProperty("Status").GetString());
                Assert.Equal("Chairs", Assert.Single(row.GetProperty("Items").EnumerateArray()).GetProperty("Description").GetString());
                Assert.Contains(root.GetProperty("Transactions").EnumerateArray(),
                    t => t.GetProperty("Id").GetInt32() == entry.Id && t.GetProperty("ProjectId").GetInt32() == project);

                using var reader = new StreamReader(archive.GetEntry("transactions.csv")!.Open());
                var csv = await reader.ReadToEndAsync();
                Assert.Contains("Project", csv.Split('\n')[0]);
                Assert.Contains("Wedding", csv);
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
                Assert.False(await context.Projects.IgnoreQueryFilters().AnyAsync(p => p.UserId == userId));
                Assert.False(await context.ProjectItems.IgnoreQueryFilters().AnyAsync(i => i.UserId == userId));
                Assert.False(await context.Transactions.IgnoreQueryFilters().AnyAsync(t => t.UserId == userId));
            }
        }

        // ---------- Helpers ----------

        private static TransactionRequest Expense(int account, int category, decimal amount, DateOnly date, int? project) => new()
        {
            ClientId = Guid.NewGuid(),
            Type = TransactionType.Expense,
            Date = date,
            Description = "Materials",
            Amount = amount,
            AccountId = account,
            CategoryId = category,
            ProjectId = project
        };

        /// <summary>Tagged spending straight from the ledger list, for the reconciliation.</summary>
        private static async Task<decimal> LedgerTotalAsync(HttpClient client, int project, DateOnly from, DateOnly to)
        {
            var page = (await client.GetFromJsonAsync<PageResponse<TransactionResponse>>(
                $"/api/v1/transactions?projectId={project}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&type=Expense", Json))!;
            return page.Items.Sum(t => t.Amount);
        }

        private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
        {
            var response = await client.PostAsJsonAsync(path, body, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>(Json))!;
        }

        private static async Task<int> CategoryAsync(HttpClient client, string name) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!.Single(c => c.Name == name).Id;

        private static async Task<int> AccountAsync(HttpClient client, string name, decimal opening)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name, Type = AccountType.Bank, Currency = Currency.USD, OpeningBalance = opening, OpeningDate = Periods.MonthStart(Today).AddMonths(-2)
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
