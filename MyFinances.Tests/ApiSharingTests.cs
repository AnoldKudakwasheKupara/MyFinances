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
    /// Household sharing through the API: the invite and its one-time
    /// token, the read-only shared view holding only what was shared,
    /// a private allowance as one total, stopping, leaving, closing either
    /// account, the data download, and a partner who can reach nothing
    /// else of the owner's.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiSharingTests : IDisposable
    {
        private const string Password = "Test-password-1";

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiSharingTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        private static DateOnly Today => UserPreferences.Today;

        // ---------- The household the owner shares from ----------

        private sealed record Household(
            HttpClient Owner,
            int OwnerId,
            int Bank,
            int Food,
            int Transport,
            int Hair,
            int Rudo,
            PlanResponse Plan,
            int FoodLine,
            int TransportLine,
            int RudoLine,
            int Holiday,
            int Secret);

        /// <summary>
        /// Anesu's household: lines for food (to share), transport (kept
        /// private) and Rudo's own money (shared as one total), a holiday
        /// goal (shared) and a private one, and this cycle's spending.
        /// </summary>
        private async Task<Household> HouseholdAsync()
        {
            var (owner, ownerId, _) = await SignedInAsync("Anesu Owner");
            var bank = await AccountAsync(owner, "Anesu-private-bank");
            var food = await CategoryIdAsync(owner, "Food and Groceries");
            var transport = await CategoryIdAsync(owner, "Transport and Fuel");
            var hair = await NewCategoryAsync(owner, "Hairdresser-private");

            var rudo = (await PostAsync<MemberResponse>(owner, "/api/v1/members", new MemberRequest { Name = "Rudo", Role = HouseholdRole.Partner })).Id;

            var plan = await PostAsync<PlanResponse>(owner, "/api/v1/plans", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer-private", ExpectedAmount = 2000 }],
                Lines =
                [
                    new PlanLineRequest { CategoryId = food, Value = 300 },
                    new PlanLineRequest { CategoryId = transport, Value = 100 },
                    new PlanLineRequest { MemberId = rudo, Name = "Rudo's own money", Value = 80 }
                ]
            });

            var month = await owner.GetFromJsonAsync<PlanMonthResponse>("/api/v1/plans/month", Json);
            int LineOf(Func<PlanMonthLine, bool> which) => month!.Lines.Single(which).LineId!.Value;

            await SaveAsync(owner, Expense(bank, food, 120, notes: "note-kept-private"));
            await SaveAsync(owner, Expense(bank, food, 30.50m, spenderId: rudo));
            await SaveAsync(owner, Expense(bank, transport, 45, description: "Taxi-private"));
            await SaveAsync(owner, Expense(bank, hair, 60, spenderId: rudo, description: "Rudo-private-entry"));

            var holiday = await GoalAsync(owner, "Holiday", 1000);
            var secret = await GoalAsync(owner, "Surprise-private", 500);
            var contributed = await owner.PostAsJsonAsync($"/api/v1/goals/{holiday}/contributions",
                new ContributionRequest { Amount = 250, Date = Today }, Json);
            Assert.True(contributed.IsSuccessStatusCode, await contributed.Content.ReadAsStringAsync());

            return new Household(owner, ownerId, bank, food, transport, hair, rudo, plan,
                LineOf(l => l.CategoryId == food), LineOf(l => l.CategoryId == transport), LineOf(l => l.MemberId == rudo),
                holiday, secret);
        }

        private static async Task ShareAsync(Household h)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await h.Owner.PutAsJsonAsync($"/api/v1/sharing/lines/{h.FoodLine}", new ShareLineRequest { Shared = true }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await h.Owner.PutAsJsonAsync($"/api/v1/sharing/lines/{h.RudoLine}", new ShareLineRequest { Shared = true, PrivateAllowance = true }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await h.Owner.PutAsJsonAsync($"/api/v1/sharing/goals/{h.Holiday}", new ShareSwitchRequest { Shared = true }, Json)).StatusCode);
        }

        private async Task<(HttpClient Partner, int PartnerId, int ShareId)> PartnerAsync(Household h)
        {
            var email = $"{Guid.NewGuid():N}@test.local";
            var invite = await InviteAsync(h.Owner, email, h.Rudo);
            var (partner, partnerId, _) = await SignedInAsync("Rudo Partner", email);

            var accepted = await partner.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = invite.Link }, Json);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

            return (partner, partnerId, invite.Share.Id);
        }

        // ---------- Tests ----------

        [Fact]
        public async Task Nothing_is_shared_until_the_owner_shares_it()
        {
            var h = await HouseholdAsync();
            var (partner, _, shareId) = await PartnerAsync(h);

            var view = (await partner.GetFromJsonAsync<SharedHouseholdResponse>($"/api/v1/shared/{shareId}", Json))!;

            Assert.Equal("Anesu Owner", view.OwnerName);
            Assert.Empty(view.Lines);
            Assert.Empty(view.Goals);
            Assert.Empty(view.Members);
            Assert.Empty(view.Limits);
            Assert.Equal(0m, view.Spent);

            var overview = (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!;
            Assert.All(overview.Lines, l => Assert.Equal(ShareVisibility.Private, l.Visibility));
            Assert.All(overview.Goals, g => Assert.Equal(ShareVisibility.Private, g.Visibility));
            Assert.False(overview.ShareHabitLimits);
            Assert.Contains("Nothing yet", overview.Shared.Single());
        }

        [Fact]
        public async Task The_partner_sees_only_the_shared_lines_goals_and_totals()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);
            var (partner, _, shareId) = await PartnerAsync(h);

            var response = await partner.GetAsync($"/api/v1/shared/{shareId}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            var view = JsonSerializer.Deserialize<SharedHouseholdResponse>(raw, Json)!;

            // The shared lines, with the figures the owner's own month view has.
            var month = (await h.Owner.GetFromJsonAsync<PlanMonthResponse>("/api/v1/plans/month", Json))!;
            Assert.Equal(2, view.Lines.Count);

            var food = view.Lines.Single(l => l.Name == "Food and Groceries");
            var ownerFood = month.Lines.Single(l => l.LineId == h.FoodLine);
            Assert.Equal(ownerFood.Amount, food.Planned);
            Assert.Equal(ownerFood.Spent, food.Spent);
            Assert.Equal(120m, food.Spent);
            Assert.Equal(ownerFood.Left, food.Left);
            Assert.Equal(ownerFood.Status, food.Status);
            Assert.False(food.PrivateAllowance);
            Assert.Equal(food.Spent, food.ByCategory.Sum(c => c.Amount));

            // Rudo's own money (his food and his hairdresser, as the plan's
            // rules place them): one total, never what it went on.
            var own = view.Lines.Single(l => l.MemberName == "Rudo");
            Assert.True(own.PrivateAllowance);
            Assert.Equal(90.50m, own.Spent);
            Assert.Equal(month.Lines.Single(l => l.LineId == h.RudoLine).Spent, own.Spent);
            Assert.Equal(80m, own.Planned);
            Assert.Equal(PlanLineStatus.Over, own.Status);
            Assert.Empty(own.ByCategory);

            Assert.Equal(380m, view.Planned);
            Assert.Equal(210.50m, view.Spent);

            // Per member, on the shared lines only; Rudo is marked as the partner.
            var rudo = view.Members.Single(m => m.Name == "Rudo");
            Assert.True(rudo.IsYou);
            Assert.Equal(90.50m, rudo.Spent);
            Assert.Equal(90.50m, Assert.Single(rudo.ByLine).Amount);
            var unsaid = view.Members.Single(m => m.Name == Contracts.Household.NotRecorded);
            Assert.Equal(120m, unsaid.Spent);
            Assert.False(unsaid.IsYou);
            Assert.Equal(view.Spent, view.Members.Sum(m => m.Spent));

            // The shared goal and its progress; the private goal is not there.
            var goal = Assert.Single(view.Goals);
            Assert.Equal("Holiday", goal.Name);
            Assert.Equal(250m, goal.Saved);
            Assert.Equal(25m, goal.Percent);

            // The allowance as a limit, set by the owner, in the wording guide's words.
            var limit = view.Limits.Single(l => l.MemberName == "Rudo");
            Assert.Equal("Anesu Owner", limit.SetBy);
            Assert.Equal("Personal spending for Rudo was $10.50 above its agreed allowance this cycle.", limit.Sentence);

            // Nothing private anywhere in the answer.
            foreach (var secret in new[]
            {
                "Transport and Fuel", "Taxi-private", "Hairdresser-private", "Rudo-private-entry", "note-kept-private",
                "Anesu-private-bank", "Employer-private", "Surprise-private", "accountId", "transactionId", "\"lineId\""
            })
            {
                Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
            }

            // Both sides are told what is shared.
            Assert.Contains("Anesu Owner can see that you have this view", view.Statement);
            Assert.Contains(view.Shared, s => s.Contains("Food and Groceries"));
            var overview = (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!;
            Assert.Contains("Rudo Partner", overview.Statement);
            Assert.Equal(ShareStatus.Active, overview.Shares.Single().Status);
            Assert.Contains(overview.Shared, s => s.Contains("one total") && s.Contains("Rudo's own money"));
        }

        [Fact]
        public async Task Habit_limits_are_shared_only_when_the_owner_says_so_with_who_set_them()
        {
            var h = await HouseholdAsync();
            var betting = await NewCategoryAsync(h.Owner, "Betting-habit", habit: true, limit: 40);
            await SaveAsync(h.Owner, Expense(h.Bank, betting, 55));
            var (partner, _, shareId) = await PartnerAsync(h);

            var before = (await partner.GetFromJsonAsync<SharedHouseholdResponse>($"/api/v1/shared/{shareId}", Json))!;
            Assert.DoesNotContain(before.Limits, l => l.Name == "Betting-habit");

            Assert.Equal(HttpStatusCode.NoContent, (await h.Owner.PutAsJsonAsync("/api/v1/sharing/habits", new ShareSwitchRequest { Shared = true }, Json)).StatusCode);

            var after = (await partner.GetFromJsonAsync<SharedHouseholdResponse>($"/api/v1/shared/{shareId}", Json))!;
            var habit = after.Limits.Single(l => l.Name == "Betting-habit");
            Assert.Equal(40m, habit.Limit);
            Assert.Equal(55m, habit.Spent);
            Assert.Equal("Anesu Owner", habit.SetBy);
            Assert.True((DateTime.UtcNow - habit.SetOn).TotalMinutes < 10);
            Assert.Equal("Betting-habit came to $55.00 this month against a limit of $40.00.", habit.Sentence);
        }

        [Fact]
        public async Task Visibility_stays_with_the_line_when_the_plan_is_saved_again()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);

            var again = await h.Owner.PutAsJsonAsync($"/api/v1/plans/{h.Plan.Id}", new PlanRequest
            {
                Incomes = [new PlanIncomeRequest { Source = "Employer-private", ExpectedAmount = 2000 }],
                Lines =
                [
                    new PlanLineRequest { CategoryId = h.Transport, Value = 120 },
                    new PlanLineRequest { CategoryId = h.Food, Value = 350 },
                    new PlanLineRequest { MemberId = h.Rudo, Name = "Rudo's own money", Value = 90 }
                ]
            }, Json);
            Assert.True(again.IsSuccessStatusCode, await again.Content.ReadAsStringAsync());

            var overview = (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!;
            Assert.Equal(ShareVisibility.Shared, overview.Lines.Single(l => l.Name == "Food and Groceries").Visibility);
            Assert.Equal(ShareVisibility.Private, overview.Lines.Single(l => l.Name == "Transport and Fuel").Visibility);
            var own = overview.Lines.Single(l => l.MemberName == "Rudo");
            Assert.Equal(ShareVisibility.Shared, own.Visibility);
            Assert.True(own.PrivateAllowance);

            // Only a personal allowance can be one total.
            var food = overview.Lines.Single(l => l.Name == "Food and Groceries").LineId;
            var refused = await h.Owner.PutAsJsonAsync($"/api/v1/sharing/lines/{food}", new ShareLineRequest { Shared = true, PrivateAllowance = true }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }

        [Fact]
        public async Task The_token_is_kept_hashed_works_once_and_only_for_the_invited_address()
        {
            var h = await HouseholdAsync();
            var email = $"{Guid.NewGuid():N}@test.local";
            var invite = await InviteAsync(h.Owner, email);
            var token = SharedHouseholdService.TokenOf(invite.Link);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var row = await db.HouseholdShares.IgnoreQueryFilters().SingleAsync(s => s.Id == invite.Share.Id);
                Assert.NotEqual(token, row.TokenHash);
                Assert.Equal(SharingService.Hash(token), row.TokenHash);
                Assert.InRange(row.TokenExpiresAt!.Value, DateTime.UtcNow.AddDays(6.9), DateTime.UtcNow.AddDays(7.1));
            }

            // The owner cannot accept their own invite; someone else's account cannot either.
            var own = await h.Owner.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = token }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, own.StatusCode);

            var (stranger, _, _) = await SignedInAsync("Stranger");
            var wrong = await stranger.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = token }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
            Assert.Contains("Sign in with the account that uses that address", await wrong.Content.ReadAsStringAsync());

            var bad = await stranger.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = "not-a-token" }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);

            // The invited account accepts, once.
            var (partner, partnerId, _) = await SignedInAsync("Partner", email);
            Assert.Equal(HttpStatusCode.OK, (await partner.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = token }, Json)).StatusCode);

            var reused = await partner.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = token }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var row = await db.HouseholdShares.IgnoreQueryFilters().SingleAsync(s => s.Id == invite.Share.Id);
                Assert.Null(row.TokenHash);
                Assert.Null(row.TokenExpiresAt);
                Assert.Equal(partnerId, row.PartnerUserId);
                Assert.Equal(ShareStatus.Active, row.Status);
            }

            // The owner's list never carries a token.
            var raw = await h.Owner.GetStringAsync("/api/v1/sharing");
            Assert.DoesNotContain(token, raw);
            Assert.DoesNotContain("tokenHash", raw, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task An_expired_or_stopped_invite_is_refused()
        {
            var h = await HouseholdAsync();
            var email = $"{Guid.NewGuid():N}@test.local";
            var expired = await InviteAsync(h.Owner, email);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.HouseholdShares.IgnoreQueryFilters().Where(s => s.Id == expired.Share.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.TokenExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
            }

            var (partner, _, _) = await SignedInAsync("Partner", email);
            var late = await partner.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = expired.Link }, Json);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, late.StatusCode);
            Assert.Contains("expired", await late.Content.ReadAsStringAsync());

            var overview = (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!;
            Assert.True(overview.Shares.Single().InviteExpired);

            // A new invite to the same address, stopped before it is used.
            var stopped = await InviteAsync(h.Owner, email);
            Assert.Equal(HttpStatusCode.NoContent, (await h.Owner.PostAsync($"/api/v1/sharing/{stopped.Share.Id}/revoke", null)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await partner.PostAsJsonAsync("/api/v1/sharing/accept", new ShareAcceptRequest { Token = stopped.Link }, Json)).StatusCode);
            Assert.Empty((await partner.GetFromJsonAsync<List<SharedWithMe>>("/api/v1/shared", Json))!);
        }

        [Fact]
        public async Task After_revoke_or_leave_nothing_is_visible()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);
            var (partner, _, shareId) = await PartnerAsync(h);

            Assert.Single((await partner.GetFromJsonAsync<List<SharedWithMe>>("/api/v1/shared", Json))!);
            Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/v1/shared/{shareId}")).StatusCode);

            // The partner cannot stop the owner's share, or change what is shared.
            Assert.Equal(HttpStatusCode.NotFound, (await partner.PostAsync($"/api/v1/sharing/{shareId}/revoke", null)).StatusCode);

            Assert.Equal(HttpStatusCode.NoContent, (await h.Owner.PostAsync($"/api/v1/sharing/{shareId}/revoke", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await partner.GetAsync($"/api/v1/shared/{shareId}")).StatusCode);
            Assert.Empty((await partner.GetFromJsonAsync<List<SharedWithMe>>("/api/v1/shared", Json))!);
            Assert.Equal(ShareStatus.Revoked, (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!.Shares.Single().Status);

            // A second share, which the partner leaves.
            var (again, _, second) = await PartnerAsync(h);
            Assert.Equal(HttpStatusCode.OK, (await again.GetAsync($"/api/v1/shared/{second}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await partner.PostAsync($"/api/v1/shared/{second}/leave", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await again.PostAsync($"/api/v1/shared/{second}/leave", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync($"/api/v1/shared/{second}")).StatusCode);
            Assert.Equal(ShareStatus.Left, (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!.Shares.First(s => s.Id == second).Status);
        }

        [Fact]
        public async Task The_partner_gets_404_from_every_endpoint_holding_the_owners_records()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);
            var (partner, _, shareId) = await PartnerAsync(h);
            var o = h.Owner;

            var transaction = (await o.GetFromJsonAsync<JsonElement>("/api/v1/transactions?pageSize=1", Json)).GetProperty("items")[0].GetProperty("id").GetInt32();
            var debt = await IdAsync(o, "/api/v1/debts", new DebtRequest
            {
                Direction = DebtDirection.OwedToMe, Description = "Loan-private", Counterparty = "Cousin-private", Type = DebtType.Informal,
                OriginalAmount = 50, Currency = Currency.USD, StartDate = Today, DisbursementAccountId = h.Bank
            });
            var counterparty = (await o.GetFromJsonAsync<List<CounterpartyResponse>>("/api/v1/counterparties", Json))!.Single(c => c.Name == "Cousin-private").Id;
            var budget = await IdAsync(o, "/api/v1/budgets", new BudgetRequest { CategoryId = h.Food, Amount = 200, Currency = Currency.USD, StartDate = Periods.MonthStart(Today) });
            var holding = await IdAsync(o, "/api/v1/holdings", new HoldingRequest { Name = "Plot-private", Kind = HoldingKind.Asset, Value = 5000 });
            var project = await IdAsync(o, "/api/v1/projects", new ProjectRequest { Name = "Build-private", Budget = 3000, Currency = Currency.USD });
            var rate = await IdAsync(o, "/api/v1/exchange-rates", new ExchangeRateRequest { FromCurrency = Currency.USD, ToCurrency = Currency.ZAR, Rate = 18, EffectiveDate = Today });
            var recurring = await IdAsync(o, "/api/v1/recurring", new RecurringEntryRequest
            {
                Name = "Rent-private", Type = TransactionType.Expense, Amount = 25, AccountId = h.Bank, CategoryId = h.Food, Frequency = Frequency.Monthly, Every = 1, NextDate = Today
            });

            // Every route a partner could guess, with the owner's ids.
            var reads = new[]
            {
                $"accounts/{h.Bank}", $"transactions/{transaction}", $"transactions/{transaction}/history", $"categories/{h.Hair}",
                $"counterparties/{counterparty}", $"members/{h.Rudo}",
                $"plans/{h.Plan.Id}", $"goals/{h.Holiday}", $"goals/{h.Secret}", $"debts/{debt}", $"budgets/{budget}",
                $"holdings/{holding}", $"projects/{project}", $"exchange-rates/{rate}", $"recurring/{recurring}",
                $"people/{counterparty}"
            };

            foreach (var route in reads)
            {
                Assert.Equal(HttpStatusCode.OK, (await o.GetAsync($"/api/v1/{route}")).StatusCode);
                var got = await partner.GetAsync($"/api/v1/{route}");
                Assert.True(got.StatusCode == HttpStatusCode.NotFound, $"GET {route} answered {(int)got.StatusCode}");
            }

            var deletes = new[]
            {
                $"transactions/{transaction}", $"categories/{h.Hair}", $"members/{h.Rudo}", $"plans/{h.Plan.Id}", $"goals/{h.Holiday}",
                $"debts/{debt}", $"budgets/{budget}", $"holdings/{holding}", $"projects/{project}", $"exchange-rates/{rate}",
                $"recurring/{recurring}", $"accounts/{h.Bank}", $"counterparties/{counterparty}"
            };

            foreach (var route in deletes)
            {
                var deleted = await partner.DeleteAsync($"/api/v1/{route}");
                Assert.True(deleted.StatusCode == HttpStatusCode.NotFound, $"DELETE {route} answered {(int)deleted.StatusCode}");
            }

            // The sharing routes hold nothing of the owner's for the partner either.
            Assert.Equal(HttpStatusCode.NotFound, (await partner.PutAsJsonAsync($"/api/v1/sharing/lines/{h.TransportLine}", new ShareLineRequest { Shared = true }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await partner.PutAsJsonAsync($"/api/v1/sharing/goals/{h.Secret}", new ShareSwitchRequest { Shared = true }, Json)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await partner.PostAsync($"/api/v1/sharing/{shareId}/revoke", null)).StatusCode);
            var partnerSharing = (await partner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!;
            Assert.Empty(partnerSharing.Shares);
            Assert.DoesNotContain(partnerSharing.Goals, g => g.Name == "Holiday");

            // The partner's own lists are their own, empty of the owner's records.
            foreach (var list in new[] { "accounts", "goals", "plans", "debts", "holdings", "projects", "recurring", "counterparties", "people", "categories", "members", "budgets" })
            {
                var text = await partner.GetStringAsync($"/api/v1/{list}");

                foreach (var name in new[] { "Anesu-private-bank", "Surprise-private", "Holiday", "Plot-private", "Build-private", "Loan-private", "Cousin-private", "Rent-private", "Hairdresser-private", "Employer-private" })
                    Assert.DoesNotContain(name, text);
            }

            // A third person sees nothing of the share at all.
            var (stranger, _, _) = await SignedInAsync("Stranger");
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/shared/{shareId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/v1/shared/{shareId}/leave", null)).StatusCode);

            // Everything the partner tried left the owner's records as they were.
            foreach (var route in reads)
                Assert.Equal(HttpStatusCode.OK, (await o.GetAsync($"/api/v1/{route}")).StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/v1/shared/{shareId}")).StatusCode);
        }

        [Fact]
        public async Task Closing_the_partners_account_ends_the_share_for_the_owner()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);
            var (partner, partnerId, shareId) = await PartnerAsync(h);

            var closed = await partner.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            var share = (await h.Owner.GetFromJsonAsync<SharingResponse>("/api/v1/sharing", Json))!.Shares.Single();
            Assert.Equal(ShareStatus.Left, share.Status);
            Assert.Null(share.PartnerName);
            Assert.NotNull(share.EndedAt);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.HouseholdShares.IgnoreQueryFilters().AnyAsync(s => s.PartnerUserId == partnerId));
        }

        [Fact]
        public async Task Closing_the_owners_account_removes_the_share()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);
            var (partner, _, shareId) = await PartnerAsync(h);

            var closed = await h.Owner.PostAsJsonAsync("/api/v1/me/close", new CloseAccountRequest { Password = Password }, Json);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

            Assert.Equal(HttpStatusCode.NotFound, (await partner.GetAsync($"/api/v1/shared/{shareId}")).StatusCode);
            Assert.Empty((await partner.GetFromJsonAsync<List<SharedWithMe>>("/api/v1/shared", Json))!);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.HouseholdShares.IgnoreQueryFilters().AnyAsync(s => s.UserId == h.OwnerId));
        }

        [Fact]
        public async Task The_data_download_lists_the_shares_without_tokens()
        {
            var h = await HouseholdAsync();
            await ShareAsync(h);
            var (partner, _, _) = await PartnerAsync(h);
            var pending = await InviteAsync(h.Owner, $"{Guid.NewGuid():N}@test.local");
            var token = SharedHouseholdService.TokenOf(pending.Link);

            var owner = await ExportJsonAsync(h.Owner);
            Assert.Equal("MyFinances export, version 11", owner.GetProperty("Format").GetString());
            var shares = owner.GetProperty("HouseholdShares");
            Assert.Equal(2, shares.GetArrayLength());
            Assert.Contains(shares.EnumerateArray(), s => s.GetProperty("Status").GetString() == "Active");
            var text = owner.GetRawText();
            Assert.DoesNotContain(token, text);
            Assert.DoesNotContain(SharingService.Hash(token), text);
            Assert.DoesNotContain("TokenHash", text);

            // The partner's download says whose household they see, and holds none of it.
            var mine = await ExportJsonAsync(partner);
            Assert.Equal("Anesu Owner", mine.GetProperty("SharedWithMe")[0].GetProperty("OwnerName").GetString());
            Assert.Equal(0, mine.GetProperty("HouseholdShares").GetArrayLength());
            Assert.DoesNotContain("Food and Groceries\",\"Spent", mine.GetRawText());
            Assert.DoesNotContain("Taxi-private", mine.GetRawText());
        }

        // ---------- Helpers ----------

        private static async Task<JsonElement> ExportJsonAsync(HttpClient client)
        {
            var bytes = await client.GetByteArrayAsync("/api/v1/settings/export");
            using var zip = new ZipArchive(new MemoryStream(bytes));
            await using var stream = zip.GetEntry("myfinances.json")!.Open();

            return (await JsonDocument.ParseAsync(stream)).RootElement.Clone();
        }

        private static async Task<ShareInviteResponse> InviteAsync(HttpClient owner, string email, int? memberId = null)
        {
            var response = await owner.PostAsJsonAsync("/api/v1/sharing/invite", new ShareInviteRequest { Email = email, MemberId = memberId }, Json);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            var invite = (await response.Content.ReadFromJsonAsync<ShareInviteResponse>(Json))!;
            Assert.Contains("/Sharing/Accept?token=", invite.Link);
            Assert.Equal(ShareStatus.Invited, invite.Share.Status);

            return invite;
        }

        private static TransactionRequest Expense(int account, int category, decimal amount, int? spenderId = null, string description = "Spent", string? notes = null) => new()
        {
            Type = TransactionType.Expense, Date = Today, Description = description, Notes = notes,
            Amount = amount, AccountId = account, CategoryId = category, SpenderId = spenderId
        };

        private static async Task SaveAsync(HttpClient client, TransactionRequest request)
        {
            var response = await client.PostAsJsonAsync("/api/v1/transactions", request, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
        {
            var response = await client.PostAsJsonAsync(path, body, Json);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>(Json))!;
        }

        /// <summary>Makes a record and gives back its id, wherever the answer keeps it.</summary>
        private static async Task<int> IdAsync(HttpClient client, string path, object body)
        {
            var json = await PostAsync<JsonElement>(client, path, body);

            if (json.TryGetProperty("id", out var id))
                return id.GetInt32();

            foreach (var p in json.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("id", out var inner))
                    return inner.GetInt32();
            }

            throw new InvalidOperationException($"No id in the answer from {path}.");
        }

        private static async Task<int> GoalAsync(HttpClient client, string name, decimal target) =>
            await IdAsync(client, "/api/v1/goals", new GoalRequest { Name = name, Icon = "piggy-bank", TargetAmount = target, Currency = Currency.USD, TargetDate = Today.AddYears(1) });

        private static async Task<int> AccountAsync(HttpClient client, string name) =>
            await IdAsync(client, "/api/v1/accounts", new AccountRequest
            {
                Name = name, Type = AccountType.Bank, Currency = Currency.USD, OpeningBalance = 1000, OpeningDate = new DateOnly(2026, 1, 1)
            });

        private static async Task<int> NewCategoryAsync(HttpClient client, string name, bool habit = false, decimal? limit = null) =>
            await IdAsync(client, "/api/v1/categories", new CategoryRequest { Name = name, Kind = CategoryKind.Expense, Icon = "tag", IsHabit = habit, MonthlyLimit = limit });

        private static async Task<int> CategoryIdAsync(HttpClient client, string name) =>
            (await client.GetFromJsonAsync<List<CategoryResponse>>("/api/v1/categories", Json))!
                .Single(c => c.Name == name && c.Kind == CategoryKind.Expense).Id;

        private HttpClient Client() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        private async Task<(HttpClient Client, int Id, string Email)> SignedInAsync(string name, string? email = null)
        {
            email ??= $"{Guid.NewGuid():N}@test.local";
            int id;

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { UserName = email, Email = email, FullName = name };

                Assert.True((await users.CreateAsync(user, Password)).Succeeded);
                await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
                id = user.Id;
            }

            var client = Client();
            var response = await client.PostAsJsonAsync("/api/v1/auth/token", new SignInRequest(email, Password), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var tokens = (await response.Content.ReadFromJsonAsync<TokenResponse>(Json))!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            return (client, id, email);
        }
    }
}
