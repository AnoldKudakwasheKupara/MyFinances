using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
    /// <summary>The reports API, called as the Android app calls it.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiReportsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private static readonly string[] Keys =
        [
            "income", "expenses", "income-vs-expenses", "spending-by-category",
            "spending-by-group", "income-by-source", "spending-by-recipient", "spending-by-member", "family-support-and-giving", "habit-spending", "insights", "intent", "account-balances",
            "cash-flow", "plan-vs-actual", "budget-performance", "savings", "savings-goals", "debt-summary", "people", "projects", "investments", "net-worth", "financial-position"
        ];

        private const string Range = "from=2026-10-01&to=2026-11-30";

        private readonly ApiFactory _factory;

        public ApiReportsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task The_list_has_every_report()
        {
            var client = await SignedInAsync();

            var reports = await client.GetFromJsonAsync<List<ReportInfo>>("/api/v1/reports", Json);

            Assert.Equal(Keys, reports!.Select(r => r.Key));
            Assert.False(reports.Single(r => r.Key == "net-worth").UsesRange);
        }

        [Fact]
        public async Task Every_report_opens_for_a_new_person_with_some_transactions()
        {
            var client = await WithTransactionsAsync();

            foreach (var key in Keys)
            {
                var response = await client.GetAsync($"/api/v1/reports/{key}?{Range}");
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key}: {response.StatusCode}");

                var report = (await response.Content.ReadFromJsonAsync<ReportResponse>(Json))!;
                Assert.Equal(key, report.Report.Key);
                Assert.NotEmpty(report.Columns);
                Assert.Equal(5, report.Presets.Count);
            }
        }

        [Fact]
        public async Task A_report_carries_the_same_figures_as_the_website()
        {
            var client = await WithTransactionsAsync();

            var report = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/income-vs-expenses?{Range}", Json))!;

            Assert.Equal(new DateOnly(2026, 10, 1), report.From);
            Assert.Equal(new DateOnly(2026, 11, 30), report.To);
            Assert.Equal(2, report.Rows.Count);
            Assert.Equal(1000m, report.Figures.Single(f => f.Label == "Income").Value);
            Assert.Equal(150.50m, report.Figures.Single(f => f.Label == "Expenses").Value);

            Assert.NotNull(report.Chart);
            Assert.Equal("flows", report.Chart!.Kind);
            Assert.Equal(2, report.Chart.Labels.Count);
            Assert.Equal(1000m, report.Chart.Series.Single(s => s.Name == "Income").Values.Sum());

            var expenses = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/expenses?{Range}", Json))!;
            Assert.Equal("share", expenses.Chart!.Kind);
            Assert.Equal(150.50m, expenses.Chart.Series.Single().Values.Sum());
        }

        [Fact]
        public async Task Reports_download_as_csv_and_pdf()
        {
            var client = await WithTransactionsAsync();

            var csv = await client.GetAsync($"/api/v1/reports/expenses/csv?{Range}");
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
            Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
            Assert.Equal("expenses-2026-10-01-to-2026-11-30.csv", csv.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync());
            Assert.Contains("Expenses", text);
            Assert.Contains("150.5", text);

            var pdf = await client.GetAsync($"/api/v1/reports/net-worth/pdf?{Range}");
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
            Assert.Equal("net-worth-2026-11-30.pdf", pdf.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            var bytes = await pdf.Content.ReadAsByteArrayAsync();
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        }

        [Fact]
        public async Task An_unknown_report_is_not_found()
        {
            var client = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/reports/nothing")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/reports/nothing/csv")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/reports/nothing/pdf")).StatusCode);
        }

        [Fact]
        public async Task Reports_need_a_token()
        {
            var response = await Client().GetAsync("/api/v1/reports/income");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Dates_the_wrong_way_round_are_swapped()
        {
            var client = await SignedInAsync();

            var report = (await client.GetFromJsonAsync<ReportResponse>("/api/v1/reports/income?from=2026-11-30&to=2026-10-01", Json))!;

            Assert.Equal(new DateOnly(2026, 10, 1), report.From);
            Assert.Equal(new DateOnly(2026, 11, 30), report.To);
            Assert.Empty(report.Rows);
            Assert.Null(report.Chart);
        }

        // ---------- Helpers ----------

        private async Task<HttpClient> WithTransactionsAsync()
        {
            var client = await SignedInAsync();

            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = "Wallet",
                OpeningBalance = 200,
                OpeningDate = new DateOnly(2026, 1, 1)
            }, Json);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var account = (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;

            var categories = (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!;

            async Task RecordAsync(TransactionType type, decimal amount, string description, DateOnly on)
            {
                var r = await client.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
                {
                    Type = type,
                    Date = on,
                    Description = description,
                    Amount = amount,
                    AccountId = account,
                    CategoryId = categories.First(c => c.Kind == (type == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense)).Id
                }, Json);

                Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            }

            await RecordAsync(TransactionType.Income, 1000m, "Salary", new DateOnly(2026, 10, 25));
            await RecordAsync(TransactionType.Expense, 100m, "Groceries", new DateOnly(2026, 10, 28));
            await RecordAsync(TransactionType.Expense, 50.50m, "Fuel", new DateOnly(2026, 11, 3));

            return client;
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
    }
}
