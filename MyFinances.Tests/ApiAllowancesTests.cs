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
    /// Allowances, giving and rebalancing through the API the phone uses:
    /// standing arrangements inside and outside, the "outside the usual
    /// arrangement" tap, giving sub-lines, moves between lines with the
    /// saving guard and undo, the family support and giving report against
    /// the ledger, the data download, closing an account and privacy.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiAllowancesTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiAllowancesTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        private static DateOnly MonthStart => Periods.MonthStart(Today);

        // ---------- Standing arrangements ----------

        [Fact]
        public async Task Payments_beyond_an_arrangement_count_outside_it_and_a_marked_request_counts_outside_in_full()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var family = await CategoryIdAsync(client, "Family Support");
            var gogo = await PayeeAsync(client, "Gogo");

            var saved = await client.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement",
                new ArrangementRequest { Amount = 100, Currency = Currency.USD, Frequency = ArrangementFrequency.Monthly, Note = "Groceries money" }, Json);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.Equal("$100.00 a month", (await saved.Content.ReadFromJsonAsync<ArrangementResponse>(Json))!.Summary);

            await SaveAsync(client, Expense(bank, family, 60, gogo));
            await SaveAsync(client, Expense(bank, family, 70, gogo));
            var request = await SaveAsync(client, Expense(bank, family, 25, gogo, outside: true));
            Assert.True(request.OutsideArrangement);

            var party = (await client.GetFromJsonAsync<CounterpartyResponse>($"/api/v1/counterparties/{gogo}", Json))!;
            var now = party.Arrangement!.ThisPeriod;
            Assert.Equal(155m, now.Paid);
            Assert.Equal(100m, now.Inside);
            Assert.Equal(55m, now.Outside);
            Assert.Equal(0m, now.Left);
            Assert.Equal(55m, party.Arrangement.OutsideThisYear);
            Assert.Equal(100m, party.Arrangement.InsideThisYear);

            // The list carries it too, for quick add.
            var list = (await client.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!;
            Assert.Equal(55m, list.Single(c => c.Id == gogo).Arrangement!.ThisPeriod.Outside);

            // An edit that leaves the tap out (older apps) keeps it; false clears it.
            var edit = Expense(bank, family, 25, gogo);
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/transactions/{request.Id}", edit, Json)).StatusCode);
            Assert.True((await client.GetFromJsonAsync<TransactionResponse>($"/api/v1/transactions/{request.Id}", Json))!.OutsideArrangement);

            edit.OutsideArrangement = false;
            await client.PutAsJsonAsync($"/api/v1/transactions/{request.Id}", edit, Json);
            Assert.Equal(55m, (await client.GetFromJsonAsync<ArrangementResponse>($"/api/v1/counterparties/{gogo}/arrangement", Json))!.ThisPeriod.Outside);

            // The tap means nothing to someone with no arrangement, or on income.
            var shop = await SaveAsync(client, Expense(bank, family, 5, await PayeeAsync(client, "Corner shop"), outside: true));
            Assert.Null(shop.OutsideArrangement);

            // Case by case: each request may go up to the agreed amount.
            await client.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement",
                new ArrangementRequest { Amount = 50, Currency = Currency.USD, Frequency = ArrangementFrequency.CaseByCase }, Json);
            var cases = (await client.GetFromJsonAsync<ArrangementResponse>($"/api/v1/counterparties/{gogo}/arrangement", Json))!.ThisPeriod;
            Assert.Equal(10m + 20m + 0m, cases.Outside);
            Assert.Equal(50m, cases.Left);

            var refused = await client.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement", new ArrangementRequest { Amount = 0 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/counterparties/{gogo}/arrangement")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/counterparties/{gogo}/arrangement")).StatusCode);
            Assert.Null((await client.GetFromJsonAsync<CounterpartyResponse>($"/api/v1/counterparties/{gogo}", Json))!.Arrangement);
        }

        [Fact]
        public async Task The_month_view_lists_each_arrangement_under_its_line()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var family = await CategoryIdAsync(client, "Family Support");
            var gogo = await PayeeAsync(client, "Gogo");
            var sekuru = await PayeeAsync(client, "Sekuru");

            await client.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement", new ArrangementRequest { Amount = 100, Frequency = ArrangementFrequency.Monthly }, Json);
            await client.PutAsJsonAsync($"/api/v1/counterparties/{sekuru}/arrangement", new ArrangementRequest { Amount = 300, Frequency = ArrangementFrequency.PerTerm }, Json);

            var plan = await PlanAsync(client, new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1500 }],
                Lines = [new PlanLineRequest { CategoryId = family, Value = 100, Ceiling = 160 }]
            });

            await SaveAsync(client, Expense(bank, family, 130, gogo));

            var month = await MonthAsync(client);
            var line = month.Lines.Single();
            var under = month.Arrangements!.Single(a => a.CounterpartyId == gogo);

            Assert.Equal(line.LineId, under.LineId);
            Assert.Equal(100m, under.Agreed);
            Assert.Equal(130m, under.Paid);
            Assert.Equal(30m, under.Outside);
            Assert.Contains("$30.00 outside the arrangement", under.Text);

            // No payment yet: not on a line, and its period is the term.
            var term = month.Arrangements!.Single(a => a.CounterpartyId == sekuru);
            Assert.Null(term.LineId);
            Assert.Equal(Arrangements.TermLabel(Arrangements.Term(month.CycleEnd).Start), term.Period);

            // The line is a stretch, not over, and says what it costs.
            Assert.Equal(PlanLineStatus.Stretch, line.Status);
            Assert.NotNull(line.Cost);
            Assert.True(line.Cost!.Amount >= 30m);
            Assert.Equal(plan.Lines[0].Amount, line.Planned);
        }

        // ---------- Giving sub-lines ----------

        [Fact]
        public async Task Sub_lines_share_their_parent_and_only_the_parent_counts_in_saving()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var church = await CategoryIdAsync(client, "Church and Donations");
            var family = await CategoryIdAsync(client, "Family Support");
            var food = await CategoryIdAsync(client, "Food and Groceries");

            var plan = await PlanAsync(client, new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1500 }],
                Lines =
                [
                    new PlanLineRequest { Key = "g", Name = "Giving", Mode = PlanLineMode.PercentOfIncome, Value = 10 },
                    new PlanLineRequest { ParentKey = "g", Name = "Church", CategoryId = church, Value = 100 },
                    new PlanLineRequest { ParentKey = "g", Name = "Relatives", Counterparty = "Gogo", Value = 50 },
                    new PlanLineRequest { CategoryId = food, Value = 200 }
                ]
            });

            Assert.Equal(4, plan.Lines.Count);
            Assert.Equal(350m, plan.PlannedLines);
            Assert.Equal(1150m, plan.PlannedSaving);
            var parent = plan.Lines.Single(l => l.Name == "Giving");
            Assert.Equal(2, plan.Lines.Count(l => l.ParentKey == parent.Key));
            var gogo = plan.Lines.Single(l => l.Name == "Relatives").CounterpartyId!.Value;

            await SaveAsync(client, Expense(bank, church, 40, null));
            await SaveAsync(client, Expense(bank, family, 30, gogo));
            await SaveAsync(client, Expense(bank, food, 20, gogo));        // still the relative's sub-line: payees come first

            var month = await MonthAsync(client);
            var giving = month.Lines.Single(l => l.Name == "Giving");
            Assert.Equal(2, month.Lines.Count);
            Assert.Equal(90m, giving.Spent);
            Assert.Equal(giving.Spent, giving.SubLines!.Sum(s => s.Spent));
            Assert.Equal(50m, giving.SubLines!.Single(s => s.Name == "Relatives").Spent);
            Assert.Equal(1150m, month.Saving.Planned);
            Assert.Equal(month.Spent, month.Lines.Sum(l => l.Spent) + (month.NotInPlan?.Spent ?? 0));

            // The phone sends the plan back as it came: the sub-lines stay.
            var again = new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Key = plan.Incomes[0].Key, CounterpartyId = plan.Incomes[0].CounterpartyId, ExpectedAmount = 1500 }],
                Lines = plan.Lines.Select(l => new PlanLineRequest
                {
                    Key = l.Key, ParentKey = l.ParentKey, Name = l.Label, CategoryId = l.CategoryId, Group = l.Group,
                    CounterpartyId = l.CounterpartyId, Mode = l.Mode, Value = l.Value
                }).ToList()
            };
            var put = await client.PutAsJsonAsync($"/api/v1/plans/{plan.Id}", again, Json);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal(2, (await put.Content.ReadFromJsonAsync<PlanResponse>(Json))!.Lines.Count(l => l.ParentKey != null));

            // One level deep, a share that fits, and payees only on sub-lines.
            await RefusedAsync(client, Lines(
                new PlanLineRequest { Key = "a", Name = "Giving", CategoryId = church, Value = 100 },
                new PlanLineRequest { Key = "b", ParentKey = "a", Counterparty = "Gogo", Value = 10 },
                new PlanLineRequest { ParentKey = "b", Counterparty = "Sekuru", Value = 10 }), "one level deep");
            await RefusedAsync(client, Lines(
                new PlanLineRequest { Key = "a", Name = "Giving", CategoryId = church, Value = 100 },
                new PlanLineRequest { ParentKey = "a", Counterparty = "Gogo", Value = 150 }), "come to more than");
            await RefusedAsync(client, Lines(new PlanLineRequest { Counterparty = "Gogo", Value = 10 }), "Only a sub-line");
            await RefusedAsync(client, Lines(
                new PlanLineRequest { Key = "a", Name = "Giving", Value = 100 },
                new PlanLineRequest { ParentKey = "a", CategoryId = church, Counterparty = "Gogo", Value = 10 }), "one of the two");
            await RefusedAsync(client, Lines(
                new PlanLineRequest { Key = "a", Value = 100 },
                new PlanLineRequest { ParentKey = "a", CategoryId = church, Value = 10 }), "needs a name");
        }

        // ---------- Moving money between lines ----------

        [Fact]
        public async Task A_move_changes_only_this_cycle_needs_a_confirmation_from_saving_and_can_be_undone()
        {
            var (client, _) = await SignedInAsync();
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var fuel = await CategoryIdAsync(client, "Transport and Fuel");

            var plan = await PlanAsync(client, new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { CategoryId = food, Value = 300 }, new PlanLineRequest { CategoryId = fuel, Value = 100 }]
            });
            var foodLine = plan.Lines.Single(l => l.CategoryId == food).Id;
            var fuelLine = plan.Lines.Single(l => l.CategoryId == fuel).Id;

            var moved = await client.PostAsJsonAsync("/api/v1/plans/moves", new PlanMoveRequest { FromLineId = fuelLine, ToLineId = foodLine, Amount = 50 }, Json);
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
            var month = (await moved.Content.ReadFromJsonAsync<PlanMonthResponse>(Json))!;
            var row = month.Lines.Single(l => l.LineId == foodLine);
            Assert.Equal(300m, row.Planned);
            Assert.Equal(350m, row.Amount);
            Assert.Equal("+$50.00 moved from Transport and Fuel", row.MovedNote);
            Assert.Equal(600m, month.Saving.Planned);

            // The plan itself is unchanged.
            Assert.Equal(300m, (await client.GetFromJsonAsync<PlanResponse>($"/api/v1/plans/{plan.Id}", Json))!.Lines.Single(l => l.Id == foodLine).Amount);

            // A line gives at most what it has left.
            var tooMuch = await client.PostAsJsonAsync("/api/v1/plans/moves", new PlanMoveRequest { FromLineId = fuelLine, ToLineId = foodLine, Amount = 60 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.StatusCode);

            // From saving: refused until confirmed, and the refusal names the impact.
            var guarded = await client.PostAsJsonAsync("/api/v1/plans/moves", new PlanMoveRequest { ToLineId = foodLine, Amount = 20 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, guarded.StatusCode);
            Assert.Contains("lowers this cycle's planned saving from $600.00 to $580.00", await guarded.Content.ReadAsStringAsync());
            Assert.Single((await MonthAsync(client)).Moves!);

            var confirmed = await client.PostAsJsonAsync("/api/v1/plans/moves", new PlanMoveRequest { ToLineId = foodLine, Amount = 20, ConfirmLowerSaving = true }, Json);
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
            month = (await confirmed.Content.ReadFromJsonAsync<PlanMonthResponse>(Json))!;
            Assert.Equal(-20m, month.Saving.Moved);
            Assert.Equal(370m, month.Lines.Single(l => l.LineId == foodLine).Amount);

            // Changing the plan in place keeps this cycle's moves on the same lines.
            var put = await client.PutAsJsonAsync($"/api/v1/plans/{plan.Id}", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines = [new PlanLineRequest { CategoryId = food, Value = 310 }, new PlanLineRequest { CategoryId = fuel, Value = 100 }]
            }, Json);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            month = await MonthAsync(client);
            var food2 = month.Lines.Single(l => l.CategoryId == food);
            Assert.Equal(2, month.Moves!.Count);
            Assert.Equal(380m, food2.Amount);

            // Undo, within the cycle.
            var first = month.Moves.Single(m => m.FromLineId != null);
            Assert.True(first.CanUndo);
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/plans/moves/{first.Id}")).StatusCode);
            Assert.Equal(330m, (await MonthAsync(client)).Lines.Single(l => l.CategoryId == food).Amount);

            // Other cycles never see this cycle's moves, and only the running cycle can change.
            var next = await MonthAsync(client, MonthStart.AddMonths(1));
            Assert.Empty(next.Moves!);
            Assert.Equal(310m, next.Lines.Single(l => l.CategoryId == food).Amount);

            var nextMove = await client.PostAsJsonAsync("/api/v1/plans/moves",
                new PlanMoveRequest { Date = MonthStart.AddMonths(1), FromLineId = next.Lines[1].LineId, ToLineId = next.Lines[0].LineId, Amount = 5 }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, nextMove.StatusCode);
        }

        // ---------- The report ----------

        [Fact]
        public async Task The_family_support_and_giving_report_matches_the_ledger()
        {
            var (client, _) = await SignedInAsync();
            var bank = await AccountAsync(client);
            var family = await CategoryIdAsync(client, "Family Support");
            var church = await CategoryIdAsync(client, "Church and Donations");
            var food = await CategoryIdAsync(client, "Food and Groceries");
            var gogo = await PayeeAsync(client, "Gogo");

            await client.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement", new ArrangementRequest { Amount = 100, Frequency = ArrangementFrequency.Monthly }, Json);

            await SaveAsync(client, Expense(bank, family, 150.55m, gogo));
            await SaveAsync(client, Expense(bank, food, 20, gogo));             // to someone with an arrangement: counted whatever the category
            await SaveAsync(client, Expense(bank, church, 40.10m, null));        // giving with nobody named
            await SaveAsync(client, Expense(bank, food, 30, null));              // neither: not in the report

            var range = $"from={MonthStart:yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
            var report = (await client.GetFromJsonAsync<ReportResponse>($"/api/v1/reports/family-support-and-giving?{range}", Json))!;

            Assert.Equal(2, report.Rows.Count);
            var row = report.Rows.Single(r => r[0].Text == "Gogo");
            Assert.Equal("$100.00 a month", row[2].Text);
            Assert.Equal(100m, row[3].Value);
            Assert.Equal(70.55m, row[4].Value);
            Assert.Equal("Not named", report.Rows[1][0].Text);
            Assert.Equal(40.10m, report.Rows[1][4].Value);

            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var ledger = await context.Transactions.IgnoreQueryFilters()
                .Where(t => t.Type == TransactionType.Expense && t.AccountId == bank && t.Date >= MonthStart && t.Date <= Today)
                .Where(t => t.CounterpartyId == gogo || t.CategoryId == church || t.CategoryId == family)
                .SumAsync(t => t.Amount);

            Assert.Equal(ledger, report.Totals![5].Value);
            Assert.Equal(report.Totals[5].Value, report.Totals[3].Value + report.Totals[4].Value);
        }

        // ---------- Download, closing and privacy ----------

        [Fact]
        public async Task Arrangements_and_moves_are_private_in_the_download_and_go_when_the_account_closes()
        {
            var (mine, email) = await SignedInAsync();
            var (theirs, _) = await SignedInAsync();
            var food = await CategoryIdAsync(mine, "Food and Groceries");
            var fuel = await CategoryIdAsync(mine, "Transport and Fuel");
            var gogo = await PayeeAsync(mine, "Gogo");

            await mine.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement", new ArrangementRequest { Amount = 100 }, Json);
            var plan = await PlanAsync(mine, new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
                Lines =
                [
                    new PlanLineRequest { Key = "f", CategoryId = food, Value = 300 },
                    new PlanLineRequest { ParentKey = "f", CounterpartyId = gogo, Value = 50 },
                    new PlanLineRequest { CategoryId = fuel, Value = 100 }
                ]
            });
            var fuelLine = plan.Lines.Single(l => l.CategoryId == fuel).Id;
            var foodLine = plan.Lines.Single(l => l.CategoryId == food).Id;
            var moved = await mine.PostAsJsonAsync("/api/v1/plans/moves", new PlanMoveRequest { FromLineId = fuelLine, ToLineId = foodLine, Amount = 10 }, Json);
            var moveId = (await moved.Content.ReadFromJsonAsync<PlanMonthResponse>(Json))!.Moves!.Single().Id;

            // Nobody else can see or touch them.
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/v1/counterparties/{gogo}/arrangement")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.PutAsJsonAsync($"/api/v1/counterparties/{gogo}/arrangement", new ArrangementRequest { Amount = 1 }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/counterparties/{gogo}/arrangement")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/v1/plans/moves/{moveId}")).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await theirs.PostAsJsonAsync("/api/v1/plans/moves",
                new PlanMoveRequest { FromLineId = fuelLine, ToLineId = foodLine, Amount = 1 }, Json)).StatusCode);
            Assert.DoesNotContain((await theirs.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!, c => c.Id == gogo);

            // A sub-line cannot name someone else's payee.
            var theirFood = await CategoryIdAsync(theirs, "Food and Groceries");
            var foreign = await theirs.PostAsJsonAsync("/api/v1/plans", new PlanRequest
            {
                Lines = [new PlanLineRequest { Key = "f", CategoryId = theirFood, Value = 100 }, new PlanLineRequest { ParentKey = "f", CounterpartyId = gogo }]
            }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, foreign.StatusCode);

            // The download has them.
            var zip = await mine.GetByteArrayAsync("/api/v1/settings/export");
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            using (var json = JsonDocument.Parse(archive.GetEntry("myfinances.json")!.Open()))
            {
                Assert.Equal(1, json.RootElement.GetProperty("StandingArrangements").GetArrayLength());
                Assert.Equal(100m, json.RootElement.GetProperty("StandingArrangements")[0].GetProperty("Amount").GetDecimal());
                Assert.Equal(1, json.RootElement.GetProperty("PlanAdjustments").GetArrayLength());
                Assert.Equal(3, json.RootElement.GetProperty("Plans")[0].GetProperty("Lines").GetArrayLength());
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
                Assert.False(await context.Arrangements.IgnoreQueryFilters().AnyAsync(a => a.UserId == userId));
                Assert.False(await context.PlanAdjustments.IgnoreQueryFilters().AnyAsync(a => a.UserId == userId));
                Assert.False(await context.PlanLines.IgnoreQueryFilters().AnyAsync(l => l.UserId == userId));
            }
        }

        // ---------- Helpers ----------

        private static TransactionRequest Expense(int account, int category, decimal amount, int? payee, bool? outside = null) => new()
        {
            Type = TransactionType.Expense,
            Date = Today,
            Description = "Spent",
            Amount = amount,
            AccountId = account,
            CategoryId = category,
            CounterpartyId = payee,
            OutsideArrangement = outside
        };

        private static PlanRequest Lines(params PlanLineRequest[] lines) => new()
        {
            Incomes = [new PlanIncomeRequest { Source = "Employer", ExpectedAmount = 1000 }],
            Lines = lines.ToList()
        };

        private static async Task RefusedAsync(HttpClient client, PlanRequest request, string words)
        {
            var response = await client.PostAsJsonAsync("/api/v1/plans", request, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Contains(words, await response.Content.ReadAsStringAsync());
        }

        private static async Task<int> PayeeAsync(HttpClient client, string name)
        {
            var response = await client.PostAsJsonAsync("/api/v1/counterparties", new CounterpartyRequest { Name = name }, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<CounterpartyResponse>(Json))!.Id;
        }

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
