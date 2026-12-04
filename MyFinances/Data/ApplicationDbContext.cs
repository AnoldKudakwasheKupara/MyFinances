using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MyFinances.Entities;

namespace MyFinances.Data
{
    public class ApplicationDbContext
        : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>,
          IDataProtectionKeyContext
    {
        private readonly CurrentUser _currentUser;

        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options,
            CurrentUser currentUser)
            : base(options)
        {
            _currentUser = currentUser;
        }

        /// <summary>
        /// Read by the query filters each time a query runs, so every
        /// owned table only ever shows the signed-in person's rows.
        /// </summary>
        public int? CurrentUserId => _currentUser.UserId;

        public DbSet<UserSettings> UserSettings => Set<UserSettings>();
        public DbSet<Account> Accounts => Set<Account>();
        public DbSet<Category> Categories => Set<Category>();
        public DbSet<Counterparty> Counterparties => Set<Counterparty>();
        public DbSet<HouseholdMember> HouseholdMembers => Set<HouseholdMember>();
        public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
        public DbSet<Transaction> Transactions => Set<Transaction>();
        public DbSet<Budget> Budgets => Set<Budget>();
        public DbSet<Plan> Plans => Set<Plan>();
        public DbSet<PlanIncome> PlanIncomes => Set<PlanIncome>();
        public DbSet<PlanLine> PlanLines => Set<PlanLine>();
        public DbSet<PlanAdjustment> PlanAdjustments => Set<PlanAdjustment>();
        public DbSet<Arrangement> Arrangements => Set<Arrangement>();
        public DbSet<SavingsGoal> SavingsGoals => Set<SavingsGoal>();
        public DbSet<GoalContribution> GoalContributions => Set<GoalContribution>();
        public DbSet<GoalTargetChange> GoalTargetChanges => Set<GoalTargetChange>();
        public DbSet<IncomeAllocation> IncomeAllocations => Set<IncomeAllocation>();
        public DbSet<Drawdown> Drawdowns => Set<Drawdown>();
        public DbSet<Debt> Debts => Set<Debt>();
        public DbSet<DebtPayment> DebtPayments => Set<DebtPayment>();
        public DbSet<Bill> Bills => Set<Bill>();
        public DbSet<BillPayment> BillPayments => Set<BillPayment>();
        public DbSet<Holding> Holdings => Set<Holding>();
        public DbSet<HoldingValuation> HoldingValuations => Set<HoldingValuation>();
        public DbSet<Project> Projects => Set<Project>();
        public DbSet<ProjectItem> ProjectItems => Set<ProjectItem>();
        public DbSet<WatchSetting> WatchSettings => Set<WatchSetting>();
        public DbSet<Review> Reviews => Set<Review>();
        public DbSet<Tip> Tips => Set<Tip>();
        public DbSet<RecurringEntry> RecurringEntries => Set<RecurringEntry>();
        public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
        public DbSet<ImportRow> ImportRows => Set<ImportRow>();
        public DbSet<MatchRule> MatchRules => Set<MatchRule>();
        public DbSet<TransactionChange> TransactionChanges => Set<TransactionChange>();
        public DbSet<ApiRequest> ApiRequests => Set<ApiRequest>();
        public DbSet<HouseholdShare> HouseholdShares => Set<HouseholdShare>();

        /// <summary>
        /// The keys that sign cookies and antiforgery tokens. Kept in the
        /// database so a restart or redeploy does not sign everyone out.
        /// </summary>
        public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

        protected override void ConfigureConventions(
            ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
            configurationBuilder.Properties<Currency>().HaveConversion<string>().HaveMaxLength(3);
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<ApplicationUser>(e =>
            {
                e.Property(u => u.FullName).HasMaxLength(100);
            });

            builder.Entity<UserSettings>(e =>
            {
                e.HasKey(s => s.UserId);
                e.HasOne(s => s.User)
                    .WithOne()
                    .HasForeignKey<UserSettings>(s => s.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.Property(s => s.DateFormat).HasMaxLength(20);
                e.Property(s => s.DefaultDashboardPeriod).HasConversion<string>().HasMaxLength(20);
                e.Property(s => s.Theme).HasConversion<string>().HasMaxLength(10);
            });

            builder.Entity<Account>(e =>
            {
                e.Property(a => a.Name).HasMaxLength(80);
                e.Property(a => a.Description).HasMaxLength(500);
                e.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
                e.HasOne(a => a.User)
                    .WithMany()
                    .HasForeignKey(a => a.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(a => new { a.UserId, a.Name });
                e.HasIndex(a => new { a.UserId, a.ClientId }).IsUnique();
            });

            builder.Entity<Category>(e =>
            {
                e.Property(c => c.Name).HasMaxLength(60);
                e.Property(c => c.Icon).HasMaxLength(40);
                e.Property(c => c.Kind).HasConversion<string>().HasMaxLength(10);
                e.Property(c => c.Group).HasConversion<string>().HasMaxLength(20);
                e.HasIndex(c => new { c.UserId, c.Kind, c.Name }).IsUnique();
                Owned(e);
            });

            builder.Entity<Counterparty>(e =>
            {
                e.Property(c => c.Name).HasMaxLength(100);
                e.Property(c => c.NormalizedName).HasMaxLength(100);
                e.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
                e.Property(c => c.Relationship).HasMaxLength(40);
                e.Property(c => c.Notes).HasMaxLength(1000);
                e.HasIndex(c => new { c.UserId, c.NormalizedName }).IsUnique();
                Owned(e);
            });

            builder.Entity<HouseholdMember>(e =>
            {
                e.Property(m => m.Name).HasMaxLength(100);
                e.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
                // One account holder per person, even if two saves race to add it.
                e.HasIndex(m => new { m.UserId, m.Role })
                    .IsUnique()
                    .HasFilter("\"Role\" = 'AccountHolder'");
                Owned(e);
            });

            builder.Entity<ExchangeRate>(e =>
            {
                e.Property(r => r.Rate).HasPrecision(18, 8);
                e.HasIndex(r => new { r.UserId, r.FromCurrency, r.ToCurrency, r.EffectiveDate }).IsUnique();
                Owned(e);
            });

            builder.Entity<Transaction>(e =>
            {
                e.Property(t => t.Description).HasMaxLength(200);
                e.Property(t => t.Notes).HasMaxLength(1000);
                e.Property(t => t.Type).HasConversion<string>().HasMaxLength(10);
                e.Property(t => t.Intent).HasConversion<string>().HasMaxLength(10);
                e.Property(t => t.TransferRate).HasPrecision(18, 8);
                e.Property(t => t.ReportingRate).HasPrecision(18, 8);
                e.Property(t => t.ReceiptPath).HasMaxLength(100);
                e.Property(t => t.ReceiptFileName).HasMaxLength(255);
                e.Property(t => t.ReceiptContentType).HasMaxLength(100);

                // History must never lose its account or category; the
                // services refuse to delete one that is in use.
                e.HasOne(t => t.Account)
                    .WithMany()
                    .HasForeignKey(t => t.AccountId)
                    .OnDelete(DeleteBehavior.NoAction);
                e.HasOne(t => t.ToAccount)
                    .WithMany()
                    .HasForeignKey(t => t.ToAccountId)
                    .OnDelete(DeleteBehavior.NoAction);
                e.HasOne(t => t.Category)
                    .WithMany()
                    .HasForeignKey(t => t.CategoryId)
                    .OnDelete(DeleteBehavior.NoAction);

                // A payer or payee is removed only when nothing uses it
                // (merging moves its entries first); should one go,
                // the entries keep their money and lose only the name.
                e.HasOne(t => t.Party)
                    .WithMany()
                    .HasForeignKey(t => t.CounterpartyId)
                    .OnDelete(DeleteBehavior.SetNull);

                // A member is removed only when nothing uses it; should
                // one go, the entries keep their money and become "not recorded".
                e.HasOne(t => t.Spender)
                    .WithMany()
                    .HasForeignKey(t => t.SpenderId)
                    .OnDelete(DeleteBehavior.SetNull);

                // Deleting a project keeps its entries and their money; they lose only the tag.
                e.HasOne(t => t.Project)
                    .WithMany()
                    .HasForeignKey(t => t.ProjectId)
                    .OnDelete(DeleteBehavior.SetNull);

                // Rows another module wrote go when that record goes. The
                // owning service removes them itself; SQL Server allows
                // only one cascade path to a table, so the database does
                // not.
                e.HasOne(t => t.BillPayment)
                    .WithMany(p => p.Transactions)
                    .HasForeignKey(t => t.BillPaymentId)
                    .OnDelete(DeleteBehavior.ClientCascade);
                e.HasOne(t => t.Debt)
                    .WithMany(d => d.Transactions)
                    .HasForeignKey(t => t.DebtId)
                    .OnDelete(DeleteBehavior.ClientCascade);
                e.HasOne(t => t.DebtPayment)
                    .WithMany(p => p.Transactions)
                    .HasForeignKey(t => t.DebtPaymentId)
                    .OnDelete(DeleteBehavior.ClientCascade);
                e.HasOne(t => t.GoalContribution)
                    .WithMany(c => c.Transactions)
                    .HasForeignKey(t => t.GoalContributionId)
                    .OnDelete(DeleteBehavior.ClientCascade);

                // A confirmed regular entry: deleting the template keeps the entries.
                e.HasOne(t => t.RecurringEntry)
                    .WithMany()
                    .HasForeignKey(t => t.RecurringEntryId)
                    .OnDelete(DeleteBehavior.SetNull);
                // One ledger row per occurrence, however many taps arrive.
                e.HasIndex(t => new { t.RecurringEntryId, t.RecurringDate }).IsUnique();

                e.HasIndex(t => new { t.UserId, t.Date });
                e.HasIndex(t => new { t.UserId, t.AccountId });
                e.HasIndex(t => new { t.UserId, t.CategoryId });
                e.HasIndex(t => new { t.UserId, t.CounterpartyId });
                e.HasIndex(t => new { t.UserId, t.SpenderId });
                e.HasIndex(t => new { t.UserId, t.ProjectId });
                e.HasIndex(t => new { t.UserId, t.ClientId }).IsUnique();
                Owned(e, cascade: false);
            });

            builder.Entity<Budget>(e =>
            {
                e.Property(b => b.Name).HasMaxLength(80);
                e.Property(b => b.Notes).HasMaxLength(500);
                e.Property(b => b.Period).HasConversion<string>().HasMaxLength(10);
                e.HasOne(b => b.Category)
                    .WithMany()
                    .HasForeignKey(b => b.CategoryId)
                    .OnDelete(DeleteBehavior.NoAction);
                Owned(e);
            });

            builder.Entity<Plan>(e =>
            {
                e.Property(p => p.Name).HasMaxLength(80);
                e.Property(p => p.Notes).HasMaxLength(500);
                e.Property(p => p.PayDay).HasDefaultValue(1);
                // One version per start date: saving again from the same cycle changes that version.
                e.HasIndex(p => new { p.UserId, p.EffectiveFrom }).IsUnique();
                Owned(e);
            });

            builder.Entity<PlanIncome>(e =>
            {
                e.Property(i => i.Frequency).HasConversion<string>().HasMaxLength(12);
                e.Property(i => i.Kind).HasConversion<string>().HasMaxLength(12);
                e.HasOne(i => i.Plan)
                    .WithMany(p => p.Incomes)
                    .HasForeignKey(i => i.PlanId)
                    .OnDelete(DeleteBehavior.Cascade);
                // A payer named by a plan is kept: it can be merged, not deleted.
                e.HasOne(i => i.Source)
                    .WithMany()
                    .HasForeignKey(i => i.CounterpartyId)
                    .OnDelete(DeleteBehavior.NoAction);
                Owned(e);
            });

            builder.Entity<PlanLine>(e =>
            {
                e.Property(l => l.Name).HasMaxLength(80);
                e.Property(l => l.Notes).HasMaxLength(500);
                e.Property(l => l.Group).HasConversion<string>().HasMaxLength(20);
                e.Property(l => l.Mode).HasConversion<string>().HasMaxLength(20);
                e.Property(l => l.Behaviour).HasConversion<string>().HasMaxLength(10);
                e.Property(l => l.Visibility).HasConversion<string>().HasMaxLength(10);
                e.HasOne(l => l.Plan)
                    .WithMany(p => p.Lines)
                    .HasForeignKey(l => l.PlanId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne(l => l.Category)
                    .WithMany()
                    .HasForeignKey(l => l.CategoryId)
                    .OnDelete(DeleteBehavior.NoAction);
                e.HasOne(l => l.Member)
                    .WithMany()
                    .HasForeignKey(l => l.MemberId)
                    .OnDelete(DeleteBehavior.NoAction);
                e.HasOne(l => l.PlanIncome)
                    .WithMany()
                    .HasForeignKey(l => l.PlanIncomeId)
                    .OnDelete(DeleteBehavior.NoAction);
                // Sub-lines go with their parent line.
                e.HasOne(l => l.Parent)
                    .WithMany()
                    .HasForeignKey(l => l.ParentId)
                    .OnDelete(DeleteBehavior.Cascade);
                // A payee named by a sub-line is kept: it can be merged, not deleted.
                e.HasOne(l => l.Counterparty)
                    .WithMany()
                    .HasForeignKey(l => l.CounterpartyId)
                    .OnDelete(DeleteBehavior.NoAction);
                Owned(e);
            });

            builder.Entity<PlanAdjustment>(e =>
            {
                e.Property(a => a.Notes).HasMaxLength(500);
                e.HasOne(a => a.Plan)
                    .WithMany()
                    .HasForeignKey(a => a.PlanId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne<PlanLine>()
                    .WithMany()
                    .HasForeignKey(a => a.FromLineId)
                    .OnDelete(DeleteBehavior.SetNull);
                e.HasOne<PlanLine>()
                    .WithMany()
                    .HasForeignKey(a => a.ToLineId)
                    .OnDelete(DeleteBehavior.SetNull);
                e.HasIndex(a => new { a.UserId, a.CycleStart });
                Owned(e);
            });

            builder.Entity<Arrangement>(e =>
            {
                e.Property(a => a.Note).HasMaxLength(200);
                e.Property(a => a.Frequency).HasConversion<string>().HasMaxLength(20);
                e.HasOne(a => a.Counterparty)
                    .WithMany()
                    .HasForeignKey(a => a.CounterpartyId)
                    .OnDelete(DeleteBehavior.Cascade);
                // One arrangement per payee.
                e.HasIndex(a => new { a.UserId, a.CounterpartyId }).IsUnique();
                Owned(e);
            });

            builder.Entity<SavingsGoal>(e =>
            {
                e.Property(g => g.Name).HasMaxLength(80);
                e.Property(g => g.Description).HasMaxLength(500);
                e.Property(g => g.Icon).HasMaxLength(40);
                e.Property(g => g.Status).HasConversion<string>().HasMaxLength(10);
                e.Property(g => g.Kind).HasConversion<string>().HasMaxLength(12);
                e.Property(g => g.Visibility).HasConversion<string>().HasMaxLength(10);
                e.HasOne(g => g.Account)
                    .WithMany()
                    .HasForeignKey(g => g.AccountId)
                    .OnDelete(DeleteBehavior.NoAction);
                Owned(e);
            });

            builder.Entity<GoalContribution>(e =>
            {
                e.Property(c => c.Notes).HasMaxLength(500);
                e.HasOne(c => c.Goal)
                    .WithMany(g => g.Contributions)
                    .HasForeignKey(c => c.GoalId)
                    .OnDelete(DeleteBehavior.Cascade);
                // A confirmed payday transfer: undoing the payment takes the contribution with it.
                e.HasOne(c => c.BillPayment)
                    .WithMany()
                    .HasForeignKey(c => c.BillPaymentId)
                    .OnDelete(DeleteBehavior.Cascade);
                Owned(e);
            });

            builder.Entity<GoalTargetChange>(e =>
            {
                e.HasOne(c => c.Goal)
                    .WithMany(g => g.TargetChanges)
                    .HasForeignKey(c => c.GoalId)
                    .OnDelete(DeleteBehavior.Cascade);
                Owned(e);
            });

            builder.Entity<IncomeAllocation>(e =>
            {
                // Removing the contribution (from the goal page) removes the allocation too.
                e.HasOne(a => a.GoalContribution)
                    .WithMany()
                    .HasForeignKey(a => a.GoalContributionId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(a => new { a.UserId, a.CycleStart });
                Owned(e);
            });

            builder.Entity<Drawdown>(e =>
            {
                e.Property(d => d.Source).HasConversion<string>().HasMaxLength(10);
                e.Property(d => d.LineKey).HasMaxLength(120);
                e.Property(d => d.LineName).HasMaxLength(120);
                e.Property(d => d.FromLine).HasMaxLength(120);
                e.Property(d => d.Reason).HasMaxLength(200);
                // Deleting the entry takes its covers with it (the ledger clears the goal withdrawal first).
                e.HasOne(d => d.Transaction)
                    .WithMany()
                    .HasForeignKey(d => d.TransactionId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne(d => d.Goal)
                    .WithMany()
                    .HasForeignKey(d => d.GoalId)
                    .OnDelete(DeleteBehavior.Cascade);
                // Removing the withdrawal from the goal's page removes the drawdown with it.
                e.HasOne(d => d.GoalContribution)
                    .WithMany()
                    .HasForeignKey(d => d.GoalContributionId)
                    .OnDelete(DeleteBehavior.Cascade);
                // Removing the put-back makes it a drawdown to repay again.
                e.HasOne(d => d.RepaidContribution)
                    .WithMany()
                    .HasForeignKey(d => d.RepaidContributionId)
                    .OnDelete(DeleteBehavior.SetNull);
                // Saving the plan again remakes its moves; the drawdown keeps the line's name.
                e.HasOne(d => d.Adjustment)
                    .WithMany()
                    .HasForeignKey(d => d.AdjustmentId)
                    .OnDelete(DeleteBehavior.SetNull);
                e.HasIndex(d => new { d.UserId, d.CycleStart });
                Owned(e);
            });

            builder.Entity<Debt>(e =>
            {
                e.Property(d => d.Description).HasMaxLength(200);
                e.Property(d => d.Counterparty).HasMaxLength(100);
                e.Property(d => d.Notes).HasMaxLength(1000);
                e.Property(d => d.InterestRate).HasPrecision(7, 4);
                e.Property(d => d.Direction).HasConversion<string>().HasMaxLength(10);
                e.Property(d => d.Type).HasConversion<string>().HasMaxLength(20);
                e.Property(d => d.Status).HasConversion<string>().HasMaxLength(12);
                e.Property(d => d.RepaymentFrequency).HasConversion<string>().HasMaxLength(10);
                e.HasOne(d => d.Party)
                    .WithMany()
                    .HasForeignKey(d => d.CounterpartyId)
                    .OnDelete(DeleteBehavior.SetNull);
                Owned(e);
            });

            builder.Entity<DebtPayment>(e =>
            {
                e.Property(p => p.Notes).HasMaxLength(500);
                e.HasOne(p => p.Debt)
                    .WithMany(d => d.Payments)
                    .HasForeignKey(p => p.DebtId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne(p => p.Account)
                    .WithMany()
                    .HasForeignKey(p => p.AccountId)
                    .OnDelete(DeleteBehavior.NoAction);
                Owned(e);
            });

            builder.Entity<Bill>(e =>
            {
                e.Property(b => b.Name).HasMaxLength(80);
                e.Property(b => b.Notes).HasMaxLength(500);
                e.Property(b => b.Type).HasConversion<string>().HasMaxLength(20);
                e.Property(b => b.Frequency).HasConversion<string>().HasMaxLength(10);
                e.HasOne(b => b.Category)
                    .WithMany()
                    .HasForeignKey(b => b.CategoryId)
                    .OnDelete(DeleteBehavior.NoAction);
                e.HasOne(b => b.Account)
                    .WithMany()
                    .HasForeignKey(b => b.AccountId)
                    .OnDelete(DeleteBehavior.NoAction);
                // A payday saving transfer goes with its goal.
                e.HasOne(b => b.Goal)
                    .WithMany()
                    .HasForeignKey(b => b.GoalId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(b => new { b.UserId, b.NextDueDate });
                Owned(e);
            });

            builder.Entity<BillPayment>(e =>
            {
                e.Property(p => p.Notes).HasMaxLength(500);
                e.HasOne(p => p.Bill)
                    .WithMany(b => b.Payments)
                    .HasForeignKey(p => p.BillId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(p => new { p.BillId, p.DueDate }).IsUnique();
                Owned(e);
            });

            builder.Entity<Holding>(e =>
            {
                e.Property(h => h.Name).HasMaxLength(100);
                e.Property(h => h.Notes).HasMaxLength(1000);
                e.Property(h => h.Kind).HasConversion<string>().HasMaxLength(10);
                e.Property(h => h.Category).HasConversion<string>().HasMaxLength(20);
                Owned(e);
            });

            builder.Entity<HoldingValuation>(e =>
            {
                e.Property(v => v.Notes).HasMaxLength(500);
                e.HasOne(v => v.Holding)
                    .WithMany(h => h.Valuations)
                    .HasForeignKey(v => v.HoldingId)
                    .OnDelete(DeleteBehavior.Cascade);
                Owned(e);
            });

            builder.Entity<Project>(e =>
            {
                e.Property(p => p.Name).HasMaxLength(100);
                e.Property(p => p.Notes).HasMaxLength(1000);
                e.Property(p => p.Status).HasConversion<string>().HasMaxLength(10);
                e.Property(p => p.Kind).HasConversion<string>().HasMaxLength(10);

                // Deleting the asset keeps the project; it no longer adds to a cost.
                e.HasOne(p => p.Holding)
                    .WithMany()
                    .HasForeignKey(p => p.HoldingId)
                    .OnDelete(DeleteBehavior.SetNull);
                e.HasIndex(p => new { p.UserId, p.Status });
                Owned(e);
            });

            builder.Entity<ProjectItem>(e =>
            {
                e.Property(i => i.Description).HasMaxLength(200);
                e.HasOne(i => i.Project)
                    .WithMany(p => p.Items)
                    .HasForeignKey(i => i.ProjectId)
                    .OnDelete(DeleteBehavior.Cascade);
                Owned(e);
            });

            builder.Entity<WatchSetting>(e =>
            {
                e.Property(w => w.Rule).HasMaxLength(40);
                e.HasIndex(w => new { w.UserId, w.Rule }).IsUnique();
                Owned(e);
            });

            builder.Entity<Review>(e =>
            {
                e.Property(r => r.Decisions).HasMaxLength(2000);
                e.HasIndex(r => new { r.UserId, r.CycleStart }).IsUnique();
                Owned(e);
            });

            builder.Entity<Tip>(e =>
            {
                e.Property(t => t.Kind).HasMaxLength(40);
                e.HasIndex(t => new { t.UserId, t.Kind }).IsUnique();
                Owned(e);
            });

            builder.Entity<RecurringEntry>(e =>
            {
                e.Property(r => r.Name).HasMaxLength(100);
                e.Property(r => r.Notes).HasMaxLength(500);
                e.Property(r => r.Type).HasConversion<string>().HasMaxLength(10);
                e.Property(r => r.Frequency).HasConversion<string>().HasMaxLength(12);
                e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(r => r.ToAccount).WithMany().HasForeignKey(r => r.ToAccountId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.SetNull);
                e.HasOne(r => r.Party).WithMany().HasForeignKey(r => r.CounterpartyId).OnDelete(DeleteBehavior.SetNull);
                e.HasOne(r => r.Spender).WithMany().HasForeignKey(r => r.SpenderId).OnDelete(DeleteBehavior.SetNull);
                e.HasOne(r => r.Project).WithMany().HasForeignKey(r => r.ProjectId).OnDelete(DeleteBehavior.SetNull);
                e.HasIndex(r => new { r.UserId, r.NextDate });
                Owned(e);
            });

            builder.Entity<ImportBatch>(e =>
            {
                e.Property(b => b.Source).HasMaxLength(200);
                e.Property(b => b.Kind).HasConversion<string>().HasMaxLength(12);
                e.Property(b => b.Mapping).HasMaxLength(1000);
                e.Property(b => b.Headers).HasMaxLength(4000);
                e.HasOne(b => b.Account).WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.SetNull);
                e.HasMany(b => b.Rows).WithOne(r => r.Batch!).HasForeignKey(r => r.BatchId).OnDelete(DeleteBehavior.Cascade);
                Owned(e);
            });

            builder.Entity<ImportRow>(e =>
            {
                e.Property(r => r.Raw).HasMaxLength(1000);
                e.Property(r => r.Description).HasMaxLength(200);
                e.Property(r => r.Problem).HasMaxLength(300);
                e.Property(r => r.Payer).HasMaxLength(100);
                e.Property(r => r.Type).HasConversion<string>().HasMaxLength(10);
                e.Property(r => r.Status).HasConversion<string>().HasMaxLength(10);
                e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.SetNull);
                e.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.SetNull);
                e.HasOne(r => r.Party).WithMany().HasForeignKey(r => r.CounterpartyId).OnDelete(DeleteBehavior.SetNull);
                e.HasIndex(r => new { r.BatchId, r.Line });
                Owned(e, cascade: false);
            });

            builder.Entity<MatchRule>(e =>
            {
                e.Property(r => r.Contains).HasMaxLength(100);
                e.HasOne(r => r.Party).WithMany().HasForeignKey(r => r.CounterpartyId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(r => new { r.UserId, r.Contains }).IsUnique();
                Owned(e);
            });

            builder.Entity<TransactionChange>(e =>
            {
                e.Property(c => c.ChangedBy).HasMaxLength(20);
                e.Property(c => c.Field).HasMaxLength(40);
                e.Property(c => c.OldValue).HasMaxLength(1000);
                e.Property(c => c.NewValue).HasMaxLength(1000);
                e.Property(c => c.OldRaw).HasMaxLength(1000);
                // The history goes with its entry.
                e.HasOne<Transaction>().WithMany().HasForeignKey(c => c.TransactionId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(c => new { c.TransactionId, c.ChangedAt });
                Owned(e, cascade: false);
            });

            builder.Entity<ApiRequest>(e =>
            {
                e.Property(r => r.Method).HasMaxLength(10);
                e.Property(r => r.Path).HasMaxLength(300);
                e.HasIndex(r => new { r.UserId, r.Key }).IsUnique();
                e.HasIndex(r => r.CreatedAt);
                Owned(e);
            });

            builder.Entity<HouseholdShare>(e =>
            {
                e.Property(s => s.InviteEmail).HasMaxLength(256);
                e.Property(s => s.TokenHash).HasMaxLength(64);
                e.Property(s => s.Status).HasConversion<string>().HasMaxLength(10);
                // The partner's account: closing it ends the share (see
                // UserSetupService.ClearLedgerAsync) and empties this link.
                e.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.PartnerUserId).OnDelete(DeleteBehavior.SetNull);
                e.HasOne(s => s.Member).WithMany().HasForeignKey(s => s.MemberId).OnDelete(DeleteBehavior.SetNull);
                e.HasIndex(s => s.TokenHash).IsUnique().HasFilter("\"TokenHash\" IS NOT NULL");
                e.HasIndex(s => new { s.PartnerUserId, s.Status });
                e.HasIndex(s => new { s.UserId, s.Status });
                // The owner's rows only, like every other table. The partner's
                // side reads it through SharedHouseholdService alone.
                Owned(e);
            });

            builder.Entity<UserSettings>()
                .HasQueryFilter(s => s.UserId == CurrentUserId);
            builder.Entity<Account>()
                .HasQueryFilter(a => a.UserId == CurrentUserId);
        }

        /// <summary>
        /// Ties a table to its owner and hides everybody else's rows.
        /// Every table goes with its owner, child tables (payments,
        /// contributions, valuations) too: PostgreSQL checks a
        /// non-cascading link to the owner before the parent's cascade
        /// has removed the child, so closing an account would fail. The
        /// ledger alone does not cascade; closing an account clears it first.
        /// </summary>
        private void Owned<T>(
            Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e,
            bool cascade = true)
            where T : class, IUserOwned
        {
            e.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(cascade ? DeleteBehavior.Cascade : DeleteBehavior.NoAction);

            e.HasQueryFilter(x => x.UserId == CurrentUserId);
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            StampAndGuard();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            StampAndGuard();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        /// <summary>
        /// Fills in the owner of new rows and refuses to write a row for
        /// anyone but the current user, so a bug elsewhere cannot put
        /// one person's money in another's books.
        /// </summary>
        private void StampAndGuard()
        {
            var now = DateTime.UtcNow;

            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                    continue;

                if (entry.Entity is IUserOwned owned)
                {
                    var userId = CurrentUserId ?? throw new InvalidOperationException(
                        "Financial records can only be changed for a signed-in user.");

                    if (entry.State == EntityState.Added && owned.UserId == 0)
                        owned.UserId = userId;

                    if (owned.UserId != userId)
                    {
                        throw new InvalidOperationException(
                            "A record belonging to another user cannot be changed.");
                    }
                }

                if (entry.State == EntityState.Deleted)
                    continue;

                var created = entry.Metadata.FindProperty("CreatedAt");
                var updated = entry.Metadata.FindProperty("UpdatedAt");

                if (entry.State == EntityState.Added && created != null)
                {
                    entry.Property("CreatedAt").CurrentValue = now;
                }

                if (updated != null)
                    entry.Property("UpdatedAt").CurrentValue = now;
            }
        }
    }
}
