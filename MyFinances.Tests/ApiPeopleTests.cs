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
    /// People through the API the phone uses: lend, repay, reminders,
    /// gift or loan and the people report; nobody sees anyone else's
    /// people; the download has the new columns; closing takes them.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiPeopleTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiPeopleTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task Lend_repay_remind_and_the_report_agree_with_debts_and_stay_private()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();
            var bank = await AccountAsync(mine, "Bank", 500);

            // Lend from quick add, by name, with a due date already past.
            var lent = await mine.PostAsJsonAsync("/api/v1/people/lend", new LendRequest
            {
                Direction = DebtDirection.OwedToMe, Name = "Person A", Amount = 200, AccountId = bank,
                Date = Today.AddDays(-10), DueDate = Today.AddDays(-1)
            }, Json);
            Assert.Equal(HttpStatusCode.Created, lent.StatusCode);
            var change = (await lent.Content.ReadFromJsonAsync<PeopleChangeResponse>(Json))!;
            var id = change.Person.Person.CounterpartyId;
            Assert.True(change.Person.Person.IsOverdue);
            Assert.Equal(DebtType.Informal, Assert.Single(change.Person.Debts).Type);

            // Lending again: the gentle note comes back.
            var again = await mine.PostAsJsonAsync("/api/v1/people/lend", new LendRequest
            {
                Direction = DebtDirection.OwedToMe, CounterpartyId = id, Amount = 50, Currency = Currency.USD, Date = Today
            }, Json);
            Assert.Equal(HttpStatusCode.Created, again.StatusCode);
            Assert.Contains("still owes you $200.00", (await again.Content.ReadFromJsonAsync<PeopleChangeResponse>(Json))!.Note);

            // The debts module sees the same money.
            var debts = (await mine.GetFromJsonAsync<DebtsResponse>("/api/v1/debts", Json))!;
            Assert.Equal(250m, debts.TotalOwedToMe.Amount);

            // A part repayment with a note.
            var repay = await mine.PostAsJsonAsync($"/api/v1/people/{id}/repay", new PersonRepayRequest
            {
                Direction = DebtDirection.OwedToMe, Currency = Currency.USD, Amount = 100, AccountId = bank, Date = Today, Notes = "Half"
            }, Json);
            Assert.True(repay.IsSuccessStatusCode, await repay.Content.ReadAsStringAsync());
            var person = (await repay.Content.ReadFromJsonAsync<PeopleChangeResponse>(Json))!.Person;
            Assert.Equal(150m, person.Person.Amounts.Single().Net);
            Assert.Contains(person.Timeline, e => e.Kind == PersonEventKind.RepaidToYou && e.Notes == "Half");

            var list = (await mine.GetFromJsonAsync<PeopleResponse>("/api/v1/people", Json))!;
            Assert.Equal(150m, list.Totals.Single().OwedToMe);
            Assert.Equal(1, list.Overdue);

            // The report on today matches the debts module.
            var report = (await mine.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/people?to={Today:yyyy-MM-dd}", Json))!;
            var row = Assert.Single(report.Rows);
            Assert.Equal("Person A", row[0].Text);
            Assert.Equal(150m, row[2].Value);
            Assert.Equal(150m, report.Totals![4].Value);
            var debtsNow = (await mine.GetFromJsonAsync<DebtsResponse>("/api/v1/debts", Json))!;
            Assert.Equal(debtsNow.TotalOwedToMe.Amount, report.Totals[2].Value);

            // And on a day before the second loan and the repayment, as it stood then.
            var earlier = (await mine.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/people?to={Today.AddDays(-5):yyyy-MM-dd}", Json))!;
            Assert.Equal(200m, Assert.Single(earlier.Rows)[2].Value);

            // A reminder for today shows among the reminders the phone turns into notifications.
            var remind = await mine.PutAsJsonAsync($"/api/v1/people/{id}/reminder", new PersonReminderRequest { On = Today }, Json);
            Assert.True(remind.IsSuccessStatusCode, await remind.Content.ReadAsStringAsync());
            var reminders = (await mine.GetFromJsonAsync<List<ReminderResponse>>("/api/v1/reminders", Json))!;
            Assert.Contains(reminders, r => r.Kind == "people" && r.Id == id && r.Title.Contains("Person A"));

            // Nobody else sees, repays or reminds.
            Assert.Empty((await theirs.GetFromJsonAsync<PeopleResponse>("/api/v1/people", Json))!.People);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/people/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsJsonAsync($"/api/v1/people/{id}/repay",
                new PersonRepayRequest { Currency = Currency.USD, Amount = 1 }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PutAsJsonAsync($"/api/v1/people/{id}/reminder", new PersonReminderRequest(), Json)).StatusCode);
            Assert.DoesNotContain((await theirs.GetFromJsonAsync<List<ReminderResponse>>("/api/v1/reminders", Json))!, r => r.Kind == "people");

            // Gift or loan through the API: three payments to Cousin T, the third is a loan.
            var food = (await mine.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!.First(c => c.Kind == CategoryKind.Expense && c.IsActive).Id;
            TransactionResponse? last = null;
            for (var i = 0; i < 3; i++)
            {
                var posted = await mine.PostAsJsonAsync("/api/v1/transactions", new TransactionRequest
                {
                    ClientId = Guid.NewGuid(), Type = TransactionType.Expense, Date = Today, Description = "To Cousin T",
                    Amount = 20, AccountId = bank, CategoryId = food, Counterparty = "Cousin T"
                }, Json);
                Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync());
                last = (await posted.Content.ReadFromJsonAsync<TransactionResponse>(Json))!;
            }

            var ask = (await mine.GetFromJsonAsync<GiftOrLoanAsk>($"/api/v1/people/ask?clientId={last!.ClientId}", Json))!;
            Assert.Equal(3, ask.Count);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/people/ask?transactionId={last.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsJsonAsync("/api/v1/people/gift-or-loan",
                new GiftOrLoanRequest { TransactionId = last.Id, Answer = GiftOrLoanAnswer.Loan }, Json)).StatusCode);

            var loan = await mine.PostAsJsonAsync("/api/v1/people/gift-or-loan", new GiftOrLoanRequest { TransactionId = last.Id, Answer = GiftOrLoanAnswer.Loan }, Json);
            Assert.True(loan.IsSuccessStatusCode, await loan.Content.ReadAsStringAsync());
            Assert.Equal(20m, (await loan.Content.ReadFromJsonAsync<PeopleChangeResponse>(Json))!.Person.Person.Amounts.Single().OwedToMe);
            // 500 less 200 lent from the bank, plus 100 repaid into it, less the three payments; the loan changes nothing.
            Assert.Equal(340m, (await mine.GetFromJsonAsync<AccountResponse>($"/api/v1/accounts/{bank}", Json))!.Balance);

            // The download has the new columns.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            using (var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open()))
            {
                var root = json.RootElement;
                var a = root.GetProperty("PayersAndPayees").EnumerateArray().Single(p => p.GetProperty("Name").GetString() == "Person A");
                Assert.Equal(Today.ToString("yyyy-MM-dd"), a.GetProperty("RemindOn").GetString());
                Assert.True(a.TryGetProperty("GiftAskAfter", out _));
                Assert.Contains(root.GetProperty("Debts").EnumerateArray(), d => d.GetProperty("FromExpenseCategoryId").ValueKind == JsonValueKind.Number);
            }

            // Closing the account takes the people and their debts with it.
            int userId;
            using (var scope = _factory.Services.CreateScope())
                userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;

            var closed = await mine.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.False(await context.Counterparties.IgnoreQueryFilters().AnyAsync(c => c.UserId == userId));
                Assert.False(await context.Debts.IgnoreQueryFilters().AnyAsync(d => d.UserId == userId));
                Assert.False(await context.DebtPayments.IgnoreQueryFilters().AnyAsync(p => p.UserId == userId));
            }
        }

        [Fact]
        public async Task Lending_without_a_person_is_refused_and_repaying_too_much_counts_the_extra_as_interest()
        {
            var (mine, _) = await SignedInAsync();

            var nobody = await mine.PostAsJsonAsync("/api/v1/people/lend", new LendRequest { Amount = 10, Date = Today }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, nobody.StatusCode);

            var lent = await mine.PostAsJsonAsync("/api/v1/people/lend", new LendRequest
            {
                Direction = DebtDirection.IOwe, Name = "Person B", Amount = 80, Currency = Currency.USD, Date = Today
            }, Json);
            var id = (await lent.Content.ReadFromJsonAsync<PeopleChangeResponse>(Json))!.Person.Person.CounterpartyId;

            var tooMuch = await mine.PostAsJsonAsync($"/api/v1/people/{id}/repay", new PersonRepayRequest
            {
                Direction = DebtDirection.IOwe, Currency = Currency.USD, Amount = 81, Date = Today
            }, Json);
            Assert.True(tooMuch.IsSuccessStatusCode, await tooMuch.Content.ReadAsStringAsync());
            Assert.Contains("extra $1.00 is recorded as interest you paid", await tooMuch.Content.ReadAsStringAsync());

            var person = (await mine.GetFromJsonAsync<PersonLedgerResponse>($"/api/v1/people/{id}", Json))!;
            var debt = person.Debts.Single();
            Assert.Equal(DebtStatus.Settled, debt.Status);
            Assert.Equal(80m, debt.PrincipalPaid);
            Assert.Equal(1m, debt.InterestPaid);
        }

        // ---------- Helpers ----------

        private static async Task<int> AccountAsync(HttpClient client, string name, decimal opening)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name, Type = AccountType.Bank, Currency = Currency.USD, OpeningBalance = opening, OpeningDate = Today.AddMonths(-2)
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
