using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.Services.Reporting;
using MyFinances.ViewModels;

namespace MyFinances.Tests
{
    [Collection(DatabaseCollection.Name)]
    public class FinancialPositionTests(TestDatabase database)
    {
        private static ReportService Reports(Person p) => new(
            p.Db, p.Analytics, p.Balances, p.Currency, p.Budgets, p.Goals, p.Debts, p.NetWorth, p.Preferences,
            p.Habits, p.Plans, p.Arrangements, p.People, p.Projects, new InsightsService(p.Db, p.Analytics, p.Plans, p.Preferences));

        [Fact]
        public async Task Assets_and_liabilities_split_into_current_and_non_current_beside_a_year_before()
        {
            await using var me = await Person.SignUpAsync(database);
            var bank = await me.AccountAsync("Bank", Currency.USD, 2000, opened: "2026-01-01");
            await me.AccountAsync("Card", Currency.USD, -150, opened: "2026-01-01");

            // Borrowed with no due date or plan: due now, so current. The bank gets the 500.
            await me.Debts.CreateAsync(new DebtFormViewModel
            {
                Direction = DebtDirection.IOwe, Description = "Loan", Counterparty = "Brother",
                OriginalAmount = 500, Currency = Currency.USD, StartDate = new DateOnly(2026, 2, 1),
                DisbursementAccountId = bank
            });

            // Owed to me, due in almost two years: non-current.
            me.Db.Debts.Add(new Debt
            {
                Direction = DebtDirection.OwedToMe, Description = "Car money", Counterparty = "Cousin",
                OriginalAmount = 1200, Currency = Currency.USD, StartDate = new DateOnly(2026, 2, 1), DueDate = new DateOnly(2028, 1, 1)
            });

            me.Db.Holdings.AddRange(
                new Holding
                {
                    Kind = HoldingKind.Asset, Name = "Car", Category = HoldingCategory.Vehicle, Currency = Currency.USD,
                    Valuations = { new HoldingValuation { Date = new DateOnly(2026, 1, 1), Value = 7500 } }
                },
                new Holding
                {
                    Kind = HoldingKind.Liability, Name = "Store account", Category = HoldingCategory.OtherObligation, Currency = Currency.USD,
                    Valuations = { new HoldingValuation { Date = new DateOnly(2026, 1, 1), Value = 300 } }
                },
                new Holding
                {
                    Kind = HoldingKind.Liability, Name = "Mortgage", Category = HoldingCategory.Loan, Currency = Currency.USD,
                    Valuations = { new HoldingValuation { Date = new DateOnly(2026, 1, 1), Value = 4000 } }
                });
            await me.Db.SaveChangesAsync();

            var definition = ReportService.All.Single(d => d.Key == "financial-position");
            var day = new DateOnly(2026, 3, 15);
            var report = await Reports(me).BuildAsync(definition, new DateRange(day, day));

            decimal? Line(string label, int column = 3) =>
                report.Rows.Single(r => r[0].Text == label)[column].Value;

            Assert.Equal("15 Mar 2026", report.Columns[3].Header);
            Assert.Equal("15 Mar 2025", report.Columns[4].Header);

            // 2,000 + 500 borrowed in the bank.
            Assert.Equal(2500, Line("Total current assets"));
            Assert.Equal(1200 + 7500, Line("Total non-current assets"));
            Assert.Equal(11200, Line("Total assets"));

            // The loan, the store account and the overdrawn card.
            Assert.Equal(500 + 300 + 150, Line("Total current liabilities"));
            Assert.Equal(150, Line("Card"));
            Assert.Equal(4000, Line("Total non-current liabilities"));
            Assert.Equal(4950, Line("Total liabilities"));

            Assert.Equal(11200 - 4950, report.Totals![3].Value);

            // Nothing existed a year before.
            Assert.Equal(0, report.Totals[4].Value);

            // The group headers and subtotals are marked, for the page, the PDF and the phone.
            var headings = Enumerable.Range(0, report.Rows.Count)
                .Where(i => report.StyleOf(i) == ReportRowStyle.Heading)
                .Select(i => report.Rows[i][0].Text)
                .ToList();

            Assert.Equal(["Assets", "Current assets", "Non-current assets", "Liabilities", "Current liabilities", "Non-current liabilities"], headings);
            Assert.Equal(ReportRowStyle.Subtotal, report.StyleOf(report.Rows.FindIndex(r => r[0].Text == "Total assets")));
        }

        [Fact]
        public async Task It_matches_net_worth()
        {
            await using var me = await Person.SignUpAsync(database);
            await me.AccountAsync("Bank", Currency.USD, 900, opened: "2026-01-01");

            var day = new DateOnly(2026, 3, 15);
            var report = await Reports(me).BuildAsync(ReportService.All.Single(d => d.Key == "financial-position"), new DateRange(day, day));

            Assert.Equal((await me.NetWorth.StatementAsync(day)).NetWorth, report.Totals![3].Value);
        }
    }
}
