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
    /// <summary>The app's savings goals, called over HTTP as the Android app calls them.</summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiGoalsTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiGoalsTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => DateOnly.FromDateTime(Clock.Now);

        [Fact]
        public async Task A_goal_is_made_listed_changed_and_deleted()
        {
            var client = await SignedInAsync();

            var ideas = (await client.GetFromJsonAsync<List<GoalIdea>>("/api/v1/goals/ideas", Json))!;
            Assert.Contains(ideas, i => i.Example == "Emergency Fund" && i.Icon == "shield-check");

            var created = await client.PostAsJsonAsync("/api/v1/goals", new GoalRequest
            {
                Name = "Emergency Fund",
                Icon = "shield-check",
                TargetAmount = 1000,
                Currency = Currency.USD,
                TargetDate = Today.AddYears(1)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var goal = (await created.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal;
            Assert.Equal(GoalStatus.Active, goal.Status);
            Assert.Equal(1000m, goal.Remaining);
            Assert.NotNull(goal.MonthlyNeeded);

            var listed = Assert.Single((await client.GetFromJsonAsync<List<GoalResponse>>("/api/v1/goals", Json))!);
            Assert.Equal("Emergency Fund", listed.Name);
            Assert.Equal(0m, listed.Percent);

            var updated = await client.PutAsJsonAsync($"/api/v1/goals/{goal.Id}", new GoalRequest
            {
                Name = "Rainy day",
                Icon = "not-an-icon",
                TargetAmount = 500,
                Currency = Currency.USD,
                Status = GoalStatus.Paused
            }, Json);

            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            var changed = (await updated.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal;
            Assert.Equal("Rainy day", changed.Name);
            Assert.Equal("piggy-bank", changed.Icon);
            Assert.Equal(GoalStatus.Paused, changed.Status);
            Assert.Null(changed.TargetDate);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/goals/{goal.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/goals/{goal.Id}")).StatusCode);
        }

        [Fact]
        public async Task Goals_are_refused_as_on_the_website()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 100);

            var nameless = await client.PostAsJsonAsync("/api/v1/goals", new GoalRequest { Name = "", TargetAmount = 10 }, Json);
            Assert.Equal(HttpStatusCode.BadRequest, nameless.StatusCode);

            var otherCurrency = await client.PostAsJsonAsync("/api/v1/goals", new GoalRequest
            {
                Name = "Holiday",
                TargetAmount = 10,
                Currency = Currency.ZAR,
                AccountId = bank
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, otherCurrency.StatusCode);

            Assert.Empty((await client.GetFromJsonAsync<List<GoalResponse>>("/api/v1/goals", Json))!);
        }

        [Fact]
        public async Task Contributions_move_money_and_reach_the_goal()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 1000);
            // The savings account already holds 100 that no goal has.
            var savings = await AccountAsync(client, "Savings", 100);
            var goal = await GoalAsync(client, "Car", 300, savings);

            // Moved from the bank into the goal's own account: a transfer.
            var moved = await ContributeAsync(client, goal, new ContributionRequest { Amount = 200, OtherAccountId = bank, Date = Today });
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
            var detail = (await moved.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!;
            var entry = Assert.Single(detail.Contributions);
            Assert.True(entry.MovedMoney);
            Assert.Equal("Bank", entry.FromAccountName);
            Assert.Equal("Savings", entry.ToAccountName);
            Assert.Equal(800m, await BalanceAsync(client, bank));
            Assert.Equal(300m, await BalanceAsync(client, savings));

            // Earmarking more than the account holds outside its goals is refused.
            var tooMuch = await ContributeAsync(client, goal, new ContributionRequest { Amount = 150 });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.StatusCode);
            Assert.Contains("$100.00 not set aside", await tooMuch.Content.ReadAsStringAsync());

            // Earmarked only: no money moves, and the goal is reached.
            var earmarked = await ContributeAsync(client, goal, new ContributionRequest { Amount = 100, Notes = "Bonus" });
            detail = (await earmarked.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!;
            Assert.Equal(GoalStatus.Achieved, detail.Goal.Status);
            Assert.Equal(300m, detail.Goal.Saved);
            Assert.Equal(100m, detail.Goal.Percent);
            Assert.EndsWith("Goal reached!", detail.Message);
            Assert.False(detail.Contributions.First(c => c.Notes == "Bonus").MovedMoney);

            // A negative amount takes money back out.
            var withdrawn = await ContributeAsync(client, goal, new ContributionRequest { Amount = -50 });
            detail = (await withdrawn.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!;
            Assert.Equal(250m, detail.Goal.Saved);
            Assert.Equal(GoalStatus.Active, detail.Goal.Status);
            Assert.Contains(detail.Contributions, c => c.Amount == -50);

            // A goal whose money moved cannot be deleted.
            var delete = await client.DeleteAsync($"/api/v1/goals/{goal}");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, delete.StatusCode);

            // Removing the transfer entry undoes the transfer too.
            var removed = await client.DeleteAsync($"/api/v1/goals/{goal}/contributions/{entry.Id}");
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
            detail = (await removed.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!;
            Assert.Equal(50m, detail.Goal.Saved);
            Assert.Equal(1000m, await BalanceAsync(client, bank));
            Assert.Equal(100m, await BalanceAsync(client, savings));

            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/goals/{goal}/contributions/{entry.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/goals/{goal}")).StatusCode);
        }

        [Fact]
        public async Task Contributions_are_refused_as_on_the_website()
        {
            var client = await SignedInAsync();
            var goal = await GoalAsync(client, "Holiday", 500, accountId: null);

            var tooMuch = await ContributeAsync(client, goal, new ContributionRequest { Amount = 10, Withdraw = true });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.StatusCode);

            var zero = await ContributeAsync(client, goal, new ContributionRequest { Amount = 0 });
            Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);

            Assert.Equal(HttpStatusCode.NotFound, (await ContributeAsync(client, 999999, new ContributionRequest { Amount = 10 })).StatusCode);

            var detail = (await client.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{goal}", Json))!;
            Assert.Empty(detail.Contributions);
        }

        [Fact]
        public async Task Money_taken_from_an_account_for_a_goal_with_no_account_moves_into_a_savings_account_for_it()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 1000);
            var goal = await GoalAsync(client, "Holiday", 500, accountId: null);

            // Set aside earlier, without moving anything.
            Assert.Equal(HttpStatusCode.OK, (await ContributeAsync(client, goal, new ContributionRequest { Amount = 40, Date = Today })).StatusCode);
            Assert.Equal(1000m, await BalanceAsync(client, bank));

            // That money never left the bank, so a withdrawal cannot put any back.
            var noAccount = await ContributeAsync(client, goal, new ContributionRequest { Amount = 10, Withdraw = true, OtherAccountId = bank, Date = Today });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, noAccount.StatusCode);
            Assert.StartsWith("This goal's money is still in your accounts",
                (await noAccount.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("title").GetString());

            var moved = await ContributeAsync(client, goal, new ContributionRequest { Amount = 60, OtherAccountId = bank, Date = Today });
            Assert.True(moved.StatusCode == HttpStatusCode.OK, await moved.Content.ReadAsStringAsync());

            // The goal now has its own savings account. Only the 60 moved: the 40 set aside before is not taken from
            // the bank, since where it is kept is not known (3.4 took it, and pushed a nearly empty account far below zero).
            var detail = (await client.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{goal}", Json))!;
            var own = Assert.IsType<int>(detail.Goal.AccountId);
            Assert.Equal("Holiday savings", detail.Goal.AccountName);
            Assert.Equal(100m, detail.Goal.Saved);
            Assert.Equal(940m, await BalanceAsync(client, bank));
            Assert.Equal(60m, await BalanceAsync(client, own));

            // A move, not spending: the total across accounts (net worth) is unchanged and nothing is an expense or income.
            var accounts = (await client.GetFromJsonAsync<List<AccountResponse>>("/api/v1/accounts", Json))!;
            Assert.Equal(1000m, accounts.Sum(a => a.Balance));
            Assert.Equal(AccountType.Savings, accounts.Single(a => a.Id == own).Type);
            // The goal's account is set aside, not available: marked for the goal and left out of the Accounts totals.
            Assert.True(accounts.Single(a => a.Id == own).ForGoal);
            Assert.False(accounts.Single(a => a.Id == bank).ForGoal);
            Assert.Equal(940m, (await client.GetFromJsonAsync<AccountTotalsResponse>("/api/v1/accounts/totals", Json))!.Total);

            // Withdrawing now puts money back into the account picked.
            var back = await ContributeAsync(client, goal, new ContributionRequest { Amount = 25, Withdraw = true, OtherAccountId = bank, Date = Today });
            Assert.Equal(HttpStatusCode.OK, back.StatusCode);
            Assert.Equal(965m, await BalanceAsync(client, bank));
            Assert.Equal(35m, await BalanceAsync(client, own));
            Assert.Equal(75m, (await client.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{goal}", Json))!.Goal.Saved);
        }

        [Fact]
        public async Task A_goal_never_takes_more_than_an_account_holds()
        {
            var client = await SignedInAsync();
            var wallet = await AccountAsync(client, "EcoCash", 72);
            var goal = await GoalAsync(client, "Car", 10000, accountId: null);

            var tooMuch = await ContributeAsync(client, goal, new ContributionRequest { Amount = 100, OtherAccountId = wallet, Date = Today });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.StatusCode);
            Assert.StartsWith("EcoCash has $72.00, less than $100.00",
                (await tooMuch.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("title").GetString());

            // Refused before anything was made: no account opened for the goal, nothing moved.
            var detail = (await client.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{goal}", Json))!;
            Assert.Null(detail.Goal.AccountId);
            Assert.Single((await client.GetFromJsonAsync<List<AccountResponse>>("/api/v1/accounts", Json))!);
            Assert.Equal(72m, await BalanceAsync(client, wallet));
        }

        [Fact]
        public async Task A_contribution_sent_twice_with_one_key_is_recorded_once()
        {
            var client = await SignedInAsync();
            var bank = await AccountAsync(client, "Bank", 1000);
            var savings = await AccountAsync(client, "Savings", 0);
            var goal = await GoalAsync(client, "House", 5000, savings);
            var key = Guid.NewGuid();

            var request = new ContributionRequest { Amount = 75, OtherAccountId = bank, Date = Today };

            var first = await ContributeAsync(client, goal, request, key);
            var second = await ContributeAsync(client, goal, request, key);

            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);

            var detail = (await client.GetFromJsonAsync<GoalDetailResponse>($"/api/v1/goals/{goal}", Json))!;
            Assert.Single(detail.Contributions);
            Assert.Equal(75m, detail.Goal.Saved);
            Assert.Equal(925m, await BalanceAsync(client, bank));
        }

        [Fact]
        public async Task Someone_else_s_goal_is_not_found()
        {
            var alice = await SignedInAsync();
            var goal = await GoalAsync(alice, "Mine", 100, accountId: null);

            var bob = await SignedInAsync();

            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/v1/goals/{goal}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ContributeAsync(bob, goal, new ContributionRequest { Amount = 5 })).StatusCode);
            Assert.Empty((await bob.GetFromJsonAsync<List<GoalResponse>>("/api/v1/goals", Json))!);
        }

        // ---------- Helpers ----------

        private static async Task<int> GoalAsync(HttpClient client, string name, decimal target, int? accountId)
        {
            var response = await client.PostAsJsonAsync("/api/v1/goals", new GoalRequest
            {
                Name = name,
                TargetAmount = target,
                Currency = Currency.USD,
                AccountId = accountId
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<GoalDetailResponse>(Json))!.Goal.Id;
        }

        private static Task<HttpResponseMessage> ContributeAsync(HttpClient client, int goal, ContributionRequest request, Guid? key = null)
        {
            var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/goals/{goal}/contributions")
            {
                Content = JsonContent.Create(request, options: Json)
            };

            if (key != null)
                message.Headers.Add(ApiHeaders.IdempotencyKey, key.ToString());

            return client.SendAsync(message);
        }

        private static async Task<decimal> BalanceAsync(HttpClient client, int account) =>
            (await client.GetFromJsonAsync<AccountResponse>($"/api/v1/accounts/{account}", Json))!.Balance;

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

        private static async Task<int> AccountAsync(HttpClient client, string name, decimal opening)
        {
            var response = await client.PostAsJsonAsync("/api/v1/accounts", new AccountRequest
            {
                Name = name,
                OpeningBalance = opening,
                OpeningDate = new DateOnly(2020, 1, 1)
            }, Json);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!.Id;
        }
    }
}
