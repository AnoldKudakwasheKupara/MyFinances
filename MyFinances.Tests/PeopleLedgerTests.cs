using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The people ledger (Phase 5): one net per person and currency from
    /// their debts, repayments that move it, settled people, lending
    /// again, overdue, and "Was this a gift or a loan?" turning an
    /// expense into a loan without counting the money twice.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class PeopleLedgerTests(TestDatabase database)
    {
        private static DateOnly Today => UserPreferences.Today;

        [Fact]
        public async Task A_person_with_several_debts_has_one_net_per_currency_and_repayments_move_it()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000);
            var rand = await me.AccountAsync("Rand", Currency.ZAR, 1000);

            await LendAsync(me, "Person A", 200, bank, DebtDirection.OwedToMe);
            await LendAsync(me, "person a", 50, null, DebtDirection.OwedToMe, Currency.USD);
            await LendAsync(me, "Person A", 80, null, DebtDirection.IOwe, Currency.USD);
            await LendAsync(me, "Person A", 300, rand, DebtDirection.OwedToMe);

            var list = await me.People.ListAsync();
            var a = Assert.Single(list.People);
            Assert.Equal(PersonStanding.OwesYou, a.Standing);
            Assert.Equal(2, a.Amounts.Count);

            var usd = a.Amounts.Single(m => m.Currency == Currency.USD);
            Assert.Equal(250m, usd.OwedToMe);
            Assert.Equal(80m, usd.IOwe);
            Assert.Equal(170m, usd.Net);
            Assert.Equal(300m, a.Amounts.Single(m => m.Currency == Currency.ZAR).Net);

            // Totals stay per currency, never added together.
            Assert.Equal(170m, list.Totals.Single(t => t.Currency == Currency.USD).Net);
            Assert.Equal(300m, list.Totals.Single(t => t.Currency == Currency.ZAR).Net);

            // A repayment of 220 spreads over both USD loans, oldest first, and lands in the bank.
            var repaid = await me.People.RepayAsync(a.CounterpartyId, new PersonRepayRequest
            {
                Direction = DebtDirection.OwedToMe, Currency = Currency.USD, Amount = 220, AccountId = bank, Date = Today, Notes = "Most of it"
            });
            Assert.True(repaid.Succeeded, repaid.Message);
            Assert.Contains("$30.00 is still owed", repaid.Message);

            usd = (await me.People.ListAsync()).People.Single().Amounts.Single(m => m.Currency == Currency.USD);
            Assert.Equal(30m, usd.OwedToMe);
            Assert.Equal(-50m, usd.Net);
            Assert.Equal(1000m - 200 + 220, await me.BalanceAsync(bank));

            // Refused beyond what is open, and nothing is half-recorded.
            var tooMuch = await me.People.RepayAsync(a.CounterpartyId, new PersonRepayRequest
            {
                Direction = DebtDirection.OwedToMe, Currency = Currency.USD, Amount = 31, AccountId = bank, Date = Today
            });
            Assert.False(tooMuch.Succeeded);
            Assert.Equal(2, await me.Db.DebtPayments.CountAsync());

            // The history has the loans, the second marked as lent while still owed, and the repayments with the note.
            var ledger = (await me.People.LedgerAsync(a.CounterpartyId))!;
            Assert.Contains(ledger.Timeline, e => e.Kind == PersonEventKind.Lent && e.StillOwedBefore && e.Title.Contains("more"));
            Assert.Equal(2, ledger.Timeline.Count(e => e.Kind == PersonEventKind.RepaidToYou && e.Notes == "Most of it"));
            Assert.Equal(4, ledger.Debts.Count);

            // It matches the people report on today's date.
            var rows = await me.People.AsOfAsync(Today);
            Assert.Equal((30m, 80m), rows.Where(r => r.Currency == Currency.USD).Select(r => (r.OwedToMe, r.IOwe)).Single());
        }

        [Fact]
        public async Task Someone_paid_back_in_full_is_settled_and_stays_on_the_list()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 500);

            var id = await LendAsync(me, "Person C", 60, bank, DebtDirection.OwedToMe);

            var repaid = await me.People.RepayAsync(id, new PersonRepayRequest { Direction = DebtDirection.OwedToMe, Currency = Currency.USD, Amount = 60, Date = Today });
            Assert.True(repaid.Succeeded, repaid.Message);
            Assert.Contains("settled", repaid.Message);

            var c = Assert.Single((await me.People.ListAsync()).People);
            Assert.Equal(PersonStanding.Settled, c.Standing);
            Assert.Empty(c.Amounts);
            Assert.Equal(1, c.AllDebts);
            Assert.Equal(0, c.OpenDebts);
            Assert.Equal(DebtStatus.Settled, (await me.Db.Debts.SingleAsync()).Status);

            // A repayment with no account changes only the debt.
            Assert.Equal(440m, await me.BalanceAsync(bank));
            Assert.Empty(await me.People.AsOfAsync(Today));
        }

        [Fact]
        public async Task Lending_again_to_someone_who_still_owes_you_says_so_gently()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 500);

            var (first, firstNote, _) = await me.People.LendAsync(new LendRequest { Direction = DebtDirection.OwedToMe, Name = "Person A", Amount = 150, AccountId = bank, Date = Today });
            Assert.True(first.Succeeded, first.Message);
            Assert.Null(firstNote);

            var (again, note, _) = await me.People.LendAsync(new LendRequest { Direction = DebtDirection.OwedToMe, Name = "Person A", Amount = 50, AccountId = bank, Date = Today });
            Assert.True(again.Succeeded, again.Message);
            Assert.Equal("Person A still owes you $150.00 from before. With this, they would owe you $200.00.", note);

            // Never in another currency, and never when borrowing.
            Assert.Null(await me.People.LendAgainNoteAsync(null, "Person A", Currency.ZAR, 10));
            var (_, borrowNote, _) = await me.People.LendAsync(new LendRequest { Direction = DebtDirection.IOwe, Name = "Person A", Amount = 5, Currency = Currency.USD, Date = Today });
            Assert.Null(borrowNote);
        }

        [Fact]
        public async Task A_loan_past_its_due_date_is_overdue_and_a_reminder_asks_for_repayment()
        {
            await using var me = await Person.SignUpAsync(database);
            await me.AccountAsync("Bank", Currency.USD, 500);

            var (lent, _, id) = await me.People.LendAsync(new LendRequest
            {
                Direction = DebtDirection.OwedToMe, Name = "Person B", Amount = 80, Currency = Currency.USD,
                Date = Today.AddDays(-30), DueDate = Today.AddDays(-1)
            });
            Assert.True(lent.Succeeded, lent.Message);

            var list = await me.People.ListAsync();
            Assert.Equal(1, list.Overdue);
            Assert.True(list.People.Single().IsOverdue);
            Assert.Equal(Today.AddDays(-1), list.People.Single().NextDue);

            // A due date before the loan began is refused.
            var (early, _, _) = await me.People.LendAsync(new LendRequest
            {
                Direction = DebtDirection.OwedToMe, Name = "Person B", Amount = 1, Currency = Currency.USD, Date = Today, DueDate = Today.AddDays(-2)
            });
            Assert.False(early.Succeeded);

            Assert.True((await me.People.RemindAsync(id!.Value, Today.AddDays(3))).Succeeded);
            Assert.False((await me.People.ListAsync()).People.Single().ReminderDue);

            Assert.True((await me.People.RemindAsync(id.Value, Today)).Succeeded);
            Assert.True((await me.People.ListAsync()).People.Single().ReminderDue);

            Assert.True((await me.People.RemindAsync(id.Value, null)).Succeeded);
            Assert.Null((await me.People.ListAsync()).People.Single().RemindOn);
        }

        [Fact]
        public async Task The_third_payment_to_the_same_person_asks_gift_or_loan_and_a_loan_is_not_counted_twice()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000);
            var family = await me.CategoryAsync("Family Support");

            var first = await ExpenseAsync(me, bank, family, 40, "Cousin T", Today.AddDays(-20));
            var second = await ExpenseAsync(me, bank, family, 30, "Cousin T", Today.AddDays(-5));

            Assert.Null(await me.People.AskAsync(first.Id, null));
            Assert.Null(await me.People.AskAsync(second.Id, null));

            var third = await ExpenseAsync(me, bank, family, 100, "Cousin T", Today);
            var ask = await me.People.AskAsync(third.Id, null);
            Assert.NotNull(ask);
            Assert.Equal(3, ask.Count);
            Assert.Equal(170m, ask.Amount);
            Assert.Equal("This is the third payment to Cousin T in 60 days. Was this a gift or a loan?", ask.Text);

            var balance = await me.BalanceAsync(bank);
            var rows = await me.Db.Transactions.CountAsync();
            var spent = await Spent(me);

            var (answer, partyId) = await me.People.AnswerAsync(new GiftOrLoanRequest { TransactionId = third.Id, Answer = GiftOrLoanAnswer.Loan, DueDate = Today.AddDays(30) });
            Assert.True(answer.Succeeded, answer.Message);

            // The same row became the loan's money out: no new row, the balance unchanged, 100 less spending.
            Assert.Equal(rows, await me.Db.Transactions.CountAsync());
            Assert.Equal(balance, await me.BalanceAsync(bank));
            Assert.Equal(spent - 100, await Spent(me));

            var row = await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == third.Id);
            Assert.Equal(TransactionType.DebtOut, row.Type);
            Assert.Null(row.CategoryId);

            var person = (await me.People.LedgerAsync(partyId!.Value))!;
            Assert.Equal(100m, person.Person.Amounts.Single().OwedToMe);
            Assert.Equal(Today.AddDays(30), person.Person.NextDue);
            Assert.Single(person.Timeline, e => e.Kind == PersonEventKind.Lent && e.TransactionId == third.Id);

            // With a loan open, the question is not asked again.
            var fourth = await ExpenseAsync(me, bank, family, 10, "Cousin T", Today);
            Assert.Null(await me.People.AskAsync(fourth.Id, null));

            // Deleting the loan gives the expense back rather than removing money that left.
            var debt = await me.Db.Debts.AsNoTracking().SingleAsync();
            Assert.True((await me.Debts.DeleteAsync(debt.Id)).Succeeded);
            me.Db.ChangeTracker.Clear();
            var back = await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == third.Id);
            Assert.Equal(TransactionType.Expense, back.Type);
            Assert.Equal(family, back.CategoryId);
            Assert.Equal(balance - 10, await me.BalanceAsync(bank));
        }

        [Fact]
        public async Task Answering_gift_keeps_the_expense_and_stops_asking_for_a_while()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000);
            var family = await me.CategoryAsync("Family Support");

            await ExpenseAsync(me, bank, family, 10, "Gran", Today.AddDays(-2));
            await ExpenseAsync(me, bank, family, 10, "Gran", Today.AddDays(-1));
            var third = await ExpenseAsync(me, bank, family, 10, "Gran", Today);
            Assert.NotNull(await me.People.AskAsync(third.Id, null));

            var (gift, _) = await me.People.AnswerAsync(new GiftOrLoanRequest { TransactionId = third.Id, Answer = GiftOrLoanAnswer.Gift });
            Assert.True(gift.Succeeded, gift.Message);
            Assert.Equal(TransactionType.Expense, (await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == third.Id)).Type);

            var fourth = await ExpenseAsync(me, bank, family, 10, "Gran", Today);
            Assert.Null(await me.People.AskAsync(fourth.Id, null));
            Assert.Equal(Today.AddDays(People.QuietDaysAfterGift), (await me.Db.Counterparties.AsNoTracking().SingleAsync()).GiftAskAfter);

            // Shops are never asked.
            var food = await me.CategoryAsync("Food and Groceries");
            Transaction? shop = null;
            for (var i = 0; i < 3; i++)
                shop = await ExpenseAsync(me, bank, food, 5, "Corner Shop", Today);
            var store = await me.Db.Counterparties.SingleAsync(c => c.Name == "Corner Shop");
            store.Kind = CounterpartyKind.Merchant;
            await me.Db.SaveChangesAsync();
            Assert.Null(await me.People.AskAsync(shop!.Id, null));
        }

        // ---------- Helpers ----------

        private static async Task<int> LendAsync(Person me, string name, decimal amount, int? account, DebtDirection direction, Currency? currency = null)
        {
            var (result, _, id) = await me.People.LendAsync(new LendRequest
            {
                Direction = direction, Name = name, Amount = amount, AccountId = account, Currency = currency, Date = Today.AddDays(-10)
            });

            Assert.True(result.Succeeded, result.Message);
            return id!.Value;
        }

        private static async Task<Transaction> ExpenseAsync(Person me, int account, int category, decimal amount, string to, DateOnly date)
        {
            var result = await me.Ledger.CreateAsync(new TransactionInput
            {
                Type = TransactionType.Expense, Amount = amount, AccountId = account, CategoryId = category,
                Counterparty = to, Date = date, Description = "Paid " + to
            });

            Assert.True(result.Succeeded, result.Error);
            return result.Transaction!;
        }

        private static Task<decimal> Spent(Person me) =>
            me.Db.Transactions.Where(t => t.Type == TransactionType.Expense).SumAsync(t => t.Amount);
    }
}
