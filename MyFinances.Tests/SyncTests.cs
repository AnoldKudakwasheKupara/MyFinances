using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Mobile.Core;
using MyFinances.Services;

namespace MyFinances.Tests
{
	/// <summary>
	/// The app's queue of changes and its sending, run against the real
	/// website with a connection that can be cut at will: before a
	/// request leaves, or after the server has acted but before its
	/// answer arrives.
	/// </summary>
	[Collection(DatabaseCollection.Name)]
	public sealed class SyncTests : IDisposable
	{
		private readonly ApiFactory _factory;
		private readonly string _folder = Path.Combine(Path.GetTempPath(), $"myfinances-outbox-{Guid.NewGuid():N}");

		public SyncTests(TestDatabase database)
		{
			_factory = new ApiFactory(database.ConnectionString);
		}

		public void Dispose()
		{
			_factory.Dispose();

			if (Directory.Exists(_folder))
				Directory.Delete(_folder, recursive: true);
		}

		[Fact]
		public async Task Entries_made_offline_are_sent_when_the_connection_returns()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 500);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			app.Line.Mode = LineMode.Down;

			await app.Outbox.QueueCreateAsync(Expense(bank, food, 20, "Bread"), "Bread");
			await app.Outbox.QueueCreateAsync(Expense(bank, food, 30, "Milk"), "Milk");

			Assert.Equal(SyncOutcome.Offline, await app.Sync.RunAsync());
			Assert.Equal(2, await app.Outbox.CountAsync());

			app.Line.Mode = LineMode.Up;

			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());
			Assert.Equal(0, await app.Outbox.CountAsync());
			Assert.Equal(450m, (await app.Api.AccountAsync(bank)).Balance);
		}

		[Fact]
		public async Task No_connection_as_Android_reports_it_counts_as_offline()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			// Android's own handler says WebException, not HttpRequestException.
			app.Line.Mode = LineMode.DownAsAndroid;
			await app.Outbox.QueueCreateAsync(Expense(bank, food, 3, "Gum"), "Gum");

			Assert.Equal(SyncOutcome.Offline, await app.Sync.RunAsync());
			await Assert.ThrowsAsync<OfflineException>(() => app.Api.AccountsAsync());
			Assert.Equal(1, await app.Outbox.CountAsync());

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());
			Assert.Equal(97m, (await app.Api.AccountAsync(bank)).Balance);
		}

		[Fact]
		public async Task An_answer_lost_on_the_way_back_does_not_record_the_entry_twice()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 500);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			await app.Outbox.QueueCreateAsync(Expense(bank, food, 42.50m, "Groceries"), "Groceries");

			// The server records it, but the phone never hears back.
			app.Line.Mode = LineMode.LoseAnswers;
			Assert.Equal(SyncOutcome.Offline, await app.Sync.RunAsync());
			Assert.Equal(1, await app.Outbox.CountAsync());

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var all = await app.Api.TransactionsAsync(new TransactionQuery());
			Assert.Equal(1, all.TotalCount);
			Assert.Equal(457.50m, (await app.Api.AccountAsync(bank)).Balance);
		}

		[Fact]
		public async Task Changing_or_deleting_an_entry_before_it_is_sent_sends_only_what_is_left()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			app.Line.Mode = LineMode.Down;

			var kept = await app.Outbox.QueueCreateAsync(Expense(bank, food, 10, "Bred"), "Bred");
			var changed = Expense(bank, food, 12, "Bread");
			await app.Outbox.QueueUpdateAsync(null, kept.ClientId, changed, "Bread");

			var dropped = await app.Outbox.QueueCreateAsync(Expense(bank, food, 99, "Mistake"), "Mistake");
			await app.Outbox.QueueDeleteAsync(null, dropped.ClientId, "Mistake");

			Assert.Equal(1, await app.Outbox.CountAsync());

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var only = Assert.Single((await app.Api.TransactionsAsync(new TransactionQuery())).Items);
			Assert.Equal("Bread", only.Description);
			Assert.Equal(12m, only.Amount);
			Assert.Equal(kept.ClientId, only.ClientId);
		}

		[Fact]
		public async Task A_refused_change_waits_with_its_reason_and_does_not_hold_up_the_rest()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			var refused = await app.Outbox.QueueCreateAsync(new TransactionRequest
			{
				Type = TransactionType.Transfer,
				Date = new DateOnly(2026, 11, 1),
				Description = "To itself",
				Amount = 5,
				AccountId = bank,
				ToAccountId = bank
			}, "To itself");
			await app.Outbox.QueueCreateAsync(Expense(bank, food, 7, "Tea"), "Tea");

			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var waiting = Assert.Single(await app.Outbox.AllAsync());
			Assert.Equal(refused.Id, waiting.Id);
			Assert.False(string.IsNullOrEmpty(waiting.Error));
			Assert.Equal(1, (await app.Api.TransactionsAsync(new TransactionQuery())).TotalCount);

			await app.Outbox.DiscardAsync(waiting.Id);
			Assert.Equal(0, await app.Outbox.CountAsync());
		}

		[Fact]
		public async Task A_receipt_photo_taken_offline_follows_its_entry()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);
			byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

			app.Line.Mode = LineMode.Down;
			await app.Outbox.QueueCreateAsync(Expense(bank, food, 15, "Lunch"), "Lunch", jpeg, "lunch.jpg");

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());
			Assert.Equal(0, await app.Outbox.CountAsync());

			var saved = Assert.Single((await app.Api.TransactionsAsync(new TransactionQuery())).Items);
			Assert.True(saved.HasReceipt);
			Assert.Equal(jpeg, (await app.Api.ReceiptAsync(saved.Id)).Bytes);
		}

		[Fact]
		public async Task Changes_to_an_entry_already_on_the_server_are_sent_by_its_id()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);
			var one = await app.Api.CreateTransactionAsync(Expense(bank, food, 10, "One"));
			var two = await app.Api.CreateTransactionAsync(Expense(bank, food, 20, "Two"));

			app.Line.Mode = LineMode.Down;
			await app.Outbox.QueueUpdateAsync(one.Id, null, Expense(bank, food, 11, "One, corrected"), "One, corrected");
			await app.Outbox.QueueDeleteAsync(two.Id, null, "Two");

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var left = Assert.Single((await app.Api.TransactionsAsync(new TransactionQuery())).Items);
			Assert.Equal("One, corrected", left.Description);
			Assert.Equal(89m, (await app.Api.AccountAsync(bank)).Balance);
		}

		[Fact]
		public async Task A_new_name_typed_offline_becomes_one_payee_once_sent()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			app.Line.Mode = LineMode.Down;

			var bread = Expense(bank, food, 2, "Bread");
			bread.Counterparty = "Corner Shop";
			var milk = Expense(bank, food, 1, "Milk");
			milk.Counterparty = "corner  shop";

			await app.Outbox.QueueCreateAsync(bread, "Bread");
			await app.Outbox.QueueCreateAsync(milk, "Milk");
			Assert.Equal(SyncOutcome.Offline, await app.Sync.RunAsync());

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var shop = Assert.Single(await app.Api.GetAsync<List<CounterpartyResponse>>("counterparties"));
			Assert.Equal("Corner Shop", shop.Name);
			Assert.Equal(2, shop.ExpenseCount);
		}

		[Fact]
		public async Task Lending_and_borrowing_by_name_offline_become_one_person_once_sent()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 500);

			app.Line.Mode = LineMode.Down;

			await app.Outbox.QueueSendAsync("POST", "people/lend",
				new LendRequest { Direction = DebtDirection.OwedToMe, Name = "Cousin Tari", Amount = 100, AccountId = bank, Date = new DateOnly(2026, 11, 1) },
				"Lend 100 to Cousin Tari", "people");
			await app.Outbox.QueueSendAsync("POST", "people/lend",
				new LendRequest { Direction = DebtDirection.IOwe, Name = "cousin  tari", Amount = 30, Currency = Currency.USD, Date = new DateOnly(2026, 11, 2) },
				"Borrow 30 from cousin tari", "people");
			Assert.Equal(SyncOutcome.Offline, await app.Sync.RunAsync());

			// The answer to the first is lost: sending it again does not lend twice.
			app.Line.Mode = LineMode.LoseAnswers;
			await app.Sync.RunAsync();
			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var people = await app.Api.GetAsync<PeopleResponse>("people");
			var tari = Assert.Single(people.People);
			Assert.Equal("Cousin Tari", tari.Name);
			var usd = Assert.Single(tari.Amounts);
			Assert.Equal(100m, usd.OwedToMe);
			Assert.Equal(30m, usd.IOwe);
			Assert.Equal(70m, usd.Net);
			Assert.Equal(PersonStanding.OwesYou, tari.Standing);

			// Lent from the bank; the borrowing had no account, so only the lending moved money.
			Assert.Equal(400m, (await app.Api.AccountAsync(bank)).Balance);
		}

		[Fact]
		public async Task A_spender_named_offline_becomes_one_member_once_sent()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			app.Line.Mode = LineMode.Down;

			var sweets = Expense(bank, food, 2, "Sweets");
			sweets.Spender = "Tafadzwa";
			var juice = Expense(bank, food, 1, "Juice");
			juice.Spender = "  tafadzwa ";
			var bread = Expense(bank, food, 3, "Bread");

			await app.Outbox.QueueCreateAsync(sweets, "Sweets");
			await app.Outbox.QueueCreateAsync(juice, "Juice");
			await app.Outbox.QueueCreateAsync(bread, "Bread");
			Assert.Equal(SyncOutcome.Offline, await app.Sync.RunAsync());

			app.Line.Mode = LineMode.Up;
			Assert.Equal(SyncOutcome.Done, await app.Sync.RunAsync());

			var members = (await app.Api.GetAsync<List<MemberResponse>>("members"))!;
			Assert.Equal(2, members.Count);
			Assert.True(members[0].IsAccountHolder);
			Assert.Equal(0, members[0].ExpenseCount); // the bread was not recorded for anyone

			var child = members.Single(m => !m.IsAccountHolder);
			Assert.Equal("Tafadzwa", child.Name);
			Assert.Equal(2, child.ExpenseCount);
			Assert.Equal(3m, child.Spent);
		}

		[Fact]
		public async Task The_queue_survives_the_app_closing()
		{
			var app = await SignedInAppAsync();
			var bank = await app.AccountAsync("Bank", 100);
			var food = await app.CategoryAsync(CategoryKind.Expense);

			await app.Outbox.QueueCreateAsync(Expense(bank, food, 5, "Sweets"), "Sweets", [0xFF, 0xD8, 0xFF, 0xE0], "s.jpg");

			// A new app start reads the same folder.
			var reopened = new Outbox(_folder);
			var op = Assert.Single(await reopened.AllAsync());

			Assert.Equal("Sweets", op.Summary);
			Assert.NotNull(await reopened.ReceiptBytesAsync(op));
		}

		// ---------- Helpers ----------

		private static TransactionRequest Expense(int account, int category, decimal amount, string description) => new()
		{
			Type = TransactionType.Expense,
			Date = new DateOnly(2026, 11, 10),
			Description = description,
			Amount = amount,
			AccountId = account,
			CategoryId = category
		};

		private async Task<PhoneApp> SignedInAppAsync()
		{
			var email = $"{Guid.NewGuid():N}@test.local";
			const string password = "Test-password-1";

			using (var scope = _factory.Services.CreateScope())
			{
				var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
				var user = new ApplicationUser { UserName = email, Email = email, FullName = "Phone Person" };
				Assert.True((await users.CreateAsync(user, password)).Succeeded);
				await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
			}

			var line = new Line(_factory.Server.CreateHandler());
			var session = new MemorySession();
			var api = new ApiClient(new HttpClient(line), session);

			await session.StoreAsync(await api.SignInAsync(session.ServerUrl, new SignInRequest(email, password)));

			var outbox = new Outbox(_folder);

			return new PhoneApp(api, outbox, new SyncEngine(api, outbox), line);
		}

		private sealed record PhoneApp(ApiClient Api, Outbox Outbox, SyncEngine Sync, Line Line)
		{
			public async Task<int> AccountAsync(string name, decimal opening) =>
				(await Api.CreateAccountAsync(new AccountRequest
				{
					Name = name,
					OpeningBalance = opening,
					OpeningDate = new DateOnly(2026, 1, 1)
				})).Id;

			public async Task<int> CategoryAsync(CategoryKind kind) =>
				(await Api.CategoriesAsync()).First(c => c.Kind == kind && c.IsActive).Id;
		}

		private sealed class MemorySession : ISession
		{
			private StoredTokens? _tokens;

			public string ServerUrl => "http://localhost";

			public Task<StoredTokens?> TokensAsync() => Task.FromResult(_tokens);

			public Task StoreAsync(TokenResponse tokens)
			{
				_tokens = StoredTokens.From(tokens);
				return Task.CompletedTask;
			}

			public void SignOut() => _tokens = null;
		}

		private enum LineMode
		{
			Up,
			Down,
			DownAsAndroid,
			LoseAnswers
		}

		/// <summary>The phone's connection, which the test can cut.</summary>
		private sealed class Line(HttpMessageHandler server) : DelegatingHandler(server)
		{
			public LineMode Mode { get; set; }

			protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				if (Mode == LineMode.Down)
					throw new HttpRequestException("No signal.");

				if (Mode == LineMode.DownAsAndroid)
#pragma warning disable SYSLIB0014 // WebException is what Android's handler throws.
					throw new WebException("Failed to connect to /10.0.2.2:5180");
#pragma warning restore SYSLIB0014

				var response = await base.SendAsync(request, cancellationToken);

				if (Mode == LineMode.LoseAnswers && request.Method != HttpMethod.Get && response.StatusCode != HttpStatusCode.Unauthorized)
					throw new HttpRequestException("The answer was lost.");

				return response;
			}
		}
	}
}
