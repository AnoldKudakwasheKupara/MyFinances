# MyFinances: Improvement Plan

Status: Phase 1 built (shipped on master as "App 2.0" and "App 2.1"); Phase 2 built (shipped on master as "App 2.2", also on the mobile-app branch); Phases 3 and 4 built, including 4.18 (starting position and overspend covers) and 4.19 (money coming in); Phase 5 (people ledger) built; Phase 6 (projects and investments) built; Phase 7 (watch list and reviews) built, with the intent tag (4.3) and tips and saving advice (4.20); Phase 8 (capture and polish) built, apart from the navigation and Home redesign, which is tracked in the UX plan; Phase 9 (household sharing, insights and the plan widget) built; everything else is still a proposal. Last updated 4 December 2026. The look and navigation work is tracked in [`UX-IMPROVEMENT-PLAN.md`](UX-IMPROVEMENT-PLAN.md).

### Build progress

| Phase | State | Notes |
|---|---|---|
| 1 Know the "who" and the groups | Built | counterparties (shown as Payers and payees) with `CounterpartyId` on transactions and debts, merge, hide and delete when unused, quick-add chips, category groups with a one-time confirm screen, and the reports for spending by group, income by source and spending by recipient; household members (one account holder each) with the "spent by" chip in quick add, habit categories with monthly limits and a dashboard card, and the reports for spending by member and habit spending. Personal allowances wait for the plan (Phase 2) |
| 2 The monthly plan | Built | plan versions by pay cycle (`Plans`, `PlanIncomes`, `PlanLines`, and `PlanAdjustments` made empty for Phase 3), saves from this cycle or the next, planned saving worked out on the server, the month view (lines with planned, spent, left, projected, status; income expected, received and still expected; extra income; saving; verdict; cycle selector) on the website and the phone, the editor with the saving worked out as you type, a "This cycle" card on Home and the phone dashboard, the plan-vs-actual report, and a first plan made from budgets by the `MonthlyPlan` migration (budgets stay as "Budget history"). API: `api/v1/plans` and `api/v1/plans/month?date=` |
| 3 Allowances, giving and rebalancing | Built | allowances (a ceiling reads "may stretch to", a stretch is never "over", and every stretch or over line shows how much it lowers this cycle's saving, marked as an estimate when projected; `PlanSavingCost` leaves room for goal days in Phase 4); standing arrangements per payee (`Arrangements`: amount, currency, Monthly/PerTerm/Yearly/CaseByCase, note) on the payer page and under their line in the month view, with paid against agreed and "outside the arrangement"; the "Outside the usual arrangement" tap on the web form and phone quick add (`Transactions.OutsideArrangement`); giving sub-lines one level deep by category or payee (`PlanLines.ParentId`, `PlanLines.CounterpartyId`), saving counting the parent only; moves between lines for the running cycle (`PlanAdjustments`), with suggestions, the saving confirmation, undo, and both figures in the month view; the family support and giving report. Migration `AllowancesAndArrangements`. API: `api/v1/counterparties/{id}/arrangement`, `POST api/v1/plans/moves`, `DELETE api/v1/plans/moves/{id}` |
| 4 Savings and goal timelines | Built | the Save view on the website (Savings tab) and the phone: saving rate, saved this cycle, this year and so far (savings accounts, investments and goals not inside them, nothing counted twice), a twelve-cycle trend; goals in order (`Order`) with up and down, pause and resume, planned saving to the first unfunded unpaused goal, re-target history (`GoalTargetChanges`); goals never draw from an account balance on their own, and the screens say so; the emergency fund kind, first by default, target suggested as months × essentials (default 3); plan and pace dates (pace = average of the last 3 whole cycles; "Not reachable at this pace" at zero or less), labelled as estimates; days on `PlanSavingCost` in the month view and "This delays <goal> by about N days" after an expense (web notice, phone toast); sinking funds (`Kind`, `DueDate`) with set-aside = remaining ÷ months left, seven templates, "Set aside this cycle" in the month view (not plan lines) and a yearly review banner; pay yourself first as a goal's bill (`Bills.GoalId`) that waits and is confirmed with one tap, never posted on its own; extra income placed in a goal or left as buffer (`IncomeAllocations`); the saving rate report; both new tables in the data download and closing. Migration `SavingsAndGoalTimelines`. API: `api/v1/savings`, `POST`/`DELETE api/v1/savings/allocations`, `PUT api/v1/goals/order`, `POST api/v1/goals/{id}/pause`, `/resume`, `/reviewed`, `PUT api/v1/goals/{id}/payday`, `GET api/v1/goals/templates`, `GET api/v1/plans/effect`. **4.18, built later:** the starting position (web Settings › Starting position, phone More › Starting position, `GET`/`PUT api/v1/start`): balances on a date (the opening balance is adjusted so the balance on that date is right), already saved per goal (one opening contribution, `GoalContributions.IsOpening`), investments with their value and an optional amount put in (`Holdings.AmountPutIn`), people who owe or are owed (informal debts), and a per-person ledger start date (`UserSettings.LedgerStartDate`) from which rate, totals and pace count; all optional and editable later, with a note where Phase 8's spreadsheet import will plug in. Earmarks: a goal linked to an account earmarks part of that balance, never more than the balance (refused on contributions, the start page and relinking), with the rest shown as "not set aside"; spending is never blocked, the shortfall is shown. Overspend covers (`Drawdowns`): "Cover the extra X from" another line (a Phase 3 move), the emergency fund, a goal (a withdrawal is recorded and the goal's dates move), next cycle's plan, or leave it over; on the web notice and transaction page, and the phone's quick-add toast, sheet and transaction page; never blocks an entry; "Put X back" restores a goal; the month view says "Covered from …" and the verdict "On track, with X drawn from savings"; goal pages list drawdowns; the emergency fund shows months of cover; the watch-list data sits in `DrawdownService.WatchAsync` for Phase 7. Migration `StartingPositionAndCovers`. API: `GET`/`POST api/v1/plans/cover`, `POST api/v1/plans/cover/{id}/repay`, `DELETE api/v1/plans/cover/{id}` |
| 5 People ledger | Built | the People screen (first tab of People on the website, master and detail; phone More › People with a person page): one row per person with a debt either way, owes you / you owe / both ways / settled, the net in each currency (never added together), next due date and an overdue badge, totals per currency (owed to you, you owe, net), Everyone / I owe / Owed to me; a person's history of loans, repayments and money given or received; Lend and Borrow in quick add and the web New entry (person by chip or new name, offline too; amount; the account or none; optional due date), made as informal debts through `DebtService`; Record repayment on a person (all in one tap, or part with a note), spread over their open debts that way, earliest due then oldest; a reminder to ask for repayment (`Counterparties.RemindOn`) in the website's notifications and the phone's; the lend-again note (Appendix A wording); "Was this a gift or a loan?" after the third expense to the same person in 60 days with no loan open and no arrangement, where Loan turns that expense row into the loan's opening money out (no new row, nothing counted twice; deleting the loan gives the expense back, `Debts.FromExpenseCategoryId`) and Gift stops asking for 90 days (`Counterparties.GiftAskAfter`); the people report (who owes whom per person and currency on a day, equal to Debts and loans on today). Migration `PeopleLedger`. API: `api/v1/people`, `api/v1/people/{id}`, `POST api/v1/people/lend`, `POST api/v1/people/{id}/repay`, `PUT api/v1/people/{id}/reminder`, `GET api/v1/people/ask`, `POST api/v1/people/gift-or-loan` |
| 6 Projects and investments | Built | `Projects` and `ProjectItems` tables and `Transactions.ProjectId` (migration `ProjectsAndInvestments`, additive and nullable; `SET NULL`, so deleting a project keeps its entries); the Projects pages on the website (Plan › Invest, lit as Invest; list, form, detail) and on the phone (More › Projects, and a Projects panel on Holdings): budget, spent and left with a meter, items needed and bought with the estimated cost still to buy, spending by category and the entries; a business project also shows sales in, costs and the result, with the owner's draw (a transfer) counted as neither; an optional project chip row in quick add (active projects that fit the type), a picker on the full entry form (web and phone), a Project line on the entry and a project filter in transaction search and its CSV; `ProjectId` empty keeps the tag, 0 takes it off, and an offline entry with an unknown id is matched by `Project` (the name); holdings show cost put in (`AmountPutIn`, now for any asset, plus the spending of linked projects, in the holding's currency), value, gain or loss in amount and %, with a "Projects that build it" list; no contributions table, because the tagged ledger entries are the dated list; net worth by month (12 month ends, chart and table with missing rates listed) on Invest and the phone Holdings page (`GET api/v1/holdings/net-worth/trend`); reports `projects` and `investments` (twenty-one in all), both reconciling with the ledger in tests; data download (format version 8), account closing and isolation cover the new tables. Done when met: a project's spending rolls into its holding's cost (`ProjectsTests`). |
| 7 Watch list and reviews | Built | the intent tag (4.3): `Transactions.Intent` (Planned, Unplanned, Impulse; empty = not tagged), an optional one-tap chip row on the web form and phone quick add (expenses only), the last tag used with a category preselected only if that category has one (web: from the ledger; phone: `QuickAddMemory`), a picker on the phone's full form, "Was it planned?" on the entry; an older app that sends no intent keeps the stored tag, `None` takes it off; the `intent` report (planned, unplanned, impulse and not tagged per month; twenty-two reports in all). The watch list (4.11, 4.17, 4.18): fifteen rules worked out on the server (`WatchService`), each item with its reason in the person's own numbers, its figures and one action; ranked by level (urgent, warning, information), then rule order, then size; at most five, with "N more" and a full list; per-rule on/off and threshold in `WatchSettings` (Settings › Watch list on the web, More › Watch list › settings on the phone); muting from the list mutes the rule; on Home ("What needs attention?", the `_WatchList` partial) and the phone dashboard. The monthly review (4.12, Plan › Reviews and More › Monthly review): plan against actual per group and line ranked by difference, the three biggest overruns with their saving cost in money and goal days, planned, unplanned and impulse, and raise / hold / cut per overrun, written as a new plan version from the next cycle only (`PlanService.SetFromNextCycleAsync`); a cycle can be reviewed once it has ended or in its last three days; `Reviews` keeps when and what was decided; a "Time to review last cycle" notification for 14 days after a cycle with a plan ends. The year-end review (financial year from Settings): totals, money in by source and category, money out by group, category and recipient, giving and family support per person and month, debts repaid, put into investments, project spending and saved, months each line was over plan, goals against their original dates, all at each entry's own date rate; a PDF of the very same cells (`ReviewExport`, QuestPDF, Montserrat) with the personal-data warning (4.16). Tips and saving advice (4.20): `Tips` (kind, shown at, snoozed until, muted) and `UserSettings.TipsEnabled`; at most one tip a week on Home and the phone dashboard, only after three entries and about a month; "Not now" hides a kind for 30 days, "Don't show this kind" mutes it; "General guidance, not personal financial advice." on every tip and in Settings; five kinds (extra money, emergency fund, pay yourself first, a starting rate, a saving jar); the suggested-saving table keyed by the plan's main income kind; a benchmark meter, a "What if I saved more?" slider (goal dates from `GoalMath.Timelines`, trims from wants then other variable lines; Apply changes the plan from the next cycle) and a suggested windfall split (50% first goal, 30% buffer, 20% to spend, every part editable; `POST api/v1/savings/split`) on the Save view, web and phone. Migration `WatchListAndReviews` (additive: three tables, one nullable column, one defaulted column). API: `api/v1/watch` (`?all=true`), `GET`/`PUT api/v1/watch/settings/{rule}`, `POST api/v1/watch/{rule}/mute`, `GET`/`POST api/v1/reviews/month`, `GET api/v1/reviews/year`, `GET api/v1/reviews/year/pdf`, `GET api/v1/tips/current`, `POST api/v1/tips/{kind}/snooze`, `/mute`, `GET`/`POST api/v1/savings/what-if`; `DashboardResponse.Watch` and `.Tip`, `SavingsResponse.Advice`, `ExtraIncomeOffer.Suggested`, `SettingsResponse.TipsEnabled`. Data download (format version 9), closing and isolation cover the new tables (`WatchListTests`, `ReviewsAndTipsTests`, `ApiReviewsTests`). |
| 8 Capture and polish | Built | regular entries (`RecurringEntries`, a new table beside Bills: expense, income, transfer or support, with payer, member and project; weekly, monthly, quarterly or yearly with `Every`, so fortnightly is weekly every 2): each occurrence waits to be confirmed as it is, changed, or skipped, and is never posted on its own; a confirmed entry carries `RecurringEntryId` and `RecurringDate` (unique together, and a phone `ClientId` makes a repeat send harmless), deleting it makes the occurrence wait again; shown in a pending tray on Activity and Bills, Bills › Regular entries, reminders, and on the phone as a pending list and a dashboard badge (`DashboardResponse.PendingCount`). Imports (`ImportBatches`, `ImportRows`): CSV and .xlsx (ClosedXML; one import per sheet) with the columns guessed and a mapping that can be changed, including separate debit and credit columns; a pasted statement read line by line by a tolerant parser (dates in several forms, DR/CR, minus signs and brackets, currency signs); every row waits in review and nothing is posted until it is; rows like an entry already in the ledger (same day, amount and account) are flagged, never blocked, and are left out of "post all" unless asked; a balances sheet becomes the starting position through `StartService`. Rules (`MatchRules`): learned from corrections in review and from a changed payer or category on an imported entry, the longest match wins, a rules page to add, change and delete them. Undo and history (`TransactionChanges`): every save of a ledger row is recorded field by field (who: website, phone, import, undo or regular entry); Undo for 10 minutes on the server, shown for 8 seconds in the web notice and phone toast and on the transaction page; one step only (an undo is not undone); rows from bills, debts and goals are undone in their module. Unrecorded days on the Plan month view (web and phone), the same calculation as the watch list's no-entries rule (`RecordingGaps`), from the ledger start date. Hide amounts (`UserSettings.HideAmounts`): a setting and an eye in the website's top line mask every figure on the website's pages; on the phone an eye that masks every money screen, kept per device; the API and every download carry the real figures, and every export (data download with a README, transactions CSV, report CSV and PDF, year review PDF) carries the personal-data warning. Polish: the web start page keeps what was typed when something is refused and takes several new investments and people; the phone full form has the "outside the usual arrangement" switch and the intent suggestion and keeps what was typed; repayments on the People page keep what was typed. All new tables are in the data download (format version 10) and removed on closing. Migration `CaptureAndPolish`. API: `api/v1/recurring` (+ `pending`, `{id}/confirm`, `{id}/skip`), `api/v1/imports` (+ `upload`, `paste`, `{id}/mapping`, `{id}/rows/{rowId}`, `{id}/post`, `{id}/balances`), `api/v1/rules`, `GET api/v1/transactions/{id}/history`, `POST api/v1/transactions/{id}/undo`, `PUT api/v1/settings/hide-amounts`, `PlanMonthResponse.Unrecorded`. The navigation and Home redesign is in the UX plan |
| 9 Optional | Built | household sharing (4.15, 4.17): an owner invites a partner by email (Settings › Sharing on the website, Settings › Sharing on the phone); the partner accepts with their own account and sees a read-only "Shared household" page (People › Shared household on the website, More › Shared household on the phone): the running cycle's shared lines (planned, spent, left, status, where the money went), shared goals with progress, spending per member on the shared lines, allowance limits and, when switched on, habit limits with who set them and when. `HouseholdShares` (token stored as a SHA-256 hash, used once, 7 days, email must match; up to 5 open shares), `PlanLines.Visibility` and `.IsPrivateAllowance`, `SavingsGoals.Visibility` (Private by default), `Categories.LimitSetAt`, `UserSettings.ShareHabitLimits`. The global filters are untouched: only `SharedHouseholdService` reads another person's rows, with an explicit owner id and the Shared filter, through an active share (see ARCHITECTURE.md). Revoke and leave; closing either account ends the share; the data download (format version 11) lists shares without tokens. Advanced insights: `InsightsService` over whole cycles or months (up to 12): group share drift over 6+ periods with a plain sentence, the five biggest category changes against the period before, and month-of-year patterns once there is a year (estimates); web Activity › Insights, phone More › Insights, and the `insights` report (twenty-three reports). The Android plan widget (`PlanWidget`, RemoteViews): left to spend, the verdict and days left from cached data, refreshed when the app loads the plan or dashboard and every 30 minutes, "Hidden" with hide amounts on, a tap opens the Plan page. Migration `HouseholdSharing`. API: `GET api/v1/sharing`, `POST api/v1/sharing/invite`, `POST api/v1/sharing/{id}/revoke`, `PUT api/v1/sharing/lines/{lineId}`, `/goals/{goalId}`, `/habits`, `POST api/v1/sharing/accept`, `GET api/v1/shared`, `GET api/v1/shared/{shareId}`, `POST api/v1/shared/{shareId}/leave`, `GET api/v1/insights` (`ApiSharingTests`, `SharingPagesTests`, `InsightsTests`). Not built: agreeing or commenting on limits; the partner sees only the running cycle. |

**4.19 (money coming in, for everyone) is built** with 4.18: each income has a kind (`PlanIncomes.Kind`: job, business, casual, allowance, support, benefit, investment, other; employer incomes became job), how often (weekly ×52/12, fortnightly ×26/12, monthly, quarterly, yearly, irregular) and a lowest usual amount, counted instead of the expected amount when the income is counted on (irregular is never counted on); how sure defaults from the kind; a "Your money coming in" summary marking each source Counted or Extra; a learner template for an allowance; the business help text. Older apps keep sending `Frequency` and keep the stored kind, how often and lowest amount. API: `GET api/v1/plans/income-kinds`, `POST api/v1/plans/templates/learner`. There is no onboarding flow.

**4.20 (tips and saving advice) is built** with Phase 7, and so is the intent tag (4.3). The web screens for sign in and the new navigation are covered in the UX plan, not here.
Scope: web app, API, shared contracts and the mobile app.

---

## 1. Purpose

MyFinances records money well. It does not yet answer the questions a
person actually asks about their money:

1. **Where is my money coming from, and where is it going?**
2. **Am I on plan this month, and if not, what does it cost me?**
3. **How much do I save each month, how much have I saved so far, and
   when will my goals be funded?**
4. **Who do I owe, and who owes me?**
5. **Is my money working (investments, projects) or leaking?**

The product aim is **honest, quick, kind accountability**: record in
seconds, see the truth at once, and make every spending choice with its
cost in view. The app must never blame, and must never let a person
believe an outside cause explains what the numbers show.

### Design principles

| Principle | What it means in practice |
|---|---|
| **Plan first, then reality** | A month starts with a plan; every screen compares actual to it. |
| **Consequence, not judgement** | Say "this delays your goal by 3 days", not "you overspent". |
| **Allow chosen flexibility** | Some spending (family support, giving) is planned to flex. Flexing is a decision, not a failure. |
| **Source before account** | Accounts are not linked to banks, so who paid or received matters more than which wallet. |
| **Two taps to record** | Capture must stay faster than a notebook or a spreadsheet. |
| **Same numbers everywhere** | One calculation per figure, shared by web, mobile and reports. |
| **Private by default** | The data describes family and relationships. Treat it as sensitive. |

---

## 2. Where the app is today

Observed in the repository (contracts, mobile pages, docs):

- **Accounts** (bank, mobile money, cash, savings, investment). Balances
  are derived from opening balance plus the ledger.
- **Transactions**: income, expense, transfer, debt in/out. Fields are
  date, description, amount, currency, account, category, notes, receipt.
  There is no income source, recipient, project or intent field.
- **Categories**: a flat list, income or expense, with an icon.
- **Budgets** (monthly, quarterly, yearly) with spent, percent and a
  state, plus history per period.
- **Goals** with contributions and progress.
- **Debts** in both directions (I owe, owed to me), with payments,
  interest, due dates and overdue state. They are listed per debt, not
  per person.
- **Bills** with reminders, **assets and liabilities** with valuations
  over time, and **net worth**.
- **Exchange rates** (with a reporting rate stored on each transaction).
- **Reports** (ten), exportable to CSV and PDF.
- **Mobile**: quick add with number pad, offline queue with idempotent
  client ids, home-screen widget, PIN and biometric lock, reminders,
  self-update.
- **Dashboard**: balance, income, expenses, net worth with change vs the
  previous period, spending doughnut, recent items, budgets, goals, bills.

### What is missing, in one line each

- No "who" on a transaction, so no totals by source or recipient.
- No monthly plan with expected income, so no "is my plan ok?".
- No link between overspending and the date a goal is reached.
- Categories cannot be grouped into headline buckets.
- No allowance with agreed terms for family support and giving.
- No per-person view of what you owe or are owed.
- No projects, so large builds and investments cannot collect their costs.
- No recurring income or recurring entries.
- No year-end review, no watch list, no intent tag.
- No way to bring in existing spreadsheets or statements.

---

## 3. Needs gathered so far

IDs are used in the roadmap and tests.

| ID | Need |
|---|---|
| N1 | Categorise every income and deduction; know where money comes from and goes. |
| N2 | Record family support ("black tax") in real time, from quick add. |
| N3 | See at year end how much went where, including spending that had no real reason. |
| N4 | Track people I owe and people who owe me, with a clear net position. |
| N5 | Source of income matters more than which account holds it. |
| N6 | Define a monthly income and a monthly plan; compare with actual; see if the plan is ok. |
| N7 | Move budget between areas when one runs over and another runs under. |
| N8 | Know take-home salary, monthly saving, and total saved so far. |
| N9 | Giving (church and close relatives) as a planned share of income. |
| N10 | Family support has an accepted allowance that may stretch, on agreed terms. |
| N11 | Ordered savings goals with a projected finish date. |
| N12 | Track investments, including a build or land project that collects its costs. |
| N13 | A "things to watch" list. |
| N14 | A tone that supports taking responsibility. |
| N15 | Better UI/UX throughout. |
| N16 | Several income sources, each possibly with its own small plan. |
| N17 | Know **who in the household spent** each amount, so overspending by anyone (including the account holder) is visible. |
| N18 | Name **habit spending** (alcohol, tobacco, betting, takeaways) as its own tracked categories with limits, not hidden inside "misc". |
| N19 | **Start from an existing position**: opening balances, an amount already saved (for example in an emergency fund), people owed, with history optional. |
| N21 | **Built for everyone**: employed people, business owners, freelancers, school and university learners on an allowance, people helped by relatives, pensioners. No salary or payday is assumed. |
| N22 | **Saving advice**: tell me how much to save for my situation and help me save more, kindly, with my own numbers, never as a lecture. |
| N20 | When spending goes past the plan, **record what covered it** (another line, emergency fund, savings, next month) so overspend is visible and savings are never drained silently. |

### Needs that are easy to overlook

| ID | Need | Why it matters |
|---|---|---|
| O1 | **Pay cycle, not calendar month.** | Salary often lands on a set day; a month that runs payday to payday is truer. |
| O2 | **Irregular and yearly costs** (school fees, insurance, funeral cover, festive season, repairs). | They wreck monthly plans unless money is set aside each month (sinking funds). |
| O3 | **Emergency fund** as a first-class goal, ahead of other goals. | Family emergencies are exactly what causes overspending. |
| O4 | **Child and household costs** as their own bucket. | Their cost grows and is a large, stable share of spending. |
| O5 | **Currency volatility.** | In an unstable currency, plan in the stable one and show the other at the rate of each transaction's date. |
| O6 | **Cash and mobile-money reality.** | Much spending is small and fast; capture must keep up, and unrecorded days must be visible. |
| O7 | **Import from existing records.** | People already keep spreadsheets or statements; retyping is the main reason apps get abandoned. |
| O8 | **Undo and edit history.** | Quick entry causes mistakes; fixing them must be easy and safe. |
| O9 | **Privacy of relationships.** | Names and amounts about relatives are sensitive; the lock, backups and exports must reflect that. |
| O10 | **Shared household view (optional).** | A partner may need to see the plan without seeing everything. |
| O11 | **Inflation and cost drift.** | A plan set once goes stale; the app should prompt a review. |
| O12 | **Income that varies.** | Bonuses, allowances and side income should be planned conservatively. |
| O13 | **Goal changes of mind.** | Targets move; the app needs pause, reorder and re-target without losing history. |
| O14 | **Data safety.** | Backup, export and account closure must be clear and tested. |
| O15 | **Low-data use.** | Offline-first and small payloads for patchy connections. |

---

## 4. Feature design

### 4.1 Counterparties: the "who" (N1, N2, N3, N4, N5)

A **counterparty** is any person or organisation money comes from or goes
to: an employer, a client, a relative, a church, a shop, a landlord.

- New table `Counterparties`: `Id`, `Name`, `Kind` (Person, Employer,
  Organisation, Merchant), `Relationship` (optional free text or a short
  list: family, friend, church, work), `IsActive`, `Notes`.
- `Transactions.CounterpartyId` (nullable). Income has a source;
  expenses have a recipient.
- **Debts** use the same counterparty instead of a free-text name, so
  debts and transactions line up per person.
- **Quick add** shows recent counterparties as chips. The first chip row
  is the person or source; the category follows.
- Merge and rename counterparties (people get entered twice).
- Reports: income by source, spending by recipient, per month and per year.

### 4.2 Category groups: headline buckets (N1, N3)

- Each category belongs to one **group**: Needs, Household and children,
  Giving, Family support, Wants, Savings and investing, Debt repayment,
  Other. Groups are a fixed list; categories stay editable.
- Reports and the dashboard show groups first, categories on tap.
- A **share of spending** per group over time shows drift ("wants grew
  from a fifth to a third").

### 4.3 Intent tag (N3, N14)

- Optional per transaction: **Planned**, **Unplanned**, **Impulse**.
- One tap in quick add, skippable, remembered per category (groceries
  default to planned, snacks to impulse, and so on).
- Used only in reviews: "how much of what I spent was not planned".
- Never required, never scolds.

### 4.4 The monthly plan (N6, N8, N9, N16, O1, O12)

A plan answers: expected income, planned lines, planned saving.

**Entities**

- `Plans`: `Id`, `Name`, `EffectiveFrom`, `PayDay` (day of month the cycle
  starts, default 1), `Currency` (the plan currency).
- `PlanIncomes`: `PlanId`, `CounterpartyId` (the source), `ExpectedAmount`,
  `Currency`, `Frequency`, `IsGuaranteed` (false for variable or bonus
  income).
- `PlanLines`: `PlanId`, `Group` and/or `CategoryId`, `Mode` (Percent of
  take-home or Fixed), `Value`, `Currency`, `Rollover` (carry unspent to
  the next cycle), `Ceiling` (the "may stretch to" limit; see 4.5).
- A source can have a **mini-plan** (its own lines and remaining balance)
  in addition to the main plan. The dashboard rolls both up.

**Rules**

- Planned saving = expected guaranteed income − sum of planned lines.
  It is calculated, never typed.
- Percent lines are a share of expected take-home of the chosen source.
- Variable income is **not** counted in planned saving. When it
  arrives, the app offers to allocate it (to a goal, a sinking fund, or
  the buffer).
- Plans have effective dates, so changing next month's plan never
  rewrites last month's.
- Existing budgets are migrated into plan lines (see section 6) rather
  than kept as a parallel system.

### 4.5 Allowances and terms (N2, N9, N10)

Family support and giving flex. The plan should say so honestly.

- A line can be an **allowance**: a planned amount plus a **ceiling**.
  Spending between the plan and the ceiling is shown as "stretch", not
  "overspent". Above the ceiling it is shown as over.
- **Standing arrangements** per counterparty: an agreed amount and
  frequency ("a set amount monthly", "paid in term", "case by case from
  the buffer") and a short note.
- **Giving** is a group with sub-lines (for example church and relatives)
  under one share of income. Each gift records who received it.
- Requests outside the standing arrangements are recorded as such, with
  the recipient, so the year-end view shows the real total per person.
- Every stretch shows its cost (4.7), so the decision is informed. The
  app records the decision; it does not forbid it.

### 4.6 Plan vs actual and "is my plan ok?" (N6, N7, N13)

**Month view** (the default home screen of the app):

- Income: expected, received, still expected.
- Each plan line: planned, spent, left, projected to month end.
- Saving: planned, on track (projected), actual so far.
- A plain-language verdict at the top, built from the numbers:
  *On track*, *At risk*, or *Off plan*, with the one or two reasons.

**Projection method**

- Fixed lines (rent, subscriptions): projection is the planned amount
  once it is paid or due.
- Variable lines (groceries, fuel): spent so far ÷ fraction of the cycle
  elapsed, capped to avoid wild early-month extrapolation (use a minimum
  of a quarter of the cycle before projecting).
- Lumpy lines (repairs, gifts): no projection; show spent against plan.

**Rebalancing**

- When a line is projected over and another is projected under, the app
  offers to move the unused amount across. The move creates a plan
  adjustment for that cycle only, with the original kept for the review.
- Rebalancing is blocked from lowering saving unless the user confirms,
  and the confirmation shows the saving impact.

### 4.7 Savings and goal timelines (N8, N11, O3, O13)

- A **Savings** screen shows: saving rate (saved ÷ income received) for
  this cycle, saved this cycle, this year and in total, and a 12-month
  trend of the rate.
- "Saved so far" counts goals, savings accounts and investments, with a
  breakdown so nothing is counted twice.
- **Goals are ordered.** The first goal receives planned saving until it
  is funded, then the next. Goals can be paused, reordered or re-targeted;
  history is kept.
- The **emergency fund** is a goal type that sits first by default and
  has a target of a few months of essential spending, calculated from the
  plan.
- **Two projected dates per goal**:
  - *Plan date*: remaining ÷ planned monthly saving.
  - *Pace date*: remaining ÷ average actual monthly saving over the last
    three cycles.
- **Cost of a choice**: for any amount X spent beyond plan, delay ≈
  X ÷ monthly saving. The app shows this in days on the transaction
  confirmation, on the month view and in the review.
- Pay yourself first: saving is a **planned transfer on payday**, recorded
  like a bill, so it is moved before it can be spent.

### 4.8 Sinking funds and irregular costs (O2, O11)

- A **sinking fund** is a goal with a due date and a monthly set-aside
  worked out automatically (amount ÷ months left).
- Templates for common irregular costs: school fees, insurance, funeral
  cover, festive season, repairs, annual subscriptions, taxes and
  licences.
- Sinking funds appear as plan lines, so the month view includes them.
- A yearly prompt asks the user to review costs that have drifted.

### 4.9 Investments and projects (N12)

**Holdings** (existing)

- Add **cost put in** per holding next to the current valuation, so the
  app shows gain or loss, not only value.
- A **net worth trend** by month.

**Projects** (new)

- `Projects`: `Id`, `Name`, `Budget`, `Currency`, `Status` (Planning,
  Active, Paused, Done), `HoldingId` (optional: the asset the project
  builds).
- `ProjectItems` (optional planning list): `Description`, `PlannedAmount`,
  `Quantity`, `QuantityOnHand`. This models "needed vs already available".
- `Transactions.ProjectId` (nullable): spending is tagged to a project in
  quick add.
- Project screen: budget, spent, left, items needed vs bought, spending by
  category, and the project's total added to the holding's cost basis.
- Reports: money invested per project and per holding over time.

### 4.10 People ledger (N4)

- A **People** screen lists every counterparty with an open debt, one row
  each: *you owe*, *owes you*, or *settled*, with the net in each
  currency. Tap for the full history (loans, repayments, gifts).
- **Lend** and **Borrow** are quick-add types: person, amount, optional
  due date. Repayments are a single tap on the person.
- Totals at the top: total owed to you, total you owe, net.
- Follow-up: due dates, an overdue badge, and a reminder to ask for
  repayment.
- Guard rails: a gentle warning when lending again to someone who still
  owes you, and partial repayments with a note.
- Gifts are not loans. A "gift or loan?" choice appears when the same
  person is a repeated recipient, so unrecorded loans stop hiding as
  gifts.

### 4.11 Watch list (N13)

A short list on the dashboard (at most five), each with a reason and a
one-tap action:

- A line will run out before the cycle ends at the current pace.
- Income is late or lower than planned.
- Saving rate fell two cycles in a row.
- Family support is above its allowance or ceiling.
- Impulse or unplanned spending is growing.
- A debt is overdue (either direction).
- A bill or sinking-fund payment is near and the money is not set aside.
- No entries for several days, so the figures may be incomplete.
- A plan has not been reviewed for a long time.
- A habit category (alcohol, tobacco, betting, takeaways) is above its
  limit, or has grown for several months.
- A household member's personal allowance is used up before the cycle ends.
- One member's spending is a growing share of the household total.

Rules are configurable, each can be muted, and each item shows the
numbers it is based on.

### 4.12 Reviews (N3, N14)

**Monthly review** (at the end of each cycle):

- Plan vs actual per group and line, ranked by difference.
- The three biggest overruns and the saving they cost.
- Planned vs unplanned vs impulse.
- One decision per overrun: raise the plan, hold it, or cut it next month.

**Year-end review**:

- Total in and total out, by source, group, category and recipient.
- Giving and family support per person, per month, with the total.
- What went to debts, investments, projects and saving.
- Months in which each line was over plan.
- Goal progress against the original dates.
- Exportable to PDF; money amounts use the rate of each transaction's
  date.

**Tone**: facts, comparisons and consequences. See the wording guide in
the appendix.

### 4.13 Capture (N2, O6, O7, O8)

- **Quick add**: amount, then source or recipient chip, then category,
  then save. Account defaults to the last used. Intent and project are
  optional chips. Repeat last entry in one tap.
- **Recurring entries**: salary, rent, subscriptions, regular support.
  They appear as pending items to confirm with one tap, never silently
  posted.
- **Import**: CSV and spreadsheet import with column mapping, plus a
  paste-a-statement option for mobile-money and bank text. The app should
  not read SMS in the background; paste or file import avoids a sensitive
  permission. Imported items go to a review queue and are matched to
  counterparties and categories by remembered rules.
- **Rules**: "when the description contains X, set the recipient and
  category". Learned from edits.
- **Undo** after saving, and an **edit history** on each transaction.
- **Unrecorded days** indicator, so gaps are visible.
- **Notes and receipts** stay as they are.

### 4.14 Currency (O5)

- Choose a **plan currency**. Other currencies are converted at the
  rate recorded for each transaction's date (the app already stores a
  reporting rate). A plan never silently uses today's rate for old data.
- A fixed planning rate is allowed for forecasts and is labelled as such.
- Per-currency totals are always available next to the combined figure.
- Missing rates are listed, never guessed (the app already does this for
  budgets and debts).

### 4.15 Household sharing (O10, optional)

- Invite a partner to a **shared plan** with limited visibility: see the
  plan, the shared lines and shared goals, not private entries.
- Per-line visibility: private or shared.
- Off by default. Spender attribution (4.17) works for a single account
  holder first, recording who spent; shared access, where each member
  signs in and sees the same household numbers, is a later phase.

### 4.16 Security and privacy (O9, O14)

- Keep PIN and biometric lock; add **hide amounts** mode for the
  dashboard and widget.
- Counterparty notes and names are covered by the data download and
  account closure.
- Exports and PDFs get a warning that they contain personal relationships.
- Backups are tested; the download of all data stays complete and
  includes the new tables.
- No analytics that include names or amounts.

### 4.17 Who spent it, and habit spending (N17, N18)

Money problems are often a mix of shared costs and personal habits.
The app should show both plainly, for everyone in the household,
including the account holder.

**Spender**

- New table `HouseholdMembers`: `Id`, `Name`, `Role` (account holder,
  partner, child, other), `IsActive`.
- `Transactions.SpenderId` (nullable). Quick add shows member chips
  (defaulting to the account holder) so "who spent this" is one tap.
- Reports: spending by member, by member and group, and by member over
  time.
- Each member can have a **personal allowance**: a planned amount for
  their own spending (for example a monthly "own money" line). It works
  like any plan line, with a ceiling and stretch status. The account
  holder gets one too, with the same rules.

**Habit categories**

- A category can be flagged as a **habit** (alcohol, tobacco, betting,
  takeaways, airtime and data). Habit categories have a monthly limit
  and show in their own card, not buried in "Other".
- Habit totals appear per month and per year, with the cost in goal
  days (4.7) and the yearly total ("this habit cost the same as ...").
- Habits can be tracked by member, so it is clear whose spending it is
  and nobody is guessed at.
- A habit limit can also be a goal in reverse: "reduce by a set amount
  each month", with a trend line.

**Ground rules (so this strengthens the household, not damages it)**

- **Transparency**: every member who is tracked can see the same
  household numbers, including their own and everyone else's totals.
  The app does not support secret tracking of another adult.
- **Agree the limits together**: personal allowances and habit limits
  are set in a shared plan screen and show who set them and when.
- **Facts about spending, not about people**: screens say "alcohol spending
  was above its limit this month", never "X is a drunk" or "X is wasting
  money".
- **Equal treatment**: the account holder's own spending is shown with
  the same detail and the same limits.
- **Missing entries**: if a member's spending is not being recorded, the
  watch list says the numbers may be incomplete rather than assuming a
  low figure.
- Entries can be marked **private** by their owner only when the
  household has agreed a private allowance, so a personal line stays a
  single total instead of a list.

### 4.18 Starting position, and what covered an overspend (N19, N20)

**Starting from a spreadsheet or from nothing (N19).** Nobody should have
to re-enter a life of records to begin. The app starts from *today's
position*, with history optional.

- **Opening position**, all optional and all editable later:
  - Balance of each account, as of a chosen date.
  - "Already saved" for each goal, including the emergency fund (for
    example 10,000 already set aside), with where it is held.
  - Investments: current value and, if known, the amount put in.
  - People: who owes you and whom you owe, with amounts and dates.
- **Earmarks.** Money in a savings account can be earmarked to goals
  (6,000 emergency fund, 4,000 car). The earmarks never total more than the
  balance, and what is left over is shown as "not set aside".
- **Ledger start date.** Saving rate, totals and goal pace count from the
  start date, so old months that were never recorded do not drag the
  figures down. Imported history, if any, sits before the start date and
  is used for trends and the year-end review.
- **Import** recognises a *balances* sheet as well as a *transactions*
  sheet and offers each as its own step: "Use these as my starting
  balances" and "Import these as history". Nothing is saved until reviewed.

**Where the money came from when we go past the plan (N20).** Spending
more than a line allows is sometimes a real choice or a real emergency.
Pretending it did not happen, or letting it quietly shrink savings, is
what hides the truth. So every overspend can say what covered it.

- When an entry pushes a line past its ceiling (or past its plan, if it
  has no ceiling), the confirmation asks one question: **"Cover the extra
  50 from:"** with chips:
  - *Another line* (shows lines with room, such as the buffer),
  - *Emergency fund*,
  - *A savings goal* (any goal with a balance),
  - *Next month's plan* (borrowed from the next cycle),
  - *Leave it over* (no cover; the line simply shows over).
- Choosing a source records a **drawdown**: a link between the entry and the
  goal or line that paid for it. For a goal this also records a withdrawal
  from its earmark, so balances stay true.
- The month view says it in plain words: "Groceries is 50 over. Covered
  from the emergency fund." The verdict stays honest: **On track, with 50
  drawn from savings**, not a quiet "On track".
- Goal screens show each drawdown with its date, reason and entry, and the
  goal's dates move (a withdrawal pushes the date out; see 7).
- The emergency fund shows **months of cover** (balance ÷ planned monthly
  essentials) and falls visibly when it is used. Drawdowns never block an
  entry; they only make it visible.
- The watch list adds: *"Savings were used to cover spending 3 months in a
  row"*, *"Emergency fund is below 3 months of cover"*, *"Drawdowns this
  year total X"*.
- Wording stays factual and kind: "Covered from savings" and what it did to
  the goal date, never "you overspent again".
- A drawdown can be repaid later ("Put 50 back"), which restores the
  goal and clears the flag.

### 4.19 Money coming in, for everyone (N21)

The app is for anyone who handles money, so "income" never means "salary".
The first question is where the money comes from, not how much a month.

**Kinds of source** (a `Kind` on each income, chosen from cards in
onboarding and editable later; several can be used at once):

| Kind | Typical person | What we ask | Counts in planned saving? |
|---|---|---|---|
| Job | Employee | Take-home pay, who pays, how often, payday | Yes, when "I can count on it" |
| Own business | Owner, trader, farmer | What I pay myself (the draw), lowest usual month | The draw, yes, when steady |
| Side work or gigs | Freelancer, casual worker | A typical month | No by default (comes and goes) |
| Pocket money or allowance | School or university learner | Amount, who gives it, weekly or monthly or whenever | Yes, when regular |
| Help from family or friends | Anyone supported | Optional typical amount | No (arrives as extra) |
| Grant, bursary, pension or benefit | Learner, retiree | Amount, payer, dates | Yes, when regular |
| Rent, interest or investments | Anyone | Amount, how often | When regular |
| Other | Anyone | Free text | By the certainty setting |

**Rules**

- **How sure** is one choice per source: "I can count on it" (guaranteed)
  or "It comes and goes". Only guaranteed income is counted in planned
  saving; the rest is shown as extra when it arrives, and the app offers
  to allocate it (goal, buffer, or spending).
- **Frequency**: weekly, every two weeks, monthly, or whenever. The plan
  is monthly, so weekly counts as 52 ÷ 12 (about 4.3) weeks a month and
  every two weeks as 26 ÷ 12. "Whenever" has no expected amount; entries
  are recorded as they arrive.
- **Cycle start** defaults to the payday for a job and to the 1st of the
  month for everyone else. It can be changed in settings.
- **Business owners** keep business money and personal money apart. What
  the owner takes out is personal income. Sales and business costs can be
  tracked as a project (4.9), and moving money from the business to the
  owner is a transfer, so it is neither counted twice nor lost.
- **Learners** get plain words, small default amounts and templates
  (data and airtime, transport, lunch and snacks, supplies, fun, a saving
  jar). Costs paid by someone else, such as fees, are not counted unless
  the learner chooses to track them.
- **Gifts and support** are recorded with who they came from, like any
  income source, so a relative's help shows in "where the money came
  from" without being treated as a guaranteed salary.
- **Age**: the age at which a person may hold an account differs by
  country. Check the terms and the sign-in rules with the business before
  launch, and add a plain line in onboarding for learners (for example,
  "Ask a parent or guardian if you are under the age in your country").

**Data**: `PlanIncomes.Kind` (Job, Business, Casual, Allowance, Support,
Benefit, Investment, Other), `.Frequency` (Weekly, Fortnightly, Monthly,
Irregular), `.IsGuaranteed`, `.CounterpartyId`, `.LowestUsualAmount`.

**Several sources.** A person can add any number of sources (a job and side
work and an allowance from family). Onboarding step 2 ends with a "Your money
coming in" summary where each source is marked Counted or Extra, and
"Add another source" is on every source form and in Plan. Only counted money
sets the plan; extra money is shown separately and goes to the windfall split.

### 4.20 Tips and saving advice (N22)

**Need.** "Tell me how much I should be saving, and help me save more, in a way
that fits my situation, without lecturing."

**Design.**
- One tip at a time on Home, at most one a week. Each tip shows its reason with
  the person's own numbers and offers one action. "Not now" hides it for a
  month; "Don't show this kind" mutes it. Tips wait for enough data (three
  entries, about a month).
- Tone: kind and neutral. No scolding, no streak guilt, no comparison with
  other people unless the person turns it on.
- General guidance only, not personal financial advice. The line is in Settings
  and on every tip sheet.

**Suggested saving by situation** (starting points the person can change, with
the reasoning shown; widely used rules of thumb, such as about 50% needs, 30%
wants and 20% saving):

| Situation | Starting point | Common aim | Emergency fund |
|---|---|---|---|
| Job, regular pay | 10% | 20% | 3 months of essentials (6 with dependants or one income) |
| Own business, income varies | 10% of the lowest month | 20 to 30% in good months | 6 months of personal essentials |
| Side work or gigs | 20% of each payment | 30% | Counted on the steady part only |
| Learner on an allowance | 10% | 20% | About 4 weeks of spending |
| Supported by family | A small regular amount | 5 to 10% | 1 month of spending |
| Pension or fixed benefit | Keep a buffer rather than a rate | 1 to 3 months of bills in reserve | 3 months of essentials |

**Features.** A saving-rate benchmark meter (the person's rate against the
starting point and aim); a "What if I saved more?" slider that shows the effect
on goal dates and where the money could come from, changing nothing until
Apply; a windfall split when extra money arrives (suggested split, editable);
"pay yourself first" on payday. Localised later, since cost of living and
unstable currencies change what is sensible.

**Data**: `Tips` (kind, shownAt, snoozedUntil, muted), `Settings.TipsEnabled`.

---

## 5. UI and UX

### 5.1 Navigation

- Tabs: **Home** (month view), **Add**, **Plan**, **People**, **More**.
- Move holdings, projects, exchange rates, categories and settings under
  More.
- The "+" button is always reachable and stays the fastest path.

### 5.2 Home screen

- First screen answers three questions without scrolling:
  1. *How am I doing this cycle?* (verdict and left to spend)
  2. *What needs attention?* (watch list, up to five items)
  3. *What changed since last time?* (recent entries)
- Lead with **left to spend this cycle**, then total balance.
- Plan lines as compact rows with progress bars (green, amber, red).
- Cycle selector at the top for looking back.

### 5.3 Visual language

- Colour carries one meaning each: green money in, neutral money out,
  amber stretching, red over plan or an error, indigo saving, cyan a move
  between accounts; copper is kept for the "+" button only. Icons are
  one line-icon family, never emoji. Never rely on colour alone: add
  icons or text. The
  full look is in `docs/style-direction/MyFinances-Style-Direction.html`
  and the rollout in `docs/UX-IMPROVEMENT-PLAN.md`.
- Large tap targets, numbers aligned for scanning, thousands separators,
  right-aligned amounts.
- Skeleton loaders (already used) everywhere; no spinner-only screens.

### 5.4 Empty states and onboarding

- Onboarding asks: income sources, payday, a few fixed costs, one or two
  goals, then creates the first plan. Skippable.
- Empty states explain the benefit and offer one button.
- Import from a spreadsheet as an onboarding option.

### 5.5 Forms

- Defaults from history; the form should rarely need a keyboard.
- Inline validation, no lost data on error, clear currency selection.
- Amount field uses the app's number pad everywhere, not only in quick add.

### 5.6 Feedback

- After saving, show the effect: *left in groceries*, or *delays the first
  goal by 3 days*, with an undo.
- Gentle haptics and a short confirmation; no modal for routine saves.

### 5.7 Accessibility and inclusion

- Dynamic text sizes, high-contrast theme, screen-reader labels on every
  chart (a table fallback for each chart), and plain language.
- Language options: keep copy short and translatable; avoid idioms.

### 5.8 Performance and low data (O15)

- Offline-first remains. Sync sends small deltas.
- Charts and reports compute on the server with cached summaries per
  cycle; the app shows cached values immediately and refreshes quietly.

---

## 6. Data model changes (summary)

All changes are **additive and nullable** so older app versions keep
working while the app updates itself.

| Change | Type |
|---|---|
| `Counterparties` table | new |
| `Transactions.CounterpartyId`, `.ProjectId`, `.Intent`, `.SpenderId` | new nullable columns |
| `HouseholdMembers` table | new |
| `Categories.IsHabit`, `Categories.MonthlyLimit` | new columns |
| `PlanLines.MemberId` (personal allowance) | new nullable column |
| `Debts.CounterpartyId` (keep `Counterparty` text for old rows) | new column |
| `Categories.Group` | new column, default derived from the name |
| `Plans`, `PlanIncomes`, `PlanLines`, `PlanAdjustments` | new |
| `Goals.Order`, `.Kind` (Standard, Emergency, SinkingFund), `.DueDate` | new columns |
| `Goals.OpeningAmount`, `.OpeningAsOf`, `Accounts.OpeningAsOf` | new columns (starting position) |
| `GoalEarmarks` (goal, account, amount) | new |
| `Ledger.StartDate` (per user) | new setting |
| `Transactions.CoveredBy` (None, Line, Goal, NextCycle), `.CoveredByGoalId`, `.CoveredByLineId`, `.CoveredAmount` | new nullable columns |
| `GoalMovements` (goal, date, amount, kind: Deposit, Withdrawal, Repayment, entry link) | new |
| `Projects`, `ProjectItems` | new |
| `Holdings.CostBasis` or contributions list | new |
| `RecurringEntries` | new |
| `ImportBatches`, `ImportRows`, `MatchRules` | new |
| `WatchSettings` (per rule on/off and thresholds) | new |

**Migration of existing data**

- Create a counterparty for each distinct debt counterparty and link it.
- Convert existing budgets into plan lines for the current cycle; keep
  old budget history readable.
- Assign category groups by name with a one-time review screen so the
  user can correct them.
- Leave `CounterpartyId` empty on old transactions; offer a one-tap
  "fill from description" tool.

**Contracts**

- Extend `TransactionRequest` and `TransactionResponse` with the new
  optional fields (`CounterpartyId`, `ProjectId`, `Intent`).
- New records: `PlanResponse`, `PlanMonthResponse` (the month view),
  `CounterpartyResponse`, `PersonLedgerResponse`, `ProjectResponse`,
  `WatchItemResponse`, `ReviewResponse`.
- The mobile **outbox** and **sync engine** must carry the new fields and
  keep `ClientId` idempotency.
- The shared Contracts project stays the single source for both sides.

---

## 7. Calculation rules

Every figure below is computed once on the server and reused by web,
mobile and reports.

| Figure | Rule |
|---|---|
| Planned saving | expected guaranteed income − Σ planned lines |
| Percent line | percent × expected take-home of its source |
| Left to spend | Σ planned line amounts not yet spent (never below zero), plus unallocated income |
| Line projection | fixed: planned once due or paid; variable: spent ÷ elapsed fraction of cycle (after a quarter of the cycle); lumpy: none |
| Line status | on track ≤ plan; stretch > plan and ≤ ceiling; over > ceiling (or > plan when no ceiling) |
| Saving rate | saved this cycle ÷ income received this cycle |
| Plan goal date | remaining ÷ planned monthly saving |
| Pace goal date | remaining ÷ average of the last three cycles' actual saving |
| Cost of extra spend X | X ÷ monthly saving, shown in days |
| Net with a person | Σ owed to me − Σ I owe, per currency |
| Plan currency conversion | amount × rate on the transaction date; missing rates listed, never guessed |
| Emergency fund target | months of cover × planned essential spending (needs, household, debt repayment) |
| Months of cover | emergency fund balance ÷ planned monthly essentials |
| Net saving | planned or actual saving minus drawdowns (and plus repayments) in the cycle |
| Saved so far | Σ goal balances (earmarks) plus unearmarked savings, from the start date, drawdowns deducted |
| Drawdown effect | goal date moves by amount ÷ monthly saving (shown in days or weeks) |
| Uncovered overspend | line spent minus ceiling minus the drawdowns assigned to it |

Edge cases to define and test: zero or negative saving (dates show
"not reachable at this pace"), income in several currencies, a cycle
that crosses a month end, rounding to the currency's minor unit, and
variable income received late.

---

## 8. Roadmap

Each phase is releasable on its own.

### Phase 1: Know the "who" and the groups
- Counterparties, `CounterpartyId` on transactions, quick-add chips.
- Category groups with the one-time review screen.
- Income by source and spending by recipient reports.
- Household members, the spender chip in quick add, habit categories with
  limits, and spending by member (see 4.17).
- **Done when**: any entry can be saved with a source or recipient in two
  taps, and both reports match the ledger to the cent.

### Phase 2: The monthly plan
- Plans, incomes, lines (percent or fixed), pay cycle.
- Month view with planned, spent, left, projected, verdict.
- Budget migration.
- **Done when**: a plan with percent and fixed lines produces the
  calculated saving, and the month view matches the ledger.

### Phase 3: Allowances, giving and rebalancing
- Ceilings, standing arrangements, giving sub-lines.
- Move-between-lines with a saving-impact confirmation.
- **Done when**: stretching a line is shown as stretch, and every stretch
  shows its saving cost.

### Phase 4: Savings and goal timelines
- Savings screen, ordered goals, plan and pace dates, cost-of-choice in
  days, emergency fund, sinking funds, payday transfer.
- Starting position (opening balances, "already saved", earmarks, ledger
  start date) and the "covered from" choice with drawdowns (4.18).
- **Done when**: changing planned saving or spending beyond plan moves
  the goal dates immediately, and totals do not double count.

### Phase 5: People ledger
- People screen, lend and borrow in quick add, follow-ups, gift-or-loan
  prompt.
- **Done when**: a person with several debts shows one net position per
  currency, and repayments update it.

### Phase 6: Projects and investments
- Projects with items and budget, project tag in quick add, holding cost
  basis and gain or loss, net worth trend.
- **Done when**: a project's spending rolls into its holding's cost.

### Phase 7: Watch list and reviews
- Watch rules, monthly review, year-end review and PDF, intent tag.
- **Done when**: the year-end review totals reconcile with the ledger and
  the PDF shows the same figures.

### Phase 8: Capture and polish
- Recurring entries, imports with rules, undo and history, unrecorded-day
  indicator, hide-amounts mode.
- Navigation and home-screen redesign if not already done (it can start
  earlier, alongside Phase 2).

### Phase 9: Optional
- Household sharing, advanced insights, widgets for plan status.

---

## 9. Testing

The repository already has API tests per area (budgets, debts, goals,
holdings, reports, settings). Extend that pattern:

- **Calculation tests** with fixed inputs and expected outputs for every
  rule in section 7, including the edge cases listed there.
- **Reconciliation tests**: reports, month view and year-end totals equal
  the ledger sum for the same filter.
- **Migration tests**: old budgets and debts convert, old transactions
  still read, older mobile clients still sync.
- **Offline tests**: new fields survive the outbox and are applied once
  (idempotent by `ClientId`).
- **Currency tests**: history converts at the transaction-date rate, and
  missing rates are listed.
- **Privacy tests**: users see only their own records; exports and
  account closure include and remove the new tables.
- **UX checks**: quick add completes in the target number of taps, and
  accessibility labels exist for every chart.

---

## 10. How we will know it works

| Measure | Target direction |
|---|---|
| Time to record an entry | under 10 seconds from opening |
| Share of entries with a source or recipient | rising toward nearly all |
| Share of cycles with a plan | most active users |
| Cycles where the user acts on an overrun (rebalance, raise or cut) | rising |
| Gap between plan saving and actual saving | narrowing |
| Unrecorded days per month | falling |
| Weekly use of the home screen | steady or rising |
| Crash-free sessions, sync success | high and stable |

These should be measured without personal data (counts and timings only).

---

## 11. Risks and open questions

| Item | Note |
|---|---|
| **Complexity creep** | The plan can become heavy. Keep a simple default (income, a few lines, saving) and hide advanced options. |
| **Budget vs plan overlap** | Decide whether plan lines replace budgets entirely. Recommended: yes, with migration. |
| **Shame and avoidance** | A harsh tone makes people stop recording. Follow the wording guide and let people mute watch items. |
| **Incomplete data** | Projections lie if entries are missing. Show the unrecorded-days warning near every projection. |
| **Estimates presented as facts** | Label pace dates and projections as estimates, with the assumption shown. |
| **Counterparty duplicates** | Provide merge, and suggest matches while typing. |
| **Sensitive data** | Treat names of relatives as personal data in storage, logs and support. |
| **Import quality** | Always review before posting; never post imported rows automatically. |
| **Multi-currency confusion** | Always show the currency with the number; avoid one combined total without its rate. |
| **Open question** | Should giving be counted as an expense group or as its own section on reports? |
| **Open question** | Should goals ever draw from a savings account balance automatically, or only from recorded transfers? |
| **Open question** | Is household sharing wanted, and what must remain private? |

---

## Appendix A: Wording guide

Aim: clear, factual, kind, and focused on the next decision.

| Instead of | Say |
|---|---|
| "You overspent." | "Groceries are 20% above plan this cycle." |
| "Bad month." | "Saving was below plan. The main cause was X." |
| "You wasted money on snacks." | "Impulse spending was a quarter of this month's spending." |
| "Your family took your money." | "Family support was above its allowance by an amount that delays your first goal by 3 days." |
| "Goal failed." | "At this pace both goals are reached in 24 months, not 21." |
| "Your wife is spending too much." | "Personal spending for Member B was 40 above its agreed allowance this cycle." |
| "You are wasting money on beer and cigarettes." | "Alcohol and tobacco came to 90 this month against a limit of 40. Over a year that is 1,080." |
| "Stop spending." | "Want to move some of the unused transport budget to groceries?" |

Principles: name the number, name the cost, offer a choice, and never
assign blame to people or circumstances. The app shows what happened and
what it costs; the person decides.

## Appendix B: Glossary

- **Cycle**: the period from one payday to the next.
- **Plan line**: a planned amount (fixed or a percent) for a category or group.
- **Allowance**: a plan line with a ceiling it may stretch to.
- **Counterparty**: a person or organisation money comes from or goes to.
- **Sinking fund**: money set aside monthly for a known future cost.
- **Pace date**: a goal's finish date based on actual recent saving.

## Appendix C: Worked example (invented figures)

All names and amounts below are made up to show how the rules in
section 7 behave. They describe no real person.

### The plan

Take-home pay from one job: **1,500** per month. (The same plan works for a business owner paying themselves, a learner on an allowance, or someone helped by relatives: only the source changes, see 4.19.)

| Line | Mode | Planned |
|---|---|---|
| Giving (church and relatives), 10% | percent | 150 |
| Rent | fixed | 250 |
| Groceries | fixed | 120 |
| Utilities | fixed | 40 |
| Transport and fuel | fixed | 80 |
| Child and household | fixed | 90 |
| Buffer | fixed | 100 |
| Family support (ceiling 160) | allowance | 100 |
| **Total planned lines** | | **930** |

Planned saving = 1,500 − 930 = **570 per month**.

### Goals, in order

| Order | Goal | Target | Plan date |
|---|---|---|---|
| 1 | Goal A | 3,000 | 3,000 ÷ 570 ≈ 5.3 months |
| 2 | Goal B | 9,000 | 9,000 ÷ 570 ≈ 15.8 months, so about 21.1 months from now |

### Mid-cycle projection

On day 10 of a 30-day cycle, groceries spent is 50.

- Elapsed fraction = 10 ÷ 30 ≈ 0.33 (over a quarter, so a projection is allowed).
- Projected = 50 ÷ 0.33 ≈ 150, against 120 planned: **25% over**.
- The month view shows amber, and the watch list offers to move 30
  from the unused buffer.

### A stretch and its cost

Family support reaches its ceiling of 160, which is 60 above plan but
not over the ceiling, so it shows as **stretch**, not over.

- Cost = 60 ÷ 570 ≈ 0.105 months ≈ **3 days** later for the goals.
- The confirmation reads: "Family support is 60 above plan. This delays
  your first goal by about 3 days."

### Plan date vs pace date

If the last three cycles saved an average of 500:

- Goal A pace date = 3,000 ÷ 500 = 6.0 months (plan said 5.3).
- Both goals pace date = 12,000 ÷ 500 = **24 months** (plan said 21).
- The Savings screen shows both dates and the 3-month gap.

### People ledger

| Person | Owes you | You owe | Net |
|---|---|---|---|
| Person A | 200 | 0 | +200 |
| Person B | 0 | 80 | −80 |
| **Totals** | 200 | 80 | **+120** |

### Year-end snapshot (shape only)

| Group | Planned for the year | Actual | Over or under |
|---|---|---|---|
| Giving | 1,800 | 1,950 | +150 |
| Family support | 1,200 | 1,560 | +360 |
| Needs | 6,960 | 7,100 | +140 |
| Buffer | 1,200 | 1,200 | 0 |
| Saving | 6,840 | 6,190 | −650 |

Planned lines plus saving equal the year's income of 18,000, and the
actual column does too. The review would read: "Saving was 650 below plan. Family support (+360),
needs (+140) and giving (+150) account for it. Family support was above
plan in 8 of 12 months."

### Who spent it and habit spending (invented figures)

| Line | Planned per month | Actual this month | Status |
|---|---|---|---|
| Member A personal allowance | 150 | 140 | on track |
| Member B personal allowance | 120 | 160 | over by 40 |
| Alcohol and tobacco (habit, limit 40) | 40 | 90 | over by 50 |
| Takeaways (habit, limit 60) | 60 | 55 | on track |

- Habit total for the month is 145, of which alcohol and tobacco is 90.
  Over a year, alcohol and tobacco at this rate is 1,080.
- Cost in goal time: the 90 is 50 above its limit, which is
  50 ÷ 570 ≈ 0.09 months, about **3 days** later for the goals.
- The watch list shows two items: "Member B's allowance is 40 over" and
  "Alcohol and tobacco is over its limit for the third month running."
- Both members see the same screen, and the limits show who agreed them
  and on what date.
