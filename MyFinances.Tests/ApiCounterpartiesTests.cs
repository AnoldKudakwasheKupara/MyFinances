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
    /// <summary>Payers and payees, category groups and the reports built on them.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiCounterpartiesTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiCounterpartiesTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task A_name_typed_on_an_entry_becomes_one_payee_whatever_its_spacing_or_case()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var food = await CategoryIdAsync(client, "Food and Groceries");

            var first = await SaveAsync(client, Expense(bank, food, 25, counterparty: "  OK   Mart "));
            Assert.Equal("OK Mart", first.CounterpartyName);

            var second = await SaveAsync(client, Expense(bank, food, 15, counterparty: "ok mart"));
            Assert.Equal(first.CounterpartyId, second.CounterpartyId);

            var people = (await client.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!;
            var mart = Assert.Single(people);
            Assert.Equal("OK Mart", mart.Name);
            Assert.Equal(2, mart.ExpenseCount);
            Assert.Equal(40, mart.Paid);

            // By id works too, and the list can be narrowed to one payee.
            await SaveAsync(client, Expense(bank, food, 5, counterpartyId: mart.Id));

            var page = (await client.GetFromJsonAsync<PageResponse<TransactionResponse>>($"/api/v1/transactions?counterpartyId={mart.Id}", Json))!;
            Assert.Equal(3, page.TotalCount);
        }

        [Fact]
        public async Task A_transfer_never_names_a_payee()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var cash = await AccountAsync(client, "Cash");

            var saved = await SaveAsync(client, new TransactionRequest
            {
                Type = TransactionType.Transfer, Date = new DateOnly(2026, 3, 1), Description = "To cash",
                Amount = 10, AccountId = bank, ToAccountId = cash, Counterparty = "Somebody"
            });

            Assert.Null(saved.CounterpartyId);
            Assert.Empty((await client.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!);
        }

        [Fact]
        public async Task Someone_elses_payee_cannot_be_used()
        {
            var mine = await SignedInAsync();
            var theirs = await SignedInAsync();

            var their = await CreateAsync(theirs, "Their landlord");

            var response = await mine.PostAsJsonAsync("/api/v1/transactions",
                Expense(await AccountAsync(mine), await CategoryIdAsync(mine, "Rent and Accommodation"), 100, counterpartyId: their.Id), Json);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await mine.GetAsync($"/api/v1/counterparties/{their.Id}")).StatusCode);
        }

        [Fact]
        public async Task A_payee_is_renamed_merged_and_deleted_without_any_amount_changing()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var support = await CategoryIdAsync(client, "Family Support");

            await SaveAsync(client, Expense(bank, support, 50, counterparty: "Mai Tendai"));
            await SaveAsync(client, Expense(bank, support, 30, counterparty: "Mother"));

            var people = (await client.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!;
            var mai = people.Single(p => p.Name == "Mai Tendai");
            var mother = people.Single(p => p.Name == "Mother");

            // A name already on the list is refused, with a pointer to merging.
            var clash = await client.PutAsJsonAsync($"/api/v1/counterparties/{mother.Id}",
                new CounterpartyRequest { Name = "mai tendai" }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, clash.StatusCode);

            var renamed = await client.PutAsJsonAsync($"/api/v1/counterparties/{mai.Id}",
                new CounterpartyRequest { Name = "Mai Tendai (Mum)", Kind = CounterpartyKind.Person, Relationship = "Family" }, Json);
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

            // Used, so it cannot simply be deleted.
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.DeleteAsync($"/api/v1/counterparties/{mother.Id}")).StatusCode);

            var merged = await client.PostAsJsonAsync($"/api/v1/counterparties/{mother.Id}/merge",
                new CounterpartyMergeRequest { IntoId = mai.Id }, Json);
            Assert.Equal(HttpStatusCode.OK, merged.StatusCode);

            var after = (await client.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!;
            var mum = Assert.Single(after);
            Assert.Equal("Mai Tendai (Mum)", mum.Name);
            Assert.Equal("Family", mum.Relationship);
            Assert.Equal(2, mum.ExpenseCount);
            Assert.Equal(80, mum.Paid);

            var unused = await CreateAsync(client, "Nobody yet");
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/counterparties/{unused.Id}")).StatusCode);
        }

        [Fact]
        public async Task A_debt_and_its_repayments_line_up_with_the_person()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, opening: 1000);

            var debt = await client.PostAsJsonAsync("/api/v1/debts", new DebtRequest
            {
                Direction = DebtDirection.OwedToMe, Description = "School fees loan", Counterparty = "Cousin Rudo",
                Type = DebtType.Informal, OriginalAmount = 200, Currency = Currency.USD,
                StartDate = new DateOnly(2026, 2, 1), DisbursementAccountId = bank
            }, Json);
            Assert.Equal(HttpStatusCode.Created, debt.StatusCode);
            var debtId = (await debt.Content.ReadFromJsonAsync<DebtDetailsResponse>(Json))!.Debt.Id;

            var paid = await client.PostAsJsonAsync($"/api/v1/debts/{debtId}/payments",
                new DebtPaymentRequest { Date = new DateOnly(2026, 3, 1), Principal = 50, AccountId = bank }, Json);
            Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync());

            // An entry typed later with the same name finds the same person.
            await SaveAsync(client, Expense(bank, await CategoryIdAsync(client, "Family Support"), 20, counterparty: "cousin rudo"));

            var rudo = Assert.Single((await client.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!);
            Assert.Equal(1, rudo.DebtCount);
            Assert.Equal(1, rudo.ExpenseCount);

            var theirs = (await client.GetFromJsonAsync<PageResponse<TransactionResponse>>($"/api/v1/transactions?counterpartyId={rudo.Id}", Json))!;
            Assert.Equal(3, theirs.TotalCount); // lent, repaid, and the support entry

            var shown = (await client.GetFromJsonAsync<DebtDetailsResponse>($"/api/v1/debts/{debtId}", Json))!.Debt;
            Assert.Equal(rudo.Id, shown.CounterpartyId);
        }

        [Fact]
        public async Task The_source_and_recipient_reports_add_up_to_the_ledger_to_the_cent()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client);
            var salary = await CategoryIdAsync(client, "Salary", CategoryKind.Income);
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var church = await CategoryIdAsync(client, "Church and Donations");

            await SaveAsync(client, Income(bank, salary, 1500.10m, "Acme Ltd"));
            await SaveAsync(client, Income(bank, salary, 99.99m, null));
            await SaveAsync(client, Expense(bank, food, 120.33m, counterparty: "OK Mart"));
            await SaveAsync(client, Expense(bank, food, 7.07m, counterparty: "OK Mart"));
            await SaveAsync(client, Expense(bank, church, 150, counterparty: "Church"));
            await SaveAsync(client, Expense(bank, food, 3.5m));

            const string range = "?from=2026-03-01&to=2026-03-31";

            var income = await ReportAsync(client, "income" + range);
            var sources = await ReportAsync(client, "income-by-source" + range);
            Assert.Equal(Total(income, 2), Total(sources, 2));
            Assert.Equal(1600.09m, Total(sources, 2));
            Assert.Equal("Acme Ltd", sources.Rows[0][0].Text);
            Assert.Equal("Nobody named", sources.Rows[^1][0].Text);

            var expenses = await ReportAsync(client, "expenses" + range);
            var recipients = await ReportAsync(client, "spending-by-recipient" + range);
            Assert.Equal(Total(expenses, 2), Total(recipients, 2));
            Assert.Equal(280.90m, Total(recipients, 2));
            Assert.Equal(127.40m, recipients.Rows.Single(r => r[0].Text == "OK Mart")[2].Value);

            var groups = await ReportAsync(client, "spending-by-group" + range);
            Assert.Equal(Total(expenses, 2), Total(groups, 2));
            Assert.Equal(130.90m, groups.Rows.Single(r => r[0].Text == "Needs")[2].Value);
            Assert.Equal(150m, groups.Rows.Single(r => r[0].Text == "Giving")[2].Value);
        }

        [Fact]
        public async Task Spending_categories_get_a_group_from_their_name_until_it_is_checked()
        {
            var client = await SignedInAsync();

            var all = (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!;
            Assert.Equal(CategoryGroup.Needs, all.Single(c => c.Name == "Food and Groceries").Group);
            Assert.Equal(CategoryGroup.FamilySupport, all.Single(c => c.Name == "Family Support").Group);
            Assert.Equal(CategoryGroup.Giving, all.Single(c => c.Name == "Church and Donations").Group);
            Assert.Equal(CategoryGroup.DebtRepayment, all.Single(c => c.Name == "Loan Repayments").Group);
            Assert.Equal(CategoryGroup.Household, all.Single(c => c.Name == "Education").Group);
            Assert.Null(all.Single(c => c.Name == "Salary").Group);

            var rows = (await client.GetFromJsonAsync<List<CategoryRowResponse>>("/api/v1/categories/manage", Json))!;
            Assert.DoesNotContain(rows, r => r.GroupChosen);

            // Changed by hand, it stays; a later change without a group keeps it.
            var shopping = all.Single(c => c.Name == "Shopping");
            await client.PutAsJsonAsync($"/api/v1/categories/{shopping.Id}",
                new CategoryRequest { Name = "Shopping", Kind = CategoryKind.Expense, Icon = "bag", Group = CategoryGroup.Needs }, Json);
            await client.PutAsJsonAsync($"/api/v1/categories/{shopping.Id}",
                new CategoryRequest { Name = "Shops", Kind = CategoryKind.Expense, Icon = "bag" }, Json);

            Assert.Equal(CategoryGroup.Needs, (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/categories/{shopping.Id}", Json))!.Group);

            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/categories/groups/confirm", null)).StatusCode);

            rows = (await client.GetFromJsonAsync<List<CategoryRowResponse>>("/api/v1/categories/manage", Json))!;
            Assert.All(rows.Where(r => r.Kind == CategoryKind.Expense), r => Assert.True(r.GroupChosen));
            Assert.All(rows.Where(r => r.Kind == CategoryKind.Income), r => Assert.Null(r.Group));
        }

        [Fact]
        public void Group_guesses_follow_the_words_in_the_name()
        {
            Assert.Equal(CategoryGroup.FamilySupport, CategoryGroups.Guess("Black tax"));
            Assert.Equal(CategoryGroup.Giving, CategoryGroups.Guess("Tithe"));
            Assert.Equal(CategoryGroup.Household, CategoryGroups.Guess("School fees"));
            Assert.Equal(CategoryGroup.Wants, CategoryGroups.Guess("Takeaways"));
            Assert.Equal(CategoryGroup.Other, CategoryGroups.Guess("Miscellaneous"));
            Assert.Equal("MAI TENDAI", Counterparties.Normalize("  mai   Tendai "));
        }

        // ---------- Helpers ----------

        private static TransactionRequest Expense(int account, int category, decimal amount, string? counterparty = null, int? counterpartyId = null) => new()
        {
            Type = TransactionType.Expense, Date = new DateOnly(2026, 3, 10), Description = "Spent",
            Amount = amount, AccountId = account, CategoryId = category, Counterparty = counterparty, CounterpartyId = counterpartyId
        };

        private static TransactionRequest Income(int account, int category, decimal amount, string? counterparty) => new()
        {
            Type = TransactionType.Income, Date = new DateOnly(2026, 3, 5), Description = "Pay",
            Amount = amount, AccountId = account, CategoryId = category, Counterparty = counterparty
        };

        private static decimal Total(ReportResponse report, int column) => report.Totals![column].Value!.Value;

        private static async Task<ReportResponse> ReportAsync(HttpClient client, string keyAndRange) =>
            (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/{keyAndRange}", Json))!;

        private static async Task<TransactionResponse> SaveAsync(HttpClient client, TransactionRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/transactions", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TransactionResponse>(Json))!;
        }

        private static async Task<CounterpartyResponse> CreateAsync(HttpClient client, string name)
        {
            var response = await client.PostAsJsonAsync("/api/v1/counterparties", new CounterpartyRequest { Name = name }, Json);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<CounterpartyResponse>(Json))!;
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
