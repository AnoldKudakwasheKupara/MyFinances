# MyFinances — architecture and plan

MyFinances is a personal finance web application: accounts, income,
expenses, transfers, budgets, savings goals, debts, bills, assets and
reports, in one place.

It follows the approach of My Intellego (the `HrPortal` repository):
one ASP.NET Core MVC project on .NET 10, ASP.NET Identity, EF Core,
PostgreSQL, a Docker image hosted on Render from a `render.yaml`
blueprint, user secrets for local configuration, and migrations applied
on startup. Both run on free plans that need no card: the web service
on Render and the database on Neon.

## Deviations from the original brief

| Brief | MyFinances | Why |
| --- | --- | --- |
| Microsoft SQL Server | PostgreSQL 16+ (Npgsql) | Same database setup as HrPortal, and the free host that works from Zimbabwe (Neon) offers PostgreSQL; a hosted SQL Server needs a card. EF Core keeps the code provider-neutral. |
| Excel export | CSV (opens in Excel) and PDF | CSV covers spreadsheets without another dependency; PDF uses QuestPDF as HrPortal does. |
| Email reminders | In-app reminders; email digest behind `Email:Enabled` | Email is off until a mail account is configured, as in HrPortal. |

## Solution layout

```
MyFinances.slnx
Dockerfile, render.yaml           Render blueprint (web service; the database is on Neon)
docs/                             this document
MyFinances/                       the web application
  Controllers/                    thin MVC controllers
  Data/                           ApplicationDbContext, ApplicationUser, seeding
  Entities/                       EF Core entities and enums
  Migrations/
  Security/                       sign-in limits, ownership guard
  Services/                       all financial logic (ledger, balances, reports …)
  ViewModels/                     form and screen models
  Views/, Areas/Identity/         Razor views, restyled Identity pages
  wwwroot/                        css, js, vendored libraries (Bootstrap, Bootstrap Icons, Chart.js, jQuery Validation)
MyFinances.Tests/                 xUnit integration tests against a throwaway PostgreSQL database
```

Controllers never calculate money. They call services
(`LedgerService`, `BalanceService`, `CurrencyService`,
`BudgetService`, `GoalService`, `DebtService`, `BillService`,
`NetWorthService`, `DashboardService`, `ReportService`) which own the
rules below and are covered by tests.

## Ownership and isolation

Every financial row carries `UserId`. Two independent guards keep users apart:

1. **Global query filters.** `ApplicationDbContext` knows the signed-in
   user's id and filters every owned entity by it, so a forgotten `Where`
   cannot leak another user's data. Background work and seeding opt out
   explicitly with `IgnoreQueryFilters()`.
2. **Write guard.** `SaveChanges` refuses to insert or update an owned
   row whose `UserId` is not the signed-in user's.

Receipts are served only through a controller that loads the
transaction through the filtered context first.

### Household sharing

Household sharing (migration `HouseholdSharing`) is the one place where
one person reads another person's rows. It is built so that the two
guards above stay exactly as they are:

- **The filters are never weakened.** No global filter knows about
  shares. Everything the partner sees comes from one service,
  `SharedHouseholdService`, the only code that calls
  `IgnoreQueryFilters()` on another person's data. Every query it makes
  carries an explicit `UserId == ownerId` and, for lines and goals,
  `Visibility == Shared`.
- **Reached only through an active share.** The owner's id is taken from
  a `HouseholdShares` row with `Status == Active` and
  `PartnerUserId == ` the signed-in user, looked up on each request. Any
  other share id, an ended share, or an owner's own share returns 404
  (the same answer as a share that does not exist), so ids reveal
  nothing. The partner has no other way in: every owner endpoint still
  goes through the filtered context and returns 404 to the partner (a
  test walks the API and checks).
- **Read-only.** The shared view is built in memory from the owner's
  rows and returned as `SharedHouseholdResponse`; there is no write
  path. The partner's own two writes (accept and leave) change only the
  share row, with `ExecuteUpdateAsync` conditioned on the token or on
  `PartnerUserId`, because the write guard would rightly refuse a
  tracked save of a row the owner owns.
- **Invites.** A 32-byte random token (base64url) is sent in the link;
  only its SHA-256 hash is stored. It works once (the accept clears the
  hash in the same conditional update), for 7 days, and only for an
  account whose email matches the invited address. The accept page sends
  `Referrer-Policy: no-referrer`. When email is off, the link is shown
  to the owner once and never stored.
- **What is shared.** Lines and goals are private by default
  (`Visibility`), shared one by one on Settings › Sharing, and carried
  over when the plan is saved again. The partner sees the running
  cycle's shared lines (planned, spent, left, status and where the money
  went), shared goals with their progress, spending per member on the
  shared lines, allowance limits, and habit limits only when
  `ShareHabitLimits` is on. A member line can be shared as a private
  allowance: one total, never what it went on. Accounts, entries,
  notes, income, saving, the verdict, payers and debts are never shared.
- **Open on both sides.** Both pages say in plain words what is shared
  and that the other person can see it. There is no hidden mode.
- **Ending.** The owner revokes, the partner leaves; either is
  immediate. Closing the owner's account deletes the shares (cascade);
  closing the partner's account marks theirs Left first. The data
  download lists the shares (no token) and the households shared with
  you.

Insights (`InsightsService`) are computed on the server from the same
flows as the reports, over whole plan cycles (or calendar months) only,
so their totals reconcile with the ledger.

## Database schema

Money is `numeric(18,2)`; exchange rates are `numeric(18,8)`. Audit
timestamps (`CreatedAt`, `UpdatedAt`) are UTC. Dates the user picks
(transaction date, due date) are stored as dates without a time.
Enums are stored as text so the database stays readable.

| Table | Key columns | Notes |
| --- | --- | --- |
| Microsoft SQL Server | PostgreSQL 16+ (Npgsql) | Same database setup as HrPortal, and the free host that works from Zimbabwe (Neon) offers PostgreSQL; a hosted SQL Server needs a card. EF Core keeps the code provider-neutral. |
| `AspNetUsers` | `FullName` | Identity, `int` keys |
| `UserSettings` | `UserId` (PK/FK), `ReportingCurrency`, `DateFormat`, `FinancialYearStartMonth`, `DefaultDashboardPeriod`, `BudgetWarningPercent`, `BudgetLimitPercent`, `Theme`, `BillReminderDays`, `EmailReminders`, `LedgerStartDate` (set on the starting position page; empty = from the first entry), `TipsEnabled` (default on), `ShareHabitLimits` (default off; household sharing shows habit limits only when on) | one row per user |
| `Accounts` | `Name`, `Type`, `Currency`, `OpeningBalance`, `OpeningDate`, `Description`, `IsArchived` | balance is never stored |
| `Categories` | `Name`, `Kind` (Income/Expense), `Icon`, `IsActive`, `Group` (expense only; empty = guessed from the name), `IsHabit`, `MonthlyLimit` (expense only; reporting currency), `LimitSetAt` (when the limit last changed, for the shared view) | defaults seeded per user at sign-up; unique (`UserId`, `Kind`, `Name`) |
| `ExchangeRates` | `FromCurrency`, `ToCurrency`, `Rate`, `EffectiveDate` | entered by hand; unique per pair and day |
| `Transactions` | `Date`, `Type`, `Description`, `Amount`, `Currency`, `AccountId`, `ToAccountId`, `ToAmount`, `TransferRate`, `CategoryId`, `Notes`, receipt columns, `ReportingCurrency`, `ReportingRate`, `ReportingAmount`, `ReportingRateDate`, `CounterpartyId`, `SpenderId` (expenses only), `OutsideArrangement` (expenses to someone with a standing arrangement; empty = worked out), `Intent` (expenses only: Planned/Unplanned/Impulse; empty = not tagged), `Source`, `CreatedAt`, `UpdatedAt` | the ledger |
| `Counterparties` | `Name`, `NormalizedName`, `Kind` (Person/Employer/Organisation/Merchant), `Relationship`, `Notes`, `IsActive`, `RemindOn` (People › reminder to ask for repayment), `GiftAskAfter` ("Was this a gift or a loan?" waits until this day after a Gift answer) | payers and payees; unique (`UserId`, `NormalizedName`) — spacing and case ignored |
| `HouseholdMembers` | `Name`, `Role` (AccountHolder/Partner/Child/Other), `IsActive`, `CreatedAt`, `UpdatedAt` | who spent it; one account holder per user (unique filtered index), made on sign-up, on first use, or by the migration for existing users |
| `Budgets` | `Name`, `CategoryId`, `Period`, `Amount`, `Currency`, `StartDate`, `EndDate` | kept as "Budget history"; the plan replaces them |
| `Plans` | `Name`, `EffectiveFrom`, `PayDay` (1–28, default 1), `Currency`, `Notes`, `CreatedAt`, `UpdatedAt` | one row per version; unique (`UserId`, `EffectiveFrom`); a version runs until the next one starts |
| `PlanIncomes` | `PlanId`, `CounterpartyId` (the payer), `ExpectedAmount`, `Currency`, `Frequency` (Weekly/Fortnightly/Monthly/Quarterly/Yearly/Irregular), `Kind` (Job/Business/Casual/Allowance/Support/Benefit/Investment/Other, default Other; the `StartingPositionAndCovers` migration made incomes from an employer Job), `LowestUsualAmount` (optional), `IsGuaranteed`, `SortOrder` | cascades from the plan; a payer used here cannot be deleted, and a merge moves it |
| `PlanLines` | `PlanId`, `ParentId` (a sub-line's line; one level deep), `CounterpartyId` (sub-lines only), `Name`, `CategoryId` or `Group`, `MemberId`, `Mode` (Fixed/PercentOfIncome), `Value`, `PlanIncomeId` (the income a percent is of; empty = all income counted on), `Behaviour` (Fixed/Variable/Lumpy), `Rollover`, `Ceiling`, `Notes`, `SortOrder`, `Visibility` (Private/Shared, default Private), `IsPrivateAllowance` (a shared member line shown as one total) | cascades from the plan, sub-lines from their line; a category, member or payee used here cannot be deleted |
| `PlanAdjustments` | `PlanId`, `CycleStart`, `FromLineId`, `ToLineId`, `Amount`, `Notes`, `CreatedAt` | a move of money between lines for one cycle; an empty line is saving. The plan itself never changes |
| `Arrangements` | `CounterpartyId`, `Amount`, `Currency`, `Frequency` (Monthly/PerTerm/Yearly/CaseByCase), `Note`, `CreatedAt`, `UpdatedAt` | a standing arrangement with a payee; unique (`UserId`, `CounterpartyId`), cascades from the payee; a merge moves it |
| `SavingsGoals` | `Name`, `Description`, `TargetAmount`, `Currency`, `TargetDate`, `AccountId`, `Status`, `Order` (planned saving reaches goals in this order), `Kind` (Standard/Emergency/SinkingFund), `DueDate` (sinking funds), `CoverMonths` (emergency fund, 1–24, default 3), `ReviewedOn` (sinking funds' yearly check), `Visibility` (Private/Shared, default Private) | one emergency fund per person; the `SavingsAndGoalTimelines` migration made the first goal named like an emergency fund one, put it first, and numbered the rest in the order the goals page showed them |
| `GoalContributions` | `GoalId`, `Date`, `Amount` (negative = withdrawal), `TransactionId`, `BillPaymentId` (a confirmed payday transfer), `IsOpening` (the "already saved" amount from the starting position; at most one per goal) | cascades from the goal and from the bill payment |
| `Drawdowns` | `TransactionId` (the expense), `Source` (Line/Goal/NextCycle), `CycleStart`, `LineKey`, `LineName`, `Amount`, `Currency` (the plan's), `GoalId` and `GoalContributionId` (the withdrawal), `AdjustmentId` (a line move), `FromLine`, `NextCycleStart` (a borrow), `Reason`, `RepaidOn`, `RepaidContributionId`, `CreatedAt` | what covered an overspend; index (`UserId`, `CycleStart`); cascades from the transaction, the goal and the withdrawal |
| `GoalTargetChanges` | `GoalId`, `ChangedOn`, `OldTarget`, `NewTarget`, `OldDate`, `NewDate`, `CreatedAt` | a goal re-targeted keeps its history; cascades from the goal |
| `IncomeAllocations` | `CycleStart`, `Amount`, `Currency` (the plan's), `GoalContributionId` (empty = left as buffer), `CreatedAt` | extra income given a home; index (`UserId`, `CycleStart`); cascades from the contribution |
| `Debts` | `Direction` (IOwe/OwedToMe), `Description`, `Counterparty`, `CounterpartyId`, `Type`, `OriginalAmount`, `Currency`, `StartDate`, `DueDate`, `InterestRate`, `RepaymentFrequency`, `RepaymentAmount`, `Notes`, `Status`, `FromExpenseCategoryId` (a loan made from an expense: the expense's category, so deleting the debt gives the expense back) | outstanding balance is calculated |
| `DebtPayments` | `DebtId`, `Date`, `Principal`, `Interest`, `AccountId`, `Notes` | ledger rows point back to it |
| `Bills` | `Name`, `Type`, `Amount`, `Currency`, `CategoryId` (empty for a payday saving transfer), `GoalId` (a payday saving transfer's goal), `AccountId`, `Frequency`, `NextDueDate`, `ReminderDays`, `IsActive`, `Notes` | a goal's payday transfer cascades from the goal |
| `BillPayments` | `BillId`, `DueDate`, `PaidDate`, `Amount`, `TransactionId` | unique (`BillId`, `DueDate`) — an occurrence can be paid once |
| `Assets` | `Kind` (Asset/Liability), `Name`, `Category`, `Currency`, `AcquiredOn`, `Notes` | |
| `AssetValuations` | `AssetId`, `Date`, `Value` | current value = latest valuation |
| `Projects` | `Name`, `Budget`, `Currency`, `Status` (Planning/Active/Paused/Done), `Kind` (Personal/Business), `HoldingId` (the asset it builds; set null if the holding goes), `Notes`, `CreatedAt`, `UpdatedAt` | name unique per user (case ignored, checked by the service); index (`UserId`, `Status`) |
| `ProjectItems` | `ProjectId`, `Description`, `PlannedAmount` (the whole quantity, project currency), `Quantity`, `QuantityOnHand`, `Done` (empty = bought when on hand ≥ quantity) | cascades from the project |
| `WatchSettings` | `Rule` (a key from `Contracts.Watch.Rules`), `IsMuted`, `Threshold` (empty = the rule's default) | unique (`UserId`, `Rule`); a rule with no row is on at its default |
| `Reviews` | `CycleStart`, `CycleEnd`, `DoneAt`, `Decisions` ("lineId:Raise;lineId:Hold"), `AppliedFrom` (the cycle the decisions changed the plan from) | unique (`UserId`, `CycleStart`) |
| `Tips` | `Kind` (a key from `Contracts.Tips.Kinds`), `ShownAt`, `SnoozedUntil`, `IsMuted` | unique (`UserId`, `Kind`) |
| `RecurringEntries` | `Name`, `Type` (Expense/Income/Transfer), `Amount`, `Currency` (the account's), `AccountId`, `ToAccountId`, `CategoryId`, `CounterpartyId`, `SpenderId`, `ProjectId`, `Frequency`, `Every` (2 with weekly = fortnightly), `NextDate` (the next occurrence waiting), `EndDate`, `IsActive`, `Notes` | a regular entry: each occurrence waits to be confirmed, changed or skipped and is never posted on its own; the ledger row it makes carries `Transactions.RecurringEntryId` and `RecurringDate`, unique together (`SET NULL` when the entry is deleted) |
| `ImportBatches` | `Source` (file name and sheet, or "Pasted statement"), `Kind` (Transactions/Balances/Pasted), `AccountId`, `Headers` and `Mapping` (JSON), `CreatedAt` | one import, a review queue |
| `ImportRows` | `BatchId`, `Line`, `Raw`, `Date`, `Description`, `Amount` (positive), `Type`, `Currency`, `AccountId`, `CategoryId`, `CounterpartyId`, `Payer`, `Balance`, `Status` (Waiting/Posted/Skipped), `Problem`, `DuplicateOfId`, `RuleId`, `TransactionId` | nothing is posted until reviewed; a likely duplicate is flagged, not blocked; cascades from its import and is removed before the ledger on closing |
| `MatchRules` | `Contains` (normalised words), `CounterpartyId`, `CategoryId`, `Learned`, `Used` | unique (`UserId`, `Contains`); the longest match wins |
| `TransactionChanges` | `TransactionId`, `Batch` (one save), `ChangedAt`, `ChangedBy` (website/phone/import/undo/recurring), `Field`, `OldValue`, `NewValue` (as shown), `OldRaw` (for undo) | the edit history; a "Created" row marks a new entry; cascades from its ledger row and is removed before the ledger on closing |
| `HouseholdShares` | `UserId` (the owner), `PartnerUserId` (empty until accepted; `SET NULL` if the partner's sign-in goes), `InviteEmail`, `TokenHash` (SHA-256 of the invite token; cleared on accept), `TokenExpiresAt`, `Status` (Invited/Active/Revoked/Left), `MemberId` (who the partner is in the household; `SET NULL`), `CreatedAt`, `AcceptedAt`, `EndedAt` | one invite or share; unique `TokenHash` where set; indexes (`PartnerUserId`, `Status`) and (`UserId`, `Status`); cascades from the owner |

Foreign keys from the ledger to accounts and categories are `NO ACTION`
and the services refuse the delete: an account or category with history
cannot be deleted, only archived or deactivated. Child rows (contributions, payments, valuations) cascade
from their parent, and their linked ledger rows are removed in the same
database transaction by the owning service.

Every table but
the ledger cascades from the user (child tables also go with their
parent); the ledger cascades from nothing. Closing an account therefore deletes
the person's ledger and then their sign-in, in one database
transaction, and everything else follows.

`Transactions.ProjectId` is nullable with `SET NULL`: deleting a project
keeps its entries and only takes the tag off. `Transactions.RecurringEntryId`
is the same: deleting a regular entry keeps what it recorded.

`UserSettings.HideAmounts` masks every figure on the website's pages
(`Money.HideAmounts()`, set by `HideAmountsFilter` for page requests
only). The API and every download (`[ShowAmounts]`) always carry the
real figures.

Indexes: (`UserId`, `Date`) and (`UserId`, `AccountId`) and
(`UserId`, `CategoryId`) and (`UserId`, `ProjectId`) on `Transactions`; (`UserId`, `NextDueDate`) on
`Bills`; the unique keys above.

## Financial rules

**Account balance** = opening balance
\+ income \+ money received against debts \+ transfers in (`ToAmount`)
− expenses − money paid against debts − transfers out (`Amount`),
counting only ledger rows dated on or after the opening date. It is
always calculated, never stored, so editing or deleting a transaction
cannot leave a stale balance.

**Ledger types.** Users record `Income`, `Expense` and `Transfer`. Two
system types, `DebtIn` and `DebtOut`, are written only by the debt module
for principal: borrowing or being repaid brings money in; lending or
repaying takes it out. They move account balances but are neither income
nor expense.

**Transfers** are one row with a source and a destination account and are
never income or expense. Same currency: `ToAmount = Amount`. Different
currencies: the user must enter the amount received (or the rate); the
transfer stores both sides and the rate. A transfer to the same account
is refused.

**Currencies.** A transaction is always in its account's currency. The
original amount and currency are never changed by conversion. When the
currency differs from the reporting currency the ledger stores a
snapshot: reporting currency, rate, rate date and converted amount, using
the latest hand-entered rate on or before the transaction date (direct or
inverse pair). If there is no rate the snapshot is left empty: the row is
shown as **unconverted** and left out of reporting-currency totals, with a
warning that names how many rows and which currency. Adding a rate offers
to fill in rows that had none. Changing the reporting currency
recalculates every snapshot from the dated rates — never from today's rate
for old transactions.

Point-in-time balances (accounts, net worth) convert at the latest rate on
or before the day being reported. Original-currency figures are always
shown beside converted totals.

**Categories.** Income needs an active income category, expense an active
expense category, transfers none. Deactivated categories keep their
history but are not offered for new entries. Each expense category sits
in a group (Needs, Household, Giving, Family support, Wants, Savings &
investing, Debt repayment, Other); until the person confirms or picks
one, the group is guessed from the name, the same way on the phone.

**Payers and payees.** An income or expense entry may name who the
money came from or went to. A name the person has not used before is
added on save (matched with spacing and case ignored), so the phone can
name someone new while offline. A debt points to the same person; the
money it moves is linked to them too. Transfers never have one. A payer
with history cannot be deleted, only merged into another or hidden.

**Who spent it.** Only an expense a person enters carries a spender (a
household member); income, transfers and entries made by bills, debts and
goals never do, and changing an expense into one of those clears it. The
spender is named by id or by name (found with spacing and case ignored,
else added), so the phone can name someone new offline. An expense with
no spender is **not recorded**: the server never assigns one, and reports
list it last as its own row instead of sharing it out. New expenses on the
website and the phone start with the account holder picked. The account
holder cannot be deleted, hidden or given another role; other members
can be hidden, and deleted only while no entry names them.

**Habits.** An expense category may be marked as a habit, with an
optional monthly limit in the reporting currency. `HabitService` works out,
for the dashboard (website and app) and the habit spending report, each
habit's spending in the current calendar month against its limit, the
calendar year so far, and who spent it. Wording describes the spending,
not people: "Alcohol came to $90.00 this month against a limit of $40.00."

**Budgets.** Spending = expenses in the budget's category inside the
period window (month, quarter or year from the start date, until the end
date). Expenses in another currency are converted with the rate on their
date; any that cannot be converted are listed. Status: under the warning
threshold (default 80%), warning, or over the limit (default 100%).
Budgets keep working (website, API and phone) as "Budget history"; the
monthly plan takes their place.

**The monthly plan.** `PlanService` with the pure rules in `PlanMath`
does every sum, once, for the website, the API, the phone, the dashboard
and the plan-vs-actual report.

- *Cycles.* A cycle runs from payday to the day before the next payday
  (payday 1 is the calendar month). Plans are versioned by
  `EffectiveFrom`, always a cycle start: a save starts "from this cycle"
  or "from the next cycle", and a version that started before the current
  cycle can no longer be changed or deleted, so past cycles never change.
  A cycle belongs to the latest version on or before it; it is clamped to
  that version's start and ends the day before the next version starts.
- *Income.* Expected income is a monthly figure (weekly × 52 ÷ 12,
  quarterly ÷ 3, yearly ÷ 12), converted at the rate on the cycle's first
  day. Received is income from that payer in the cycle; still expected is
  the rest, never below zero. Income from no planned payer, from payers
  not counted on, and above what was expected is "Extra income received"
  and never counts in planned saving.
- *Lines.* A line is a fixed amount or a percentage of one income (or of
  all income counted on). **Planned saving = income counted on − lines.**
  It is worked out, never typed, and is "not known yet" while no income is
  counted on; below zero it is shown as a shortfall.
- *Matching.* Each expense goes to the most specific line: a member line
  with a category, then with a group, then a member line, then a category
  line, then a group line. Anything left is "Not in the plan".
- *Status.* Spent up to the line's amount is on track; above it but
  within a ceiling is a stretch; beyond that is over. Left to spend is
  each line's amount less its spending (never below zero), plus extra
  income not already taken by spending outside the plan.
- *Projection (an estimate).* Past cycles: what was spent. Fixed lines,
  and any line in the first quarter of a cycle: the larger of spent and
  planned, so early spending is not multiplied up. Otherwise: spent ÷ the
  share of the cycle gone. Lumpy lines are not projected.
- *Rollover.* A rollover line carries what was left (or the overspend)
  into the next cycle, through up to twelve cycles.
- *Verdict.* Off plan when planned saving is below zero, when projected
  saving is below zero, or when a line is over and saving falls short;
  at risk when any line is over, stretching or heading over, or saving
  falls short; on track otherwise. The two most important reasons are
  given in words.
- *Currencies.* Spending and income in another currency are converted at
  the rate of each entry's own date; entries with no rate are listed and
  left out, never guessed.
- *From budgets.* The `MonthlyPlan` migration gives each person with
  budgets running today a first plan (only if they have none, so it is
  safe to run twice): monthly budgets become fixed lines, quarterly ones
  ÷ 3 and yearly ones ÷ 12 with a note, all "varies", converted to the
  main currency at today's rate. The plan screen offers the same for
  anyone whose plan the migration did not make.
- *Allowances and their cost.* A line with a ceiling is an allowance: it
  "may stretch to" the ceiling, and spending up to it is a stretch, never
  "over". A stretch or an over line shows what it costs: how much it
  lowers this cycle's saving (the larger of the projection and spending,
  less the line's amount). From a projection it is labelled an estimate.
- *Sub-lines.* A line can have up to twelve sub-lines, one level deep,
  each for one category or one payee and a fixed share (0 = none of its
  own); their shares may not add up to more than a fixed line's amount.
  A line of sub-lines only may have just a name. Sub-lines match before
  every other line (a payee first, then a category); their spending
  counts on their line, and saving counts the line only.
- *Moves.* "Move X from A to B" writes a `PlanAdjustment` for the
  running cycle only: the plan is unchanged and the month shows both
  ("300 (+50 moved from Transport)"). A line can give at most what it has
  left; sub-lines cannot move money. A move from saving is refused until
  confirmed, with the saving before and after; a move to saving is
  allowed. A move can be undone until its cycle ends. Saving short of the
  target is measured against planned saving plus moves. Saving a plan
  from this cycle keeps the cycle's moves on the same lines (matched by
  line key); a move whose line is gone is dropped. The month view
  suggests up to three moves from lines heading under to lines heading
  over, or from saving when nothing else covers it.

**Standing arrangements.** `ArrangementService` with the rules in
`ArrangementMath`. A payee can have one: an amount, a currency, how often
and a short note. Periods: monthly follows the plan's pay cycle (the
calendar month with no plan), a term is a third of the year (January to
April, May to August, September to December), yearly is the calendar
year. Payments to them count inside the arrangement in date order until
the period's agreed amount is used; the rest is "outside the
arrangement". Case by case has no period total: each payment counts
inside up to the agreed amount. An expense marked "Outside the usual
arrangement" counts outside in full; the mark only applies while the
payee has an arrangement (it is cleared otherwise), and an edit that
leaves it out keeps it. Payments in another currency are converted at
their own date's rate; those with no rate are counted and left out.
Arrangements are not dated, so a change applies to the past figures too.
The payer's page and the month view (under the line their payments count
on) show paid so far against agreed. The "Family support and giving"
report lists, per person and calendar month, what went inside and
outside: everyone with an arrangement, plus spending in the Family
support and Giving groups (with no arrangement, all of it is outside).

**Savings goals.** Saved = sum of contributions minus withdrawals. A
contribution is never income. If the money moves between accounts (from
an everyday account into the goal's savings account) the goal records a
transfer; otherwise it only earmarks money that is already counted.

**Savings (the Save view).** `SavingsService`, with the pure rules in
`GoalMath` and the words and constants in `Contracts.Savings`, shared by
the website, the API (`api/v1/savings`) and the saving rate report.

- *Saved* in a pay cycle = income received − spending, from the ledger in
  the plan currency (the plan's cycles; with no plan, calendar months in
  the reporting currency).
  Transfers, contributions and debt principal are neither. *Saving rate*
  = saved ÷ income received, as a percent; none with no income. *This
  year* = the cycles that started this calendar year. The trend is the
  last twelve cycles, leaving out empty ones before the first entry. The
  saving rate report (`savings`) shows the same figures per cycle, so it
  reconciles with the ledger.
- *Saved so far*, with no double counting: savings accounts (their
  balances, in full) + investments (investment accounts and open asset
  holdings in the Investment category, at their latest valuation) +
  goals. A goal whose account is a savings or investment account is
  already inside that balance: it is shown as earmarked there and never
  added again. Only the saved amount of other goals (not cancelled) is
  added under Goals. Amounts with no rate to the plan currency are left
  out and named.
- *Order.* Goals have an `Order`. Planned saving goes to the first goal
  that is active, not a sinking fund and not yet funded, then the next
  (the waterfall). A paused goal is skipped until it is resumed; reached
  and cancelled goals sit after the rest. A new emergency fund goes
  first, other new goals last. Reorder with up and down on the website,
  and on the phone (`PUT api/v1/goals/order`).
- *Goals never draw from an account balance on their own* (the open
  question in the plan). A goal grows only from what the person records:
  contributions, transfers, extra income placed in it and payday
  transfers they confirm. The screens say so (`Savings.GrowthRule`).
- *Emergency fund.* A kind of goal, first by default. Suggested target =
  months of cover (default 3) × essentials, where essentials are the
  plan's monthly lines in the Needs, Household and Debt repayment groups.
  The target stays the person's to set.
- *Sinking funds* are saving, not spending, so they are not plan lines.
  Each needs a due date. Set aside each cycle = what remains ÷ whole
  months left to the due date (all of it in the due month and after,
  marked past due while money is still to find). The month view shows
  "Set aside this cycle" against the planned saving, and the goals'
  dates use the planned saving after these set-asides. Templates (school
  fees, insurance, funeral cover, festive season, repairs, annual
  subscriptions, taxes and licences) start one. A sinking fund whose
  target was last set or checked a year ago gets a yearly review banner.
- *Plan date* = cumulative still to save up to and including the goal ÷
  (planned saving − set-asides), in months; *pace date* the same over the
  pace = the average saved in the last three whole, non-empty cycles −
  set-asides. Months become days at 30.4 a month. Zero or less a month
  reads "Not reachable at this pace" (or "at the planned saving"); no
  whole cycle yet reads "Not enough history yet". Both are labelled as
  estimates, with what they rest on. A goal in a currency with no rate
  to the plan currency, and those after it, get no dates.
- *Cost in days.* For the running or a future cycle, every stretch or
  over line's `PlanSavingCost` carries days = round(amount ÷ monthly
  planned saving × 30.4), at least 1, none when planned saving is zero or
  less, with the first goal's name: "This delays Holiday by about 3
  days." After an expense is saved, the website's notice and the phone's
  toast add the same words when the line is stretched or over
  (`GET api/v1/plans/effect?transactionId=` or `clientId=`).
- *Pay yourself first.* A payday saving transfer is a bill with a
  `GoalId` and no category (`PUT api/v1/goals/{id}/payday`). It waits
  pending like any bill, is confirmed with one tap on the Save view or
  the bill (`POST api/v1/bills/{id}/pay`), and is never posted on its
  own. Confirming records a contribution (with the transfer, when it
  names a from-account) linked to the payment; undoing the payment
  removes both.
- *Extra income* this cycle (received beyond the income the plan counts
  on) can be placed: towards a goal in the plan currency (a
  contribution) or left as buffer, up to what is unplaced
  (`POST api/v1/savings/allocations`); a placement can be undone while
  its cycle runs.
- *Re-targeting* a goal (target or date) records the old and new values
  in `GoalTargetChanges`; the contributions stay as they were.
- *Earmarks.* A goal linked to an account earmarks part of that
  account's balance; it is not extra money. The goals linked to an
  account may never earmark more than its balance: a contribution that
  only earmarks, the starting position and moving a goal to another
  account are refused past it ("$X not set aside"). Spending from the
  account is never blocked; if the balance later falls below the
  earmarks the Save view shows by how much. The rest of the balance reads
  "not set aside" (`GoalService.EarmarksAsync`).
- *Ledger start.* `UserSettings.LedgerStartDate`, when set, is where the
  person's records begin: the pace counts only cycles that started on or
  after it; the trend and the year and in-all totals leave out cycles that
  ended before it.

**Starting position** (`StartService`, `GET`/`PUT api/v1/start`, the
website's Settings › Starting position and the phone's More › Starting
position). Everything is optional and can be changed later.

- *Balance on a date*: the account's opening balance becomes balance −
  the ledger's movement up to that date, so the balance on that date is
  the one given and later entries count from it. The opening date moves
  to that date only when there are no earlier entries.
- *Already saved* per goal: one opening contribution
  (`GoalContributions.IsOpening`), changed in place and removed with 0,
  inside the earmark rule.
- *Investments*: a current value (a valuation on the date) and an
  optional amount put in (`Holdings.AmountPutIn`), or a new holding.
- *People*: who owes you or whom you owe becomes an informal debt, with
  no ledger entry.
- *Import*: Phase 8's spreadsheet import will fill the same request
  (`StartingPosition.ImportNote`); no import is built.

**Overspend covers** (`DrawdownService`; contracts in `Contracts.Covers`).
When an expense leaves its plan line over in the running or a future
cycle, the effect (`GET api/v1/plans/effect`, and `GET api/v1/plans/cover`)
offers "Cover the extra X from:", where X = the part of the over not
already covered, up to the entry's amount:

- *another line* with room (only while the cycle runs): a Phase 3 move;
- *the emergency fund* or *a goal* (in the plan currency, with money in
  it): a withdrawal from the goal, so its dates move; the emergency fund
  says how many months of cover remain;
- *next cycle's plan* (when the next cycle's plan has the same line, and
  only while the cycle runs): this cycle's line grows by X and next
  cycle's shrinks by X;
- *leave it over*: nothing is recorded.

A cover never blocks an entry and is recorded in `Drawdowns`
(`POST api/v1/plans/cover`). "Put X back" repays a goal cover in full
with a contribution (`POST api/v1/plans/cover/{id}/repay`); a move or a
borrow can be undone while its cycle runs (`DELETE api/v1/plans/cover/{id}`).
Deleting the expense removes its drawdowns and their goal contributions;
a move stays, as a move made by hand does. In the month view a covered
line reads "Groceries is 50 over. Covered from the emergency fund.", a
line covered from a goal no longer counts against the verdict, and the
verdict counts the target as planned + moved − drawn: "On track, with 50
drawn from savings". Goal pages list their drawdowns. The emergency
fund's months of cover = saved ÷ essentials a month, to one decimal.
`DrawdownService.WatchAsync` gathers drawdowns per cycle for Phase 7's
watch list; nothing shows it yet.

**Money coming in** (4.19). Each plan income has a kind, how often it
comes and an optional lowest usual amount. Monthly = expected × 52/12
(weekly), × 26/12 (fortnightly), × 1 (monthly), ÷ 3 (quarterly), ÷ 12
(yearly), 0 (irregular). The amount the plan counts on is the lowest
usual amount, when one is set and the income is counted on, otherwise
the expected amount; an irregular income is never counted on. A source
is *Counted* when it is counted on and has a monthly amount, otherwise
*Extra*. How sure defaults from the kind (job, own business, allowance,
benefit and other are counted on; side work, help from family and
investment income are extra; a business is asked for its lowest usual
month) and stays the person's to change. A pay
cycle starts on payday for a job and on the 1st otherwise. The rules
live in `Contracts.IncomeKinds`. Apps that only know `Frequency` keep the
stored kind, how often and lowest amount when they save a plan.

**Debts.** Outstanding = original amount − principal repaid. A payment
splits principal from interest: interest is an expense (money I owe) or
income (owed to me) in the ledger; principal is `DebtIn`/`DebtOut`. A
payment can be recorded without touching an account when the money is
already in the ledger, so nothing is counted twice. Ledger rows created by
the debt, bill or goal modules are edited and deleted from that module.

**People ledger.** `PeopleService` works out who owes whom from the debts
module only, so People, Debts and loans, reminders and the reports agree.
A person's net in a currency = Σ outstanding on their active debts owed to
me − Σ outstanding on their active debts I owe; currencies are never added
together (totals are per currency). Standing: owes you (every open net
positive), you owe (every one negative), both ways, or settled (nothing
open). Next due is the earliest due date of what is open; overdue is any
open debt past its due date. Lend and Borrow (quick add, the web form's
Lend/Borrow types, `POST api/v1/people/lend`) make an informal debt through
`DebtService.CreateAsync`, the person by id or by name (found or added, so
the phone can name someone new offline; the request is idempotent through
the Idempotency-Key header). Lending again to someone who still owes you in
that currency is never blocked; the answer carries a note
("Person A still owes you 150 from before. With this, they would owe you
200."). "Record repayment" on a person spreads the amount over their open
debts that way and in that currency, earliest due first then oldest, each
through `DebtService.PayAsync`, in one database transaction (all or
nothing); more than is open is refused. A reminder (`RemindOn`) shows among
the reminders (website notifications, phone notifications) from that day
while the person still owes something. The *people* report gives, per
person and currency, what was open on a day: each debt that had begun,
less principal repaid by then; written-off debts (and ones marked settled
with money still open) are left out because the day that happened is not
recorded, so on today's date it equals Debts and loans to the cent.

**Gift or loan.** After an expense to a person (kind Person), the app asks
"Was this a gift or a loan?" when it is at least the third expense to them
in 60 days (the entry's date and the 59 before it, bill, debt and goal rows
not counted), they have no loan from you open, no standing arrangement
(agreed support is not a loan) and `GiftAskAfter` has passed. *Gift* keeps
the entry and sets `GiftAskAfter` to 90 days ahead. *Loan* never adds a
row: the same ledger row changes from `Expense` to `DebtOut`, loses its
category (kept in `Debts.FromExpenseCategoryId`), spender and arrangement
flag, and becomes the opening money out (`Transactions.DebtId`) of a new
informal debt owed to me for the same amount, currency and date. The
account balance does not move (both types take money out), spending falls
by the amount, and the money is counted once, as a loan; the reporting
snapshot is unchanged. Because the row is now linked, it is edited from the
debt. Deleting that debt turns the row back into the expense with its
category (or Other, if the category is gone) instead of removing money
that really left. An expense with a cover recorded must have the cover
removed first.

**Bills.** Marking a bill paid records the occurrence at its due date
(unique, so it cannot be paid twice), advances the next due date by the
frequency, and optionally writes the expense to the ledger. Undoing the
latest payment removes it and its expense and restores the due date.

**Net worth** = account balances + assets + money owed to me
− money I owe − liabilities, all converted to the reporting currency.
Accounts and debts are counted from their own modules; the Assets &
Liabilities module is for everything else (a car, a house, a store
account not tracked as a debt), and its screens say so.

**Projects** (`ProjectService`; contracts in `Contracts.Projects`). A
project's money is the ledger entries tagged to it (`Transactions.ProjectId`),
never a stored total. Spent = its expenses, converted to the project's
currency at each entry's own snapshot or the rate on its date (the budget
rule); entries with no rate are counted and listed, not guessed. Left =
budget − spent. An item is bought when ticked, or when the quantity on hand
reaches the quantity; still to buy = planned amount × still needed ÷
quantity, shown as an estimate. A personal project takes expenses only; a
business project also takes income (sales in), and its result = sales in −
spent. The owner's draw is a transfer, which never carries a project, so it
counts as neither. Tagging: `TransactionRequest.ProjectId` empty keeps the
tag (older apps), 0 takes it off, an unknown id with `Project` (the name)
set finds it by name (an entry made offline), and a type that cannot carry
it (transfers, debt and system rows) clears it. A business project with
sales cannot become personal.

**Holding cost and gain** (`ProjectService.CostsAsync`). An asset's cost =
`AmountPutIn` (any asset; counted from its acquired date, or its first
valuation or creation if none) + the expenses of the projects linked to it,
converted to the holding's currency. Business sales are not part of the
cost. Gain = latest value − cost, and the percentage is on the cost;
both are empty with no cost. Liabilities have no cost. There is no separate
contributions table: the tagged ledger entries are the dated list of what
went in, and the investments report shows them month by month.

**Net worth by month** (`NetWorthService.MonthEndsAsync`). The net worth
statement at the last day of each of the last 12 months (today for the
running month), each at the rates recorded by then; holdings without a rate
are listed per month (`GET api/v1/holdings/net-worth/trend`).

**Watch list** (`WatchService`; contracts in `Contracts.Watch`). Facts,
never judgement, each with its reason in the person's own numbers, its
figures and one action. Fifteen rules, in rank order: a debt overdue
either way (several make one item), a plan line over plan by the
threshold percent or heading past it at this pace (with the run-out
date, an estimate), a bill due within N days whose account holds less
than it and a sinking fund due soon that is not full, income counted on
not all in N days into the cycle, family support above its allowance
or ceiling (with the goal delay), a member's personal allowance used up
with N days left, a habit over its limit or rising N whole months in a
row, savings covering spending N cycles in a row, the saving rate
falling N cycles in a row, unplanned and impulse spending last month N%
above the two months before, a member's share of spending up N points,
an emergency fund below N months of essentials, drawdowns this year
above an amount, nothing recorded for N days (by entry date or when it
was made, whichever is later), and N ended cycles with a plan not
reviewed. Ranked by level (urgent, warning, information), then rule
order, then size; at most five (`Watch.MaxItems`), the rest counted.
Muting from the list mutes the rule; thresholds outside the rule's range
are refused.

**Monthly review** (`ReviewService.MonthAsync`/`DoneAsync`). Plan
against actual per group and line, ranked by the size of the
difference; the three biggest overruns with their saving cost and goal
days; planned, unplanned, impulse and not tagged. A cycle with a plan
can be reviewed once it has ended or in its last three days. Raise sets
the line to what was spent, cut takes the overrun off the planned
amount, hold keeps it; the changes are written as a new plan version
from the cycle after the one running today (`PlanService.SetFromNextCycleAsync`,
lines matched by `PlanMath.Key`), so past cycles and the running one
never change.

**Year-end review** (`ReviewService.YearAsync`). The financial year
from Settings, every amount at its entry's own date rate (the ledger's
reporting snapshot), so the totals reconcile with the ledger. Debts are
principal repaid on what the person owes, investments are transfers
into investment accounts, projects are spending tagged to a project,
saved is the sum of each cycle's saving. A goal's original date is the
old date of its first re-target, else its date now. The PDF
(`ReviewExport`) prints the very cells the screen shows, with the
personal-data warning.

**Tips** (`TipService`; contracts in `Contracts.Tips`). Off with
`TipsEnabled`. Nothing until there are three income or expense entries
and the first is 28 days old. At most one tip in seven days: a tip shown
this week stays until snoozed or muted, then none until the week is
over; after that, the first kind that applies (extra money, emergency
fund, pay yourself first, a starting rate, a saving jar). "Not now"
hides a kind for 30 days; "Don't show this kind" mutes it. The
suggested saving follows the plan's main income kind (`Tips.Situations`;
investment and other income read as regular pay). "What if I saved
more?" works the goal dates with `GoalMath.Timelines` at planned saving
plus the extra and takes the extra from wants, then other, variable
lines in proportion; Apply writes it from the next cycle. The windfall
split suggests 50% to the first goal, 30% buffer and 20% to spend (80%
buffer with no goal); every part can be changed and only goal and buffer
parts are placed.

**Regular entries** (`RecurringService`; contracts in `Contracts.Capture`).
An occurrence is due on `NextDate` and waits: Confirm records it as it
is or with changes (dated on the occurrence unless another date is
given), Skip
moves on without recording. Only the date waiting can be confirmed or
skipped, a `ClientId` makes a repeated phone send harmless, and the
unique (`RecurringEntryId`, `RecurringDate`) stops a second record of
one occurrence. Deleting the latest recorded occurrence moves
`NextDate` back so it waits again. The next date follows the frequency
with `Periods.Advance`, as bills do.

**Imports** (`ImportService`, `TableReader`, `StatementParser`). A CSV
(comma, semicolon or tab, found from the first lines) or each sheet of
an .xlsx becomes an import of up to 2,000 rows, with the columns
guessed from the headers and a mapping that can be changed. One amount
column (positive is income unless set otherwise) or separate debit and
credit columns; dates day-first unless set otherwise. Pasted text is
read line by line: a date in a common form, the last amount on the
line, DR/CR, a minus sign or brackets. Every row waits; a row with no
date, amount, account or category says what is missing and cannot be
posted. A row on the same day, for the same amount, in the same account
as an entry already there (either side of a transfer) is a likely
duplicate: flagged, left out of "post all", posted when asked. A sheet
whose headers are an account and a balance is a balances sheet, used as
the starting position through `StartService` (accounts matched by
name). Posted rows go through `LedgerService` with source "import".

**Rules** (`MatchRuleService`). The key is the first run of up to three
words of a description that are not filler (card, POS, purchase,
payment, numbers…), in lower case. A correction in review, or a changed
payer or category on an imported entry, saves or updates the rule for
that key and fills the other waiting rows it matches; when several
rules match, the longest wins.

**Edit history and undo** (`HistoryService`, `TransactionHistory`).
`LedgerService` writes a "Created" row on a new entry and one row per
changed field on each save, with who (the channel) and both values as
shown. Undo works for 10 minutes after the last save
(`Capture.UndoMinutes`); the notice and toast offer it for 8 seconds. A
new entry is removed; an edit is put back with source "undo"; an undo
is not undone again. Rows owned by bills, debts and goals refuse and
point to their module.

**Unrecorded days** (`RecordingGaps`). The days of the running cycle,
from the later of its start and the ledger start date to today, with no
entry dated on them. The watch list's no-entries rule uses the same
last-recorded date.

**Periods.** Income and expenses for a period use transaction dates. The
financial year starts in the month chosen in settings.

## Edge cases handled

- Editing a transaction's account, amount, type or date: balances follow
  automatically because they are derived.
- Changing an account's currency after it has transactions is refused.
- Archiving keeps history; deleting is allowed only for an account with
  no ledger rows, goals, bills or debt payments.
- Dates before an account's opening date are refused.
- Negative or zero amounts are refused; direction comes from the type.
- A bill paid early or late still settles its own due date.
- Removing an exchange rate does not alter snapshots already taken.
- Overpaying a debt is refused (principal above the outstanding balance).

## Principal screens

The shell is HrPortal's: a dark green sidebar, a light topbar with the
page title and breadcrumb, search, notifications, profile and a **Quick
add** button, rounded white cards on a warm off-white page, Montserrat,
and the same tokens — retuned to navy text with teal/green accents, plus
a dark theme.

- **Dashboard** — period picker; four summary cards with change versus the
  previous period; income vs expenses chart (monthly, quarterly, yearly);
  spending doughnut; account balances; recent transactions; budgets;
  goals; upcoming bills; habits this month (when any category is a
  habit); period summary; quick actions; an empty state
  that walks a new user through adding an account and a first transaction.
- **Transactions** — filter bar (search, dates, account, category, type,
  and who spent it once the household has more than one person),
  sortable paged table, CSV export; a form whose fields change with the
  type.
- **Accounts** — cards per account with balance in its currency, detail
  page with history.
- **Budgets, Savings Goals, Debts & Loans, Bills** — list with progress,
  detail with history, record-payment dialogs.
- **Assets & Liabilities** — list with current value and a valuation
  history.
- **Reports** — one page per report, shared date filter, CSV and PDF.
- **Payers & payees, Household** — who money comes from and goes to, and
  who in the household spent it.
- **Settings** — preferences, categories (groups and habits), exchange rates, data export.

## Implementation plan

Each step is its own commit, pushed as it lands.

1. **Foundation** — project, database, Identity with open registration,
   entities, first migration, layout and navigation, dashboard shell.
2. **Core** — accounts, categories, exchange rates, transactions (income,
   expense, transfer), search and filters, balances.
3. **Planning** — budgets, savings goals, debts, bills, in-app reminders.
4. **Analytics** — dashboard figures and charts, reports, exports,
   multi-currency summaries.
5. **Hardening and deployment** — tests, error handling, settings and data
   export, Docker and Render blueprint, README.
