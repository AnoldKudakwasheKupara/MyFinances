using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Importing;

namespace MyFinances.Tests
{
    /// <summary>
    /// Phase 8 against a real ledger: regular entries that wait to be
    /// confirmed, imports (CSV with debit and credit columns, a workbook,
    /// pasted statements) that post nothing before review, rules learned
    /// from edits, duplicates flagged, a balances sheet as the starting
    /// position, undo and the edit history, and unrecorded days.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public class CaptureTests(TestDatabase database)
    {
        private static DateOnly D(string date) => DateOnly.Parse(date);

        private static async Task<int> CountAsync(Person me) => await me.Db.Transactions.CountAsync();

        // ---------- Regular entries ----------

        [Fact]
        public async Task A_regular_entry_waits_and_is_never_posted_until_confirmed()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 100);
            var today = UserPreferences.Today;

            var (saved, id) = await me.Recurring.SaveAsync(null, new RecurringEntryRequest
            {
                Name = "Salary", Type = TransactionType.Income, Amount = 1500, AccountId = bank,
                CategoryId = (await me.Db.Categories.FirstAsync(c => c.Kind == CategoryKind.Income)).Id,
                Counterparty = "Acme Ltd", Frequency = Frequency.Monthly, NextDate = today.AddDays(-1)
            });
            Assert.True(saved.Succeeded, saved.Message);

            // Due, pending, and nothing in the ledger.
            var pending = await me.Recurring.PendingAsync(today);
            Assert.Equal(1, pending.Count);
            Assert.Equal(id, pending.Due[0].Id);
            Assert.Equal(0, await CountAsync(me));
            Assert.Equal(1, await me.Recurring.CountDueAsync(today));

            // Confirmed, changed this time: one entry, and the next date moves on a month.
            var (confirmed, transactionId) = await me.Recurring.ConfirmAsync(id!.Value, new RecurringConfirmRequest { Date = today.AddDays(-1), Amount = 1550 });
            Assert.True(confirmed.Succeeded, confirmed.Message);
            var entry = await me.Db.Transactions.Include(t => t.Party).SingleAsync();
            Assert.Equal(transactionId, entry.Id);
            Assert.Equal(1550, entry.Amount);
            Assert.Equal("Acme Ltd", entry.Party!.Name);
            Assert.Equal(today.AddDays(-1), entry.RecurringDate);
            Assert.Equal(today.AddDays(-1).AddMonths(1), (await me.Recurring.GetAsync(id.Value, today))!.NextDate);
            Assert.Equal(0, (await me.Recurring.PendingAsync(today)).Count);

            // The same occurrence again is refused, never a second entry.
            var again = await me.Recurring.ConfirmAsync(id.Value, new RecurringConfirmRequest { Date = today.AddDays(-1) });
            Assert.False(again.Result.Succeeded);
            Assert.Equal(1, await CountAsync(me));

            // Deleting the entry puts the occurrence back to pending.
            Assert.True((await me.Ledger.DeleteAsync(entry.Id)).Succeeded);
            Assert.Equal(today.AddDays(-1), (await me.Recurring.GetAsync(id.Value, today))!.NextDate);
        }

        [Fact]
        public async Task Skipping_moves_on_without_recording_and_the_date_follows_the_frequency()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 100);
            var groceries = await me.CategoryAsync("Food and Groceries");
            var today = UserPreferences.Today;

            var (_, fortnightly) = await me.Recurring.SaveAsync(null, new RecurringEntryRequest
            {
                Name = "Support for Mum", Type = TransactionType.Expense, Amount = 50, AccountId = bank, CategoryId = groceries,
                Frequency = Frequency.Weekly, Every = 2, NextDate = today
            });
            var (_, quarterly) = await me.Recurring.SaveAsync(null, new RecurringEntryRequest
            {
                Name = "Insurance", Type = TransactionType.Expense, Amount = 90, AccountId = bank, CategoryId = groceries,
                Frequency = Frequency.Quarterly, NextDate = today
            });

            Assert.Equal("Every 2 weeks (fortnightly)", (await me.Recurring.GetAsync(fortnightly!.Value, today))!.Schedule);

            var skipped = await me.Recurring.SkipAsync(fortnightly.Value, new RecurringSkipRequest { Date = today });
            Assert.True(skipped.Succeeded, skipped.Message);
            Assert.Equal(today.AddDays(14), (await me.Recurring.GetAsync(fortnightly.Value, today))!.NextDate);
            Assert.Equal(0, await CountAsync(me));

            // A stale tap (the date already moved on) is refused.
            Assert.False((await me.Recurring.SkipAsync(fortnightly.Value, new RecurringSkipRequest { Date = today })).Succeeded);

            Assert.True((await me.Recurring.ConfirmAsync(quarterly!.Value, new RecurringConfirmRequest { Date = today })).Result.Succeeded);
            Assert.Equal(today.AddMonths(3), (await me.Recurring.GetAsync(quarterly.Value, today))!.NextDate);

            // A repeat with the same ClientId is the first one, not a second entry.
            var (_, yearly) = await me.Recurring.SaveAsync(null, new RecurringEntryRequest
            {
                Name = "Licence", Type = TransactionType.Expense, Amount = 20, AccountId = bank, CategoryId = groceries,
                Frequency = Frequency.Yearly, NextDate = today
            });
            var client = Guid.NewGuid();
            var first = await me.Recurring.ConfirmAsync(yearly!.Value, new RecurringConfirmRequest { Date = today, ClientId = client });
            var repeat = await me.Recurring.ConfirmAsync(yearly.Value, new RecurringConfirmRequest { Date = today, ClientId = client });
            Assert.Equal(first.TransactionId, repeat.TransactionId);
            Assert.Equal(today.AddYears(1), (await me.Recurring.GetAsync(yearly.Value, today))!.NextDate);
            Assert.Equal(2, await CountAsync(me));
        }

        // ---------- Import ----------

        [Fact]
        public async Task A_csv_with_debit_and_credit_columns_waits_in_review_until_posted()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 1000, "2026-01-01");

            var csv = """
                Date,Details,Debit,Credit,Balance
                03/11/2026,POS purchase SPAR Avondale,45.20,,954.80
                05/11/2026,Salary ACME LTD,,"1,500.00","2,454.80"
                07/11/2026,ZESA prepaid token 1234,30.00,,"2,424.80"
                """;

            var (result, ids) = await me.Imports.UploadAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv)), "bank.csv", bank, null);
            Assert.True(result.Succeeded, result.Message);

            var details = (await me.Imports.GetAsync(ids.Single()))!;
            Assert.Equal(ImportKind.Transactions, details.Batch.Kind);
            Assert.Equal(0, details.Batch.Mapping!.Date);
            Assert.Equal(1, details.Batch.Mapping.Description);
            Assert.Equal(2, details.Batch.Mapping.Debit);
            Assert.Equal(3, details.Batch.Mapping.Credit);
            Assert.Equal(3, details.Rows.Count);

            var spar = details.Rows[0];
            Assert.Equal(D("2026-11-03"), spar.Date);
            Assert.Equal(45.20m, spar.Amount);
            Assert.Equal(TransactionType.Expense, spar.Type);
            var salary = details.Rows[1];
            Assert.Equal(1500m, salary.Amount);
            Assert.Equal(TransactionType.Income, salary.Type);

            // Nothing is posted before review; rows without a category wait.
            Assert.Equal(0, await CountAsync(me));
            Assert.All(details.Rows, r => Assert.Equal("Pick a category.", r.Problem));
            var none = await me.Imports.PostAsync(details.Batch.Id, new ImportPostRequest());
            Assert.Equal(0, none!.Posted);
            Assert.Equal(0, await CountAsync(me));

            // Fixed in review, then posted: only those rows reach the ledger.
            var groceries = await me.CategoryAsync("Food and Groceries");
            var income = (await me.Db.Categories.FirstAsync(c => c.Kind == CategoryKind.Income)).Id;
            Assert.True((await me.Imports.EditRowAsync(details.Batch.Id, spar.Id, new ImportRowRequest { CategoryId = groceries, Counterparty = "Spar" })).Succeeded);
            Assert.True((await me.Imports.EditRowAsync(details.Batch.Id, salary.Id, new ImportRowRequest { CategoryId = income })).Succeeded);

            var posted = await me.Imports.PostAsync(details.Batch.Id, new ImportPostRequest());
            Assert.Equal(2, posted!.Posted);
            Assert.Equal(1, posted.Waiting);
            Assert.Equal(2, await CountAsync(me));
            Assert.Equal(1000 - 45.20m + 1500, await me.BalanceAsync(bank));

            // Posted entries say they came from an import.
            var made = await me.Db.TransactionChanges.Where(c => c.Field == "Created").ToListAsync();
            Assert.All(made, c => Assert.Equal("import", c.ChangedBy));
        }

        [Fact]
        public async Task A_workbook_sheet_is_read_with_one_amount_column()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 0, "2026-01-01");

            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("Spending");
            sheet.Cell(1, 1).Value = "Date";
            sheet.Cell(1, 2).Value = "Item";
            sheet.Cell(1, 3).Value = "Amount";
            sheet.Cell(1, 4).Value = "Category";
            sheet.Cell(2, 1).Value = new DateTime(2026, 10, 2);
            sheet.Cell(2, 2).Value = "Bread and milk";
            sheet.Cell(2, 3).Value = 4.5;
            sheet.Cell(2, 4).Value = "Food and Groceries";
            sheet.Cell(3, 1).Value = new DateTime(2026, 10, 4);
            sheet.Cell(3, 2).Value = "Bus fare";
            sheet.Cell(3, 3).Value = 1.25;
            book.AddWorksheet("Empty");

            using var file = new MemoryStream();
            book.SaveAs(file);
            file.Position = 0;

            var (result, ids) = await me.Imports.UploadAsync(file, "money.xlsx", bank, null);
            Assert.True(result.Succeeded, result.Message);
            var details = (await me.Imports.GetAsync(Assert.Single(ids)))!;

            // Every figure positive: a list of spending.
            Assert.False(details.Batch.Mapping!.PositiveIsIncome);
            var bread = details.Rows[0];
            Assert.Equal(D("2026-10-02"), bread.Date);
            Assert.Equal(4.5m, bread.Amount);
            Assert.Equal(TransactionType.Expense, bread.Type);
            Assert.Equal(await me.CategoryAsync("Food and Groceries"), bread.CategoryId);
            Assert.Null(bread.Problem);
            Assert.Equal("Pick a category.", details.Rows[1].Problem);

            Assert.Equal(1, (await me.Imports.PostAsync(details.Batch.Id, new ImportPostRequest()))!.Posted);
            Assert.Equal(1, await CountAsync(me));
        }

        [Fact]
        public void The_paste_parser_reads_mobile_money_and_bank_lines()
        {
            var today = new DateOnly(2026, 12, 4);
            var text = """
                Confirmed. You have paid USD 25.00 to OK ZIMBABWE (MERCHANT 12345) on 03/12/2026 14:22. Txn ID: PP241203.1422.A12345. New wallet balance: USD 120.50.

                You have received USD 100.00 from JOHN MOYO 0771234567 on 01/12/2026. New balance: USD 145.50
                02/12/2026  POS PURCHASE SPAR AVONDALE   -45.20   1,204.80
                2026-11-30 Salary ACME LTD 1,500.00 CR
                28 Nov 2026 Transfer to Mary ZWG 500.00
                Nothing to read here
                """;

            var lines = StatementParser.Parse(text, today);

            Assert.Equal(5, lines.Count);

            var paid = lines[0];
            Assert.Equal(D("2026-12-03"), paid.Date);
            Assert.Equal(25.00m, paid.Amount);
            Assert.Equal(Currency.USD, paid.Currency);
            Assert.Equal(TransactionType.Expense, paid.Type);
            Assert.Equal("OK ZIMBABWE", paid.Payer);
            Assert.Equal(120.50m, paid.Balance);

            var received = lines[1];
            Assert.Equal(D("2026-12-01"), received.Date);
            Assert.Equal(100m, received.Amount);
            Assert.Equal(TransactionType.Income, received.Type);
            Assert.Equal("JOHN MOYO", received.Payer);

            var pos = lines[2];
            Assert.Equal(D("2026-12-02"), pos.Date);
            Assert.Equal(45.20m, pos.Amount);
            Assert.Equal(TransactionType.Expense, pos.Type);
            Assert.Equal(1204.80m, pos.Balance);
            Assert.Contains("SPAR AVONDALE", pos.Description);

            var salary = lines[3];
            Assert.Equal(D("2026-11-30"), salary.Date);
            Assert.Equal(1500m, salary.Amount);
            Assert.Equal(TransactionType.Income, salary.Type);

            var transfer = lines[4];
            Assert.Equal(D("2026-11-28"), transfer.Date);
            Assert.Equal(500m, transfer.Amount);
            Assert.Equal(Currency.ZWG, transfer.Currency);
            Assert.Equal(TransactionType.Expense, transfer.Type);
        }

        [Fact]
        public void Figures_are_read_as_statements_write_them()
        {
            Assert.Equal(1234.56m, ImportService.ParseAmount("1,234.56"));
            Assert.Equal(-12m, ImportService.ParseAmount("(12.00)"));
            Assert.Equal(-12m, ImportService.ParseAmount("12.00 DR"));
            Assert.Equal(12m, ImportService.ParseAmount("12.00 CR"));
            Assert.Equal(-5m, ImportService.ParseAmount("-$5.00"));
            Assert.Equal(1234.56m, ImportService.ParseAmount("1.234,56"));
            Assert.Equal(12.5m, ImportService.ParseAmount("USD 12.50"));
            Assert.Null(ImportService.ParseAmount("Spar"));
            Assert.Equal(D("2026-04-03"), ImportService.ParseDate("03/04/2026", dayFirst: true));
            Assert.Equal(D("2026-03-04"), ImportService.ParseDate("03/04/2026", dayFirst: false));
            Assert.Equal(D("2026-12-31"), ImportService.ParseDate("12/31/2026", dayFirst: true));
            Assert.Null(ImportService.ParseDate("Rent for flat 3", dayFirst: true));
        }

        [Fact]
        public async Task Rules_are_learned_from_edits_and_fill_the_next_import()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 500, "2026-01-01");
            var groceries = await me.CategoryAsync("Food and Groceries");

            var (_, first) = await me.Imports.PasteAsync(new ImportPasteRequest
            {
                Text = "02/11/2026 POS purchase SPAR Avondale -20.00\n04/11/2026 POS purchase SPAR Avondale -11.00",
                AccountId = bank
            }, UserPreferences.Today);
            var rows = (await me.Imports.GetAsync(first!.Value))!.Rows;
            Assert.All(rows, r => Assert.Null(r.CategoryId));

            // One correction teaches a rule, and the row like it in the same import is filled too.
            Assert.True((await me.Imports.EditRowAsync(first.Value, rows[0].Id, new ImportRowRequest { CategoryId = groceries, Counterparty = "Spar" })).Succeeded);
            var rule = await me.Db.MatchRules.Include(r => r.Party).SingleAsync();
            Assert.Equal("spar avondale", rule.Contains);
            Assert.True(rule.Learned);
            Assert.Equal("Spar", rule.Party!.Name);
            var after = (await me.Imports.GetAsync(first.Value))!.Rows;
            Assert.All(after, r => Assert.Equal(groceries, r.CategoryId));
            Assert.Equal(rule.Id, after[1].RuleId);

            // The next import is filled in by the rule.
            var (_, second) = await me.Imports.PasteAsync(new ImportPasteRequest { Text = "09/11/2026 SPAR AVONDALE 5.50 DR", AccountId = bank }, UserPreferences.Today);
            var next = Assert.Single((await me.Imports.GetAsync(second!.Value))!.Rows);
            Assert.Equal(groceries, next.CategoryId);
            Assert.Equal(rule.CounterpartyId, next.CounterpartyId);
            Assert.Null(next.Problem);
            Assert.Equal(1, (await me.Imports.PostAsync(second.Value, new ImportPostRequest()))!.Posted);

            // Changing an imported entry's category teaches it too.
            var transport = await me.CategoryAsync("Transport and Fuel");
            var entry = await me.Db.Transactions.AsNoTracking().SingleAsync();
            var input = HistoryService.InputOf(entry);
            input.CategoryId = transport;
            Assert.True((await me.Ledger.UpdateAsync(entry.Id, input)).Succeeded);
            me.Db.ChangeTracker.Clear();
            Assert.Equal(transport, (await me.Db.MatchRules.SingleAsync()).CategoryId);
        }

        [Fact]
        public async Task A_row_like_an_entry_already_in_the_ledger_is_flagged_not_blocked()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 500, "2026-01-01");
            var groceries = await me.CategoryAsync("Food and Groceries");
            var existing = await me.RecordAsync(TransactionType.Expense, 45.20m, bank, "2026-11-03", "Food and Groceries");

            var (_, id) = await me.Imports.PasteAsync(new ImportPasteRequest
            {
                Text = "03/11/2026 SPAR -45.20\n04/11/2026 SPAR -45.20",
                AccountId = bank
            }, UserPreferences.Today);
            var rows = (await me.Imports.GetAsync(id!.Value))!.Rows;
            Assert.Equal(existing.Id, rows[0].DuplicateOfId);
            Assert.StartsWith(Capture.DuplicateText, rows[0].DuplicateText);
            Assert.Null(rows[1].DuplicateOfId);

            foreach (var r in rows)
                await me.Imports.EditRowAsync(id.Value, r.Id, new ImportRowRequest { CategoryId = groceries, Learn = false });

            // Left out by default, added when asked for.
            Assert.Equal(1, (await me.Imports.PostAsync(id.Value, new ImportPostRequest()))!.Posted);
            Assert.Equal(1, (await me.Imports.PostAsync(id.Value, new ImportPostRequest { IncludeDuplicates = true }))!.Posted);
            Assert.Equal(3, await CountAsync(me));
        }

        [Fact]
        public async Task A_balances_sheet_becomes_the_starting_position()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("CBZ Bank", Currency.USD, 0, "2026-01-01");
            var wallet = await me.AccountAsync("EcoCash", Currency.USD, 0, "2026-01-01");

            var csv = "Account,Balance\nCBZ Bank,\"1,250.00\"\nEcoCash,80.50\nOld account,10\n";
            var (result, ids) = await me.Imports.UploadAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv)), "balances.csv", null, null);
            Assert.True(result.Succeeded, result.Message);

            var details = (await me.Imports.GetAsync(ids.Single()))!;
            Assert.Equal(ImportKind.Balances, details.Batch.Kind);
            Assert.StartsWith("No account called", details.Rows[2].Problem);

            var asOf = UserPreferences.Today;
            var used = await me.Imports.UseAsBalancesAsync(details.Batch.Id, asOf, asOf);
            Assert.True(used.Succeeded, used.Message);
            Assert.Equal(1250m, await me.BalanceAsync(bank));
            Assert.Equal(80.50m, await me.BalanceAsync(wallet));
            Assert.Equal(0, await CountAsync(me));

            // Posting a balances sheet as entries is not offered.
            Assert.Equal(0, (await me.Imports.PostAsync(details.Batch.Id, new ImportPostRequest()))!.Posted);
        }

        // ---------- Undo and history ----------

        [Fact]
        public async Task Undo_takes_back_a_new_entry_or_an_edit_and_the_history_shows_each_change()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 100);
            var groceries = await me.CategoryAsync("Food and Groceries");
            var transport = await me.CategoryAsync("Transport and Fuel");

            // A new entry: undo removes it.
            var made = await me.RecordAsync(TransactionType.Expense, 12, bank, UserPreferences.Today.ToString("yyyy-MM-dd"), "Food and Groceries");
            var (undone, deleted) = await me.History.UndoAsync(made.Id);
            Assert.True(undone.Succeeded, undone.Message);
            Assert.True(deleted);
            Assert.Equal(0, await CountAsync(me));

            // An edit: the history lists the fields, and undo puts them back.
            var entry = await me.RecordAsync(TransactionType.Expense, 30, bank, UserPreferences.Today.ToString("yyyy-MM-dd"), "Food and Groceries");
            var input = HistoryService.InputOf(await me.Db.Transactions.AsNoTracking().SingleAsync(t => t.Id == entry.Id));
            input.Amount = 35;
            input.CategoryId = transport;
            input.Description = "Taxi";
            Assert.True((await me.Ledger.UpdateAsync(entry.Id, input)).Succeeded);

            var history = (await me.History.GetAsync(entry.Id))!;
            Assert.Equal("website", history.CreatedBy);
            Assert.Equal(3, history.Changes.Count);
            var amount = history.Changes.Single(c => c.Field == "Amount");
            Assert.Equal("$30.00", amount.OldValue);
            Assert.Equal("$35.00", amount.NewValue);
            Assert.Equal("Amount", amount.Label);
            var category = history.Changes.Single(c => c.Field == "CategoryId");
            Assert.Equal("Food and Groceries", category.OldValue);
            Assert.Equal("Transport and Fuel", category.NewValue);
            Assert.True(history.CanUndo);

            var (back, gone) = await me.History.UndoAsync(entry.Id);
            Assert.True(back.Succeeded, back.Message);
            Assert.False(gone);
            me.Db.ChangeTracker.Clear();
            var restored = await me.Db.Transactions.SingleAsync(t => t.Id == entry.Id);
            Assert.Equal(30, restored.Amount);
            Assert.Equal(groceries, restored.CategoryId);
            Assert.Equal("Expense 30", restored.Description);

            // The undo is in the history too.
            var after = (await me.History.GetAsync(entry.Id))!;
            Assert.Equal(6, after.Changes.Count);
            Assert.Equal(3, after.Changes.Count(c => c.ChangedBy == "undo"));

            // After the window, undo is refused and the entry stays.
            await me.Db.TransactionChanges.Where(c => c.TransactionId == entry.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.ChangedAt, c => c.ChangedAt.AddMinutes(-(Capture.UndoMinutes + 1))));
            await me.Db.Transactions.Where(t => t.Id == entry.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.CreatedAt, t => t.CreatedAt.AddMinutes(-(Capture.UndoMinutes + 1))));
            Assert.False((await me.History.GetAsync(entry.Id))!.CanUndo);
            Assert.False((await me.History.UndoAsync(entry.Id)).Result.Succeeded);
            Assert.Equal(1, await CountAsync(me));
        }

        // ---------- Unrecorded days and hidden amounts ----------

        [Fact]
        public async Task Unrecorded_days_count_the_days_with_no_entries_from_the_ledger_start()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 100, "2026-01-01");
            await me.RecordAsync(TransactionType.Expense, 5, bank, "2026-06-02", "Food and Groceries");
            await me.RecordAsync(TransactionType.Expense, 5, bank, "2026-06-02", "Food and Groceries");
            await me.RecordAsync(TransactionType.Expense, 5, bank, "2026-06-05", "Food and Groceries");

            var gaps = (await RecordingGaps.UnrecordedAsync(me.Db, D("2026-06-01"), D("2026-06-30"), D("2026-06-06")))!;
            Assert.Equal(6, gaps.Days);
            Assert.Equal(4, gaps.Count);
            Assert.Equal([D("2026-06-01"), D("2026-06-03"), D("2026-06-04"), D("2026-06-06")], gaps.Dates);
            Assert.Contains("4 of 6 days", gaps.Text);

            // From the ledger start date when it is later than the cycle start.
            var settings = await me.Db.UserSettings.SingleAsync();
            settings.LedgerStartDate = D("2026-06-04");
            await me.Db.SaveChangesAsync();
            var later = (await RecordingGaps.UnrecordedAsync(me.Db, D("2026-06-01"), D("2026-06-30"), D("2026-06-06")))!;
            Assert.Equal(3, later.Days);
            Assert.Equal(2, later.Count);

            // A cycle not begun yet has nothing to say.
            Assert.Null(await RecordingGaps.UnrecordedAsync(me.Db, D("2026-07-01"), D("2026-07-31"), D("2026-06-06")));
        }

        [Fact]
        public void Amounts_are_masked_only_inside_a_hidden_scope()
        {
            Assert.Equal("$12.50", Money.Format(12.5m, Currency.USD));

            using (Money.HideAmounts())
            {
                Assert.Equal(Money.Mask, Money.Format(12.5m, Currency.USD));
                Assert.Equal(Money.Mask, Money.Signed(-3m, Currency.USD));
                Assert.Equal("Spent " + Money.Mask + " of " + Money.Mask + ".", Money.MaskFigures("Spent $12.50 of USD 1,200.00."));
            }

            Assert.Equal("$12.50", Money.Format(12.5m, Currency.USD));
            Assert.Equal("Spent $12.50.", Money.MaskFigures("Spent $12.50."));
        }
    }
}
