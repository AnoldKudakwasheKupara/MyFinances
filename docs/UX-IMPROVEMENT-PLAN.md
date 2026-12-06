# MyFinances: UI/UX Improvement Plan

Status: in progress. The web is being built first (work now lands on `master`); the phone app has not been started. Last updated 5 December 2026.

### Build progress

| Phase | State | What exists | What is still open |
|---|---|---|---|
| UX-0 Baseline | Not done | | Five-person test, tap counts, before screenshots |
| UX-1 Foundations (web) | Done, light theme checked | Tokens (`wwwroot/css/myfinances.tokens.css`), Manrope and Bricolage self-hosted, ivory and indigo theme, spend shown in ink not red, one line-icon set (Lucide, built by `scripts/build-icons.py`, also added to the style guide), copper used only for the "+" actions, charts read their palette from the tokens, FontAwesome and Bootstrap Icons removed; the Montserrat web font removed but the three Montserrat TTF files are kept because the PDF reports load them (`Services/Reporting/ReportExport.cs`) | Dark theme not walked through page by page; remaining one-off colours in `app.css`; the rest of the pages still use Bootstrap cards and tables |
| UX-1 Foundations (phone) | Not started | | Tokens XAML, fonts, `Icon` component |
| UX-2a Account and sign in (web screens) | Partly done | One door (email first, then password or create), Google first when configured, other providers as outline pills, show/hide eye, no confirm box, left panel as in W1 | Leaked-password check and the 10-character rule, emailed sign-in code, Google linking with a code, email confirmation no longer blocking, devices list, new-device alerts, lockout wording, error banners with an icon, the other Identity pages (forgot, reset, two-step) still use the old forms |
| UX-2b Security settings | Not started | | |
| UX-3 Onboarding | Not started | | |
| UX-2 Shell and navigation (web) | Built, not fully checked | Light sidebar with the copper New entry button, Home, Activity, Plan, People, then Accounts, Bills, Reports, Settings; top line with search and the avatar menu; selector pill for Plan (Month, Save, Invest) and People (Payers and payees, Debts and loans); icon rail under 1024 px; bottom bar with a docked "+" under 600 px; keyboard shortcuts (N, /, G then H, A, P or L, ?) | Wide layout checked in a browser; the icon rail and the phone bar were not seen on a real viewport; cycle selector and hide-amounts eye not built (the monthly plan they need now exists, see the handover); New entry opens the full form, not a dialog; search covers entries only; Plan now opens on Month (the monthly plan, built in feature Phase 2) and People has a Household tab (Phase 1), but those new pages, and the "This cycle" card on Home, were built on master by the app work and have not been checked against the style guide; the Save and Invest tabs and the rest of People still hold the older pages |
| UX-4 Home (web) | Started | New top copied from the guide's "Web · Home" example, drawn from the monthly plan: hero with left to spend, days left, per-day figure and verdict; Income and Saving cards; Plan this cycle (top four lines by risk, with bars and the stretch tick); Needs attention; Recent (five). Shown when a plan exists; with none, the "Set up your monthly plan" card stays. New styles are in the tokens and the guide (`.mf-hero`, `.mf-kpi`, `.mf-attn`, `.mf-recent`, `.mf-grid-3`, `.mf-grid-2`, `.mf-btn--sm`) | Home with a plan now follows the guide: a title line with New entry, then the new top; Recent is no longer shown twice, and the Budgets panel and "Jump to" are gone from it (the plan covers them); key figures, charts, accounts, goals, bills, habits and the summary sit folded under "More on your money" (built, not yet seen in a browser). The title line has a cycle selector (previous, next, "This cycle"; `Home?date=` shows an earlier cycle's cards, built, not yet seen in a browser), and the hide-amounts eye was already in the top bar (App 2.9). Still open: "Coming up" row (bills) in the main view; Needs attention and Recent always show today, not the chosen cycle; the phone Home; the dark theme and narrow widths of the new top not yet seen |
| UX-5 Quick add | Started | "Who spent it" chips with "+ New" on the web entry form | Payer chips, docked Save, effect toast with Undo, repeat last, the W4 dialog; the phone |
| UX-6 to UX-8 | Not started | | |
| UX-9 Web | Started | The shell above | Tables with bulk actions, master and detail, dialogs, print and export, web onboarding split view |

### Progress on `master`, 5 December 2026 (web)

The feature work from the app plan (phases 1 to 9) is built. This is where the look and ease of use stands.

**Done, against the style guide**
- Plan Month copies example W3: title line with the cycle controls, hero and cards, a sticky-header table beside a side column. The move form asks for the amount first.
- Entry form: what it needs first (amount, date, description, account, category, payee, who spent it); planned or not, project, note and receipt sit under "More details", which opens by itself when it holds a value or an error.
- Activity: a day-grouped table with one search box; the other filters sit under "More filters".
- Long forms are steps (`form[data-steps]`, `steps.js`): Plan editor (4 steps), Debts, Bills, Goals, Holdings, Recurring (3 each), Accounts (2). Progress dots, Back and Next, Save on the last step; a refused field reopens its step.
- Accounts are optional everywhere on the web: an entry or regular entry with no account goes to a hidden automatic account (`Accounts.IsAutomatic`), left out of every list, net worth and the balance report. A transfer still needs two accounts.
- New entry has the guide's category tiles (the seven most used in the last 90 days, then More) and payee chips (the most used, then Other); the select stays underneath for More and without JavaScript. Framework error wording is plain on every form ("Enter the amount.").
- Buttons and status pills on every page use the guide's `.mf-btn` and `.mf-badge` (the Bootstrap ones are gone from the views; the sign-in and account pages under Identity still use them). The "Cover the extra" panel keeps its chips and folds the amount and reason behind one line.
- New entry opens as a dialog over the current page (`entry-dialog.js`, `dialog.mf-dialog`); with no JavaScript the links open the page form as before.
- New components in the tokens and the guide: DataTable, SplitLayout and TitleLine, MoreDetails, FormSteps, Dialog.

**Still open (nothing below has been restyled or stepped)**
- Phone width of the new screens has not been seen in a browser (the app refuses to be framed, and the test window would not resize). The stacking rules are written but unchecked.
- Pages with no guide example yet, to add to the guide first: Imports, Sharing, Insights, Projects, People ledger, Start (starting position), Watch list, Reviews, Rules, Recurring list, Counterparties, Budgets, Exchange rates, Reports, Settings. Categories is rebuilt from existing components (title line, DataTable beside a side form, MoreDetails for habit, limit and icon); built, not yet seen in a browser. Rules (table beside the form) and the Regular entries list (title line, guide table) follow the same recipe, built, not yet seen in a browser. Payers and payees, Exchange rates and Budget history are done the same way (Budgets keeps its card grid, with a title line and soft notice). Imports (list page), Watch list and the Reports index have a title line and guide cards (their inner grids are unchanged). Projects (list) and Insights have the title line, guide cards and table (Insights beside a side column). The monthly and year-end reviews have the title line, guide cards and tables. Still to do: Sharing, People ledger, Start, the project pages (Details, Form), the import review screens, and each report's own page.
- Checked: Bills, Debts, Goals, Imports and the starting position only check an account when one is given, so they were already optional; a posted entry with none goes to the hidden account.
- The phone no longer asks for an account (App 3.2, on `master`). Its screens have not been restyled to the guide, and its first-run guide is unchanged.
- Dark theme not walked through page by page; UX-0, UX-3, UX-2b and the backend side of UX-2a are not started.

### Handover: where we stopped and how to continue

**Release state.** Everything above for the web was merged to `master` on 4 December 2026 (fast-forward, `6b84616`) so colleagues could see the new UI. Render redeploys on every push to `master`. Work continues on the branch `ui-revamp`. Nothing in that release changed the database, the API or the shared Contracts; the only backend changes were in `Areas/Identity/Pages/Account/Login.cshtml.cs` and `Register.cshtml.cs`.

**Merged back from master (4 December 2026).** After our release, the app work landed three commits on `master`: App 2.1 (household members and the "spent by" chip, habit categories with limits, reports by member and habit spending), a merge of our web design into it, and App 2.2 (the monthly plan: `Plans`, `PlanIncomes`, `PlanLines` and `PlanAdjustments` tables from the `MonthlyPlan` migration, the Plan > Month screens, the plan editor, a "This cycle" card on Home, `api/v1/plans`, a plan-vs-actual report, and a first plan built from existing budgets). `ui-revamp` now includes all of it (merge `1a018df`, no conflicts, 176 tests pass). Those commits changed the database and the API, so unlike our own release they are not UI-only. Anold had already added Month and Household to the selector pills in `_SectionTabs.cshtml` and the sidebar.

**Done on `ui-revamp` after the merge.** Plan and Household have their own page icons (`scripts/build-icons.py` section map); the plan editor's checkbox reads "Count on it"; and the entry form's "Who spent it" is now a chip row as in the style guide (chips for each person, "Not recorded", and a dashed "+ New" that opens a name field; the person is added to Household, role Other, when the entry is saved, so nobody leaves the form to add someone). That needed the chip added to the tokens (`.mf-chip`, `.mf-chip--add`, `.mf-chips` in `docs/design-tokens/myfinances.tokens.css` and the website copy) and named in the guide's component table. The payer field on the same form is still a text box with suggestions, not the guide's chip row with "New"; the full entry dialog from example W4 (Out, In, Move, Lend; payee and spender chips; category tiles; docked Save) is UX-5 Quick add with the field styles of UX-6; the chips already in place are the start of UX-5. Phone: the phone app's spent-by picker is untouched and still to bring in line.

**To check on the live site (not seen in a browser yet):** the create-account step of the one-door page; the PDF report download; the icon rail (600 to 1023 px) and the phone bottom bar (under 600 px); the dark theme across pages; Google sign in (only appears when the keys are set on Render). Report anything off and fix it on `ui-revamp` first.

**Known trade-off to decide:** the one-door page shows whether an email has an account (the plan accepts this). The existing sign-in rate limit covers the extra step.

**Rules for any session working here** (also in `CLAUDE.md`):
- No `Co-Authored-By` or "Generated with" lines in commits or pull requests.
- Every new page, component, chart and icon comes from the style direction and the tokens; add to the style direction first if something is missing.
- Work on `ui-revamp`; merging to `master` deploys, so merge only when asked.
- Before merging: run `dotnet test MyFinances.Tests/MyFinances.Tests.csproj` (176 tests passed after merging master on 4 December 2026), and search C# files as well as views for anything before deleting a file (the Montserrat TTFs were removed by mistake once and restored).

**Local setup.** Local PostgreSQL database `myfinances` (user `postgres`); the connection string and a test account (`test.local@example.com`, password under `TestAccount:Password`) are in user secrets: `dotnet user-secrets list --project MyFinances`. Run the site with `dotnet run --project MyFinances --launch-profile http` (http://localhost:5180) or F5 in Visual Studio (open `MyFinances.slnx`). A Razor view only changes after a rebuild.

**Icons.** `scripts/build-icons.py <path to lucide-static/icons>` regenerates `wwwroot/css/icons.css`, `docs/design-tokens/myfinances.icons.json` and the style guide's symbols. Get the Lucide files with `npm pack lucide-static` and unpack it. Views keep using `<i class="bi bi-name">`; add a new name to the `MAP` in the script.

**Suggested next steps, in order**
1. Fix whatever the live check turns up.
2. Rebuild Home against the web example in the style guide. The monthly plan now exists, so the hero card can use the real plan (the "This cycle" card on Home is the starting point) instead of an interim version on budgets; also build the cycle selector and the hide-amounts eye (UX-4, UX-2).
3. The remaining backend side of sign in (UX-2a): leaked-password check and 10-character rule, emailed sign-in code, Google linking with a code, email confirmation not blocking, devices list. This touches the database and production sign in, so it needs its own testing.
4. Restyle the monthly plan screens (Plan > Month, the plan editor) and the Household page against the style guide. The feature work is done (feature plan Phase 2, built on `master`); what is left is the look. Migrations run on production at startup, so keep every change additive and keep older phone app versions working.
5. The phone app: tokens XAML, fonts, `Icon` component, then the docked-"+" tab bar spike (UX-1 phone, UX-2).
6. Rebuild the other pages one at a time against the guide: Activity, forms and dialogs (UX-6), then tables with bulk actions and master and detail (UX-9).

Differences from this plan that are deliberate for now: Plan opens on Month (the monthly plan) but Budgets remain as "Budget history", and People opens on the people ledger (feature Phase 5), with Payers and payees, Debts and loans and Household as its other tabs; the avatar menu also holds Notifications and the shortcuts list.
Companion documents:
- The single style reference: [`style-direction/MyFinances-Style-Direction.html`](style-direction/MyFinances-Style-Direction.html). One file with the rules, foundations, components, screens and flows, example screens (including sign in, account creation and optional two-step sign-in), the chart catalogue and report pages. Open it in a browser; the Dark button flips the theme and the Contents button hides the sidebar.
- Features this UI carries: [`IMPROVEMENT-PLAN.md`](IMPROVEMENT-PLAN.md).

---

## 1. Summary

The app records money well but makes people work to understand it. This
plan does four things:

1. **Adopts one style of its own**: an ivory "ledger paper" page, white
   cards, ink-indigo for structure and one copper accent for the "+".
   Bricolage Grotesque for titles and big figures, Manrope for everything
   else, one family of line icons, no emoji anywhere. Each status colour
   means one thing, and Undo replaces "are you sure".
2. **Reorganises navigation** around the questions people ask: *How am I
   doing? What happened? Am I on plan? Who owes whom?* with the "+" docked
   in the middle of the bottom bar on phones and a sidebar on the web.
3. **Makes onboarding the centrepiece**: a three-minute journey that starts
   with the easiest possible sign in (Google in one tap) and ends with the
   person's own plan, built from their own list of monthly costs, and a
   real "you can save" figure.
4. **Treats the website as a first-class screen**, not a stretched phone:
   same tokens, words and calculations, with tables, side panels, dialogs
   and keyboard shortcuts.

### Targets

| Measure | Target |
|---|---|
| Install to signed in (new account) | under 30 seconds with Google, under 60 with email |
| Install to finished plan | under 3 minutes |
| New users who finish the plan | 7 in 10 |
| Returning user signed in | 2 taps with Google or saved password, none with biometrics |
| Record an entry (open app to saved) | under 10 seconds |
| Any common task from a tab | 2 taps or fewer |
| First screen answers "how am I doing?" | without scrolling |
| Text and status contrast | 4.5:1 or better, both themes |

---

## 2. What this is based on, and what it isn't

- **Reviewed:** the MyFinances mobile code (colours, styles, shell,
  dashboard, quick add, sign in) and the web start-up and identity
  configuration. The look is original to MyFinances and is drawn out in
  the style guide and the example screens.
- **Not done:** I have not run the MyFinances app on a phone. The
  problems in section 3 come from reading the code and layouts, so treat
  them as strong hypotheses. Phase UX-0 starts with five people using
  the current app, so the plan is fixed against what people actually do.

---

## 3. Diagnosis: what is likely hurting

Observed in the code:

| # | Observation | Effect |
|---|---|---|
| D1 | The Home screen stacks about ten blocks in one scroll: update banner, offline note, waiting-to-sync note, masthead, income and expenses, spending doughnut, recent entries, budgets, goals, bills. | No single answer; the important thing is buried. |
| D2 | Three separate banner cards (update, offline, pending sync) can appear at once at the top. | Noise above the real content. |
| D3 | The bottom bar is Home, Transactions, Budgets, Reports, More. Goals, debts, bills, holdings, accounts, categories, rates and settings sit behind More. | The things people care about (saving, people, goals) are two taps deep. |
| D4 | Expenses are red everywhere. | Red stops meaning "look here"; normal spending feels like an alarm. |
| D5 | The round "+" floats over the content, bottom right, and can sit over the last row. | Easy to miss, awkward on large phones, covers content. |
| D6 | The "Let's get your finances in one place" start screen asks people to add accounts "on the website". | Setup is outside the app; the first run ends with nothing. |
| D7 | Income has no source and expenses no recipient, and accounts are the first thing asked. | Questions that don't match how people think about money. |
| D8 | Explanations hide behind small info icons. | Help is out of sight at the moment it's needed. |
| D9 | The look is generic: beige page, a teal and gold pair, stock fonts, and two icon fonts (FontAwesome on the phone, Bootstrap Icons plus FontAwesome on the web). | Nothing says "MyFinances"; icons differ between phone and web. |
| D10 | On the phone, creating an account and resetting a password open the website. | The first thing a new person does is leave the app. |
| D11 | Passwords need a capital, a lowercase letter and a digit, and (when email is on) the account must be confirmed before first sign in. | Rules that annoy more than they protect, and a wait before the person can record anything. |
| D12 | With two-step sign-in on, the code is asked after Google or password sign in with no explanation of why. | Surprising to people who did not know they had turned it on. |

Already good and kept: offline queue, number-pad quick add with category
tiles, hide-amounts eye, PIN and biometric lock, skeleton loaders,
dark theme, home-screen widget.

---

## 4. Design goals

1. **Answer first.** One number and one verdict at the top of Home.
2. **One loud thing per screen.** One primary action.
3. **Colour means one thing.** Status always with a word or sign.
4. **Record in seconds.** Remembered choices, docked action, Undo.
5. **Facts, never blame.** Numbers and costs, not judgement.
6. **Thumb first.** Actions in the lower half; 48 dp targets.
7. **Honest and calm.** No red unless a decision is needed.
8. **Responsive on every device.** Every screen works from a 360 px phone to a wide desktop: fluid layouts, scaling charts, tables that stack or page, 44 px (web) and 48 dp (phone) targets. Test each screen at 360, 768 and 1400 px.
9. **Page long data.** Tables and lists with a lot of rows are paginated with a Previous and Next stepper ("Page 2 of 7", "Showing 11 to 20 of 64"), 10 rows on the phone and 10, 25 or 50 on the web. No long or sideways scrolling; wide tables stack into cards on the phone; small counts use a stepper. The page survives an edit, resets on a new filter, and is in the web address.

---

## 5. Applying the style

Full detail, with every component drawn, is in the style guide. What
changes in the code:

### 5.1 Tokens

Map the guide's role tokens onto the existing resources (`Colors.xaml`,
`Styles.xaml`, and the web's `app-core.css`), keeping names where possible
so pages need few edits.

| Role | Light | Dark | Replaces / notes |
|---|---|---|---|
| background | #F7F5F0 | #0E1020 | `PageLight`, `PageDark` |
| surface | #FFFFFF | #171A30 | `CardLight`, `CardDark` |
| surface-2 | #EEEBE3 | #1F2342 | `SoftLight`, `SoftDark` |
| line | #E2DDD0 | #2C3156 | `BorderLight`, `BorderDark` |
| ink | #1A1C2E | #ECEDF5 | `HeadLight`, `InkLight`, `InkDark` |
| muted | #5A5D70 | #A3A7C2 | `MutedLight`, `MutedDark` |
| brand (buttons, links, saving) | #2F3B8F | #9FADFF | `Primary` |
| brand-deep (hero) | #222C70 to #161C4D | #1B2461 to #121846 | `HeroFrom`, `HeroTo` |
| brand-soft | #E8EAF7 | #232A5E | `PrimarySoft`, `PrimarySoftDark` |
| accent (the "+" and nothing else) | #E8803F | #F29B63 | new; replaces `Gold` |
| in | #1B7350 on #E3F3EB | #5FD1A0 on #15332A | `IncomeLight`, `IncomeDark` |
| over | #BF2A2A on #FBE7E5 | #F39191 on #3A1D1D | `ExpenseLight` becomes "over", not "expense" |
| amber (stretch) | #8A5200 on #FFF0D1 | #F0B860 on #2E2414 | `Warning*` |
| info and transfer | #0B6E8A on #DFF1F6 | #6CC4E0 on #14303A | `TransferLight`, `TransferDark` |

Expense amounts switch from red to **ink with a minus sign**. Red is kept
for over-plan, overdue and errors only. Saving is indigo, so the copper
accent stays rare enough to mean "add something".

Every text and status pair is measured at 4.5:1 or better in both themes
(the guide lists them).

### 5.2 Type

- **Bricolage Grotesque** (open font licence) for the wordmark, screen
  titles and big money figures. It is distinctive without being
  decorative.
- **Manrope** (open font licence) for reading, forms, lists and buttons.
- Bundle both with the app and the site, so nothing depends on a font
  server and the first screen does not shift.
- Body 16, secondary 14 in the muted colour (not smaller), eyebrow 11,
  title 24 to 27, hero figure 44.
- Check that digits align in columns on a real device. MAUI cannot
  switch on tabular figures; if the digits do not align, right-align
  amounts with a fixed number of decimals, or use a font whose default
  figures are tabular for amounts only. On the web, turn on tabular
  figures for tables.
- Respect the phone's text size up to 200%.

### 5.3 Icons

- **One line-icon family** (24 px grid, 1.8 px stroke, round caps), used
  as a single sprite on the web and a single font or vector set in the
  app. It replaces FontAwesome and Bootstrap Icons everywhere.
- **No emoji** in the app, the site, emails, toasts or empty states.
  Category tiles, empty states and status all use icons, not symbols.
- Every icon is decorative or has a text label next to it; icon-only
  buttons carry an accessible name.
- The style guide's icon sheet is the starting list; add a new icon only
  in the same family.

### 5.4 Shape and motion

Radius scale 8 / 12 / 16 / 20 / 28 / pill (chips and buttons are pills;
fields 12 to 16; cards 20; hero and sheets 28). Press-down scale 0.97 in
120 ms, bars fill in 300 ms once, nothing longer than 300 ms, and the
system "reduce motion" setting is honoured.

---

## 6. Navigation and information architecture

### 6.1 Bottom bar

| Today | New | Why |
|---|---|---|
| Home | **Home** | the month at a glance |
| Transactions | **Activity** | all entries; also holds the spending insights |
| (floating "+") | **"+" docked in the centre** (copper) | thumb reach, never covers content |
| Budgets | **Plan** | month, saving, goals, investments |
| Reports | (moves into the profile menu and Plan) | used less often |
| More | **People** | the ledger of who owes whom |

### 6.2 Profile menu

The avatar, top right of Home, opens: accounts, bills and recurring
entries, reports and year-end review, categories and household members,
exchange rates, settings and security, data, help, sign out. It replaces
the More tab.

### 6.3 Where existing screens go

| Existing page | New home |
|---|---|
| Dashboard | Home (rebuilt, section 8.1) |
| Transactions, transaction detail and form | Activity |
| Budgets (list, detail, form) | Plan, Month (merged into the plan lines) |
| Goals | Plan, Save |
| Holdings | Plan, Invest |
| Projects (list, detail, form) | Plan, Invest (a Projects card on Invest; phone More › Projects) |
| Debts | People |
| Bills | Profile menu, and the Home attention list |
| Accounts | Profile menu |
| Reports | Profile menu, plus summaries inside Plan and Activity |
| Categories, exchange rates | Profile menu |
| Settings and its pages | Profile menu |
| Quick add | the docked "+" |

### 6.4 Rules

- Any common task is within two taps of a tab.
- Back always returns to where you came from.
- Quick decisions open as sheets; lists open as pages.
- The selector pill (deep indigo, status dot) switches views on a screen
  (Month, Save, Invest) instead of rows of small tabs.
- The tab bar stays visible on every main screen and is hidden only
  inside the add flow and onboarding.

### 6.5 Build note (needs a spike)

The standard Shell tab bar does not dock a centre button. Plan a small
spike to choose between a custom tab bar template and a Shell tab bar
with an overlaid button. Keep the choice behind one component so it can
change without touching pages. Test on Android gesture navigation and
three-button navigation, and on a small phone.

### 6.6 Web navigation

The website is the same product at a wider width.

| Width | Layout |
|---|---|
| 1024 and up | Full sidebar (232): New entry button (copper), Home, Activity, Plan, People, then Accounts, Bills, Reports, Settings. A top line holds the cycle selector, search and the avatar menu. Content in two columns with a side panel. |
| 600 to 1023 | Icon rail (72), single column, panels become sheets. |
| under 600 | The phone layout: bottom bar and docked "+". |

Web-only strengths to use, not copy from the phone:
- Sortable, filterable tables with sticky headers and bulk actions.
- Master and detail: a list on the left, the selected person or entry on the right.
- "New entry" opens a dialog, so the list stays visible behind it.
- A live plan panel beside forms, especially in onboarding.
- Export to CSV and PDF, and print-ready reports.
- Keyboard: N new entry, / search, G then H, A, P or L to go to Home, Activity, Plan or People, Ctrl Enter to save, Esc to close, ? for the list.

Example screens W1 to W4 in the gallery show sign in, security, the plan
table and the New entry dialog.

---

## 7. Onboarding

This is the most important part of the plan. The aim is not to explain
the app; it is to **end with the person's own plan and a real saving
figure**, built from their own numbers, in about three minutes.

### 7.1 Principles

1. Value in three minutes: finish with a plan and a "you can save" figure.
2. One question per screen, with one line saying why we ask.
3. The plan builds live: a sticky bar shows "you can save" changing with every answer.
4. Defaults over blanks: ticked typical costs, guessed currency and payday.
5. Everything skippable and resumable; progress is saved on the phone.
6. Offer starting from what they already have: spreadsheet import.
7. Ask for nothing we can't use yet (no bank logins, contacts or camera). Permissions come at the moment they help.
   Security is strong underneath and optional on top: nothing in onboarding is blocked behind it (section 7.8).
8. Plain words: "Money coming in", "Money going out", "What you save for".
9. Honest numbers: if costs exceed income, say so kindly and let them adjust now.
10. End on action: the last screen records a first entry.
11. Built for everyone: nothing assumes a salary, a payday or an adult. Words and examples work for an employee, a business owner, a school learner and someone supported by family.
12. Everything is customisable: the person's own lines, names and amounts, not ours. Templates only pre-fill suggestions.

### 7.2 Journey

| # | Screen | Collects | Notes |
|---|---|---|---|
| 0 | Sign in or create account | account | one door for new and returning people; Google first; see 7.8 and example screens A1 to A10 |
| 1 | Welcome and path | choice | three paths: build a plan, bring a spreadsheet, just start recording |
| 2 | Money coming in | where it comes from (any kind), amount, how often, how sure; payday only for a job | two short screens, see 7.3 |
| 3 | Money going out | the person's own list of monthly costs, each with a name, group, amount or percent | starts from a template; live "you can save" bar |
| 4 | What you save for | up to two goals in order, emergency cushion toggle | suggested targets |
| 5 | Your plan | confirm | result, goal dates, first entry |

Optional, later, each offered as a dismissible card on Home after the
plan exists (never inside the first run): two-step sign-in and a recovery
email, people you owe or are owed, household members, accounts and
balances, investments and projects, recurring entries.

### 7.3 Screen specifications

**0. Sign in or create account** (full detail in 7.8)
- One screen for new and returning people. "Continue with Google" first and largest, "Continue with email" second, GitHub, Facebook and X as quiet outline pills.
- Google opens the phone's own account chooser, one tap, then straight on to step 1 (or Home, if the person already has a plan).
- Email asks one question, "What is your email?". We then ask for a password (new) or the password or an emailed code (returning).
- No separate "Register" page. No "confirm password" box: a show/hide eye instead.

**1. Welcome and path**
- Headline: "Know where your money goes in 3 minutes."
- Support: "We'll build your monthly plan together. You can change anything later."
- Three option cards (selected state in brand-soft with a brand border): **Build my plan**, **Bring my spreadsheet**, **Just start recording**.
- Reassurance line: "Private to you. Hide amounts any time with the eye."
- Primary button: Continue. No skip needed; each path is a choice.

**2. Money coming in** (two short screens, for everyone)

*2a. Where does your money come from?* Why: "Choose everything that applies. You can add more later."
- Choice cards, several can be selected: **A job** (salary or wages), **My own business** (sales, fees, or what I pay myself), **Side work or gigs** (comes and goes), **Pocket money or an allowance** (from a parent or guardian), **Help from family or friends** (support or gifts, whenever it comes), **A grant, bursary, pension or benefit**, **Rent, interest or investments**, and an "Other" link.
- Nothing is pre-selected. The language never assumes "salary", "employer" or "payday" until the person chooses a job.

*2b. One screen per chosen source*, with the words changed to fit:
- **A job:** "What do you take home?" Why: "After tax. This is what you can plan with." Fields: amount (number pad, focused), who pays you (suggests "My employer"), how often (Monthly, Every 2 weeks, Weekly), payday (day of month, default 28; helper: "Your month will run from payday to payday").
- **My own business:** "What do you pay yourself?" Why: "Business money and your own money are different. This is the part you can spend." Fields: amount, from (suggests "My business"), a tick "It changes month to month" (then: "Enter your lowest usual month. Extra comes later."), and an optional tick "Track my business sales and costs separately later".
- **Side work or gigs:** "About how much in a typical month?" with "It comes and goes" preselected.
- **Pocket money or an allowance:** "How much do you get?" Why: "Even small amounts help you plan." Fields: amount, who gives it (free text, suggests "Mum", "Dad", "Guardian"), how often (Weekly, Monthly, Whenever). Helper: "Your plan runs by month, so weekly money is counted as about 4.3 weeks."
- **Help from family or friends:** "Who helps you, and about how much?" Both optional; "Whenever it comes" is the default; counted as extra, never as guaranteed.
- **A grant, bursary, pension or benefit:** amount, who pays, how often, next date.
- **Rent, interest or investments:** amount, how often.
- Every source ends with **"How sure are you of it?"**: *I can count on it* or *It comes and goes*. Only the first counts toward planned saving (feature plan 4.19).
- Currency defaults to the phone's region and is selectable. "+ Add another income" repeats 2b. A learner under the age for holding an account in their country sees one plain line about asking a parent or guardian (wording agreed with the business).
- Validation: amount above zero unless "Whenever"; payday between 1 and 31; inline messages, no red until the person leaves the field.
- Edge cases: paid in two currencies (a second source in its own currency, with its own total); no regular income at all (the person can continue with only "It comes and goes" sources, and the plan shows saving as unknown until money arrives); weekly or two-weekly pay (converted to a monthly figure, shown to the person).

**3. Money going out** (fully customisable)
- Title: "What do you pay every month?" Why: "Start from a list, then make it yours."
- **Start from a template**, shown as chips: Household, Single, Learner, Own business, Retired, Blank. The Learner template uses small amounts and learner costs (data and airtime, transport, lunch and snacks, supplies, fun, a saving jar, giving); Own business adds a tax set-aside and keeps business costs out of personal lines. A template only pre-fills a suggested list; nothing is fixed, and the choice can be changed (the person is asked before their edits are replaced).
- **Every line is the person's own.** Each row has: a drag handle to reorder, a tick (untick keeps it available, it is not deleted), an icon, an editable name, a group, the amount, and an edit control. Rename any line ("Church building fund" instead of "Giving"), delete any line, reorder by dragging.
- **Add my own** opens a small sheet: name, icon (from the one icon set), group (Needs, Giving, Family, Wants, Saving), amount or percent. Lines can also be added later under Plan.
- **Percent or fixed** per line where it makes sense (giving as 10% of income, rent as a fixed sum), as a two-option toggle.
- **Family support** keeps its special form: an agreed amount and an optional "can stretch to" ceiling, with one line explaining it. It is a normal line the person can rename, such as "Parents" or "Aunt's fees", and a person can have several.
- Unticked suggestions sit below the ticked ones: school or childcare, insurance, subscriptions, data and airtime, and so on.
- On the phone a sticky bar below the list shows "You can save 570 a month" (live). On the web a side panel shows the same figure with a bar split into Giving, Needs, Family, Buffer and Saving, updating as the person types. If negative: amber, "Your plan is 80 short each month. Remove something or lower an amount."
- Nothing is blocking: Continue is always available. Everything can be changed later under Plan.

**4. What you save for**
- Title: "What do you want to save for?" Why: "We'll show how long each goal takes at your pace."
- Suggested cards: emergency cushion (target worked out as a few months of the essentials ticked in step 3), plus "Add a goal" (name, target amount, optional date). Up to two goals; more later under Plan.
- **"Already saved" on every goal**: an optional field, "Already saved, if any", so someone coming from a spreadsheet with 10,000 set aside starts with it. A small "Where is it?" chip row (Bank, Cash, Mobile money, Not sure) is optional; no account has to be created.
- Goals are ordered; drag handle or up and down arrows to reorder.
- Live line per goal: "about 5 months at 570 a month", or "already 40% there" when a starting amount is entered.
- If the person has savings that belong to no goal, a quiet link: "I also have savings not set aside" adds an unassigned amount.

**5. Your plan**
- A tick, "Your plan is ready", then the hero card: "You can save 570 a month", with "After 930 of planned costs · 38% of income".
- Goal dates beneath.
- Reassurance: "You can change any of this under Plan."
- Primary button: **Record my first entry**, opening quick add with a hint. Secondary ghost button: Go to Home.
- Writes the plan, plan lines, income source and goals in one save. If offline, it is queued and the plan shows immediately from the phone.

### 7.4 Behaviour

- **Progress:** a segmented bar and "Step 2 of 5" with the step name. Back is always available; the system back button goes a step back, never exits.
- **Skip:** "Do later" on steps 2 to 4. Skipped steps are listed on Home as a card "Finish setting up your plan".
- **Resume:** every answer is saved on the phone as it is entered. Re-opening the app returns to the last step.
- **Import path:** pick a file; recognise what each sheet is (history, or balances and savings); guess the columns; show the first rows to correct the mapping; offer "Use these as my starting balances" and "Import these as history" as separate choices; group by suggested category; nothing is saved until approved; offer to turn recurring monthly lines into the plan.
- **Starting position:** the person can begin from today with the balances and the amounts already saved, with no history. Totals and the saving rate count from the start date (feature plan 4.18).
- **Just start recording path:** goes straight to quick add with defaults, then shows a one-time card on Home offering to build a plan.
- **Existing users:** never forced through onboarding. They see a Home card "Set up your monthly plan" and a one-time "What's new" sheet. Existing budgets are converted to plan lines automatically (see `IMPROVEMENT-PLAN.md`, section 6).
- **Permissions:** notifications and biometrics are requested when first useful (after the first saved entry and when setting a PIN), each with a one-line reason.
- **Web:** the same five steps in a split view: the form on the left, a live "Your plan so far" panel on the right (section 7.9).
- **Languages and numbers:** amounts follow the phone's number format; copy is short and translatable.
- **Accessibility:** one heading per screen; the "why" text is read after the question; the live saving bar is announced politely, not on every keystroke.

### 7.5 First week

| Day | What happens |
|---|---|
| 0 | First entry recorded during setup. Offer the home-screen widget. |
| 1 | A reminder, at a time the person chose, to add what they spent. |
| 3 | Home card: "Add the people you owe or are owed." |
| 7 | First look-back in plain words: "You're on track", or the biggest difference. |
| Any time | Each tip is a dismissible card; no pop-up tours. |

### 7.6 Measures (counts only, no amounts or names)

Screen reached and completed per step, time per step, skips per step,
share who finish, share who record an entry in 24 hours, return on day 2
and day 7, and share who open the import path and finish it.

### 7.7 Acceptance criteria

- A new user completes steps 1 to 5 in under three minutes on a mid-range phone, using only defaults and typing income and a few amounts.
- Killing the app on any step and re-opening returns to that step with answers intact.
- The live saving figure matches the calculation rules in `IMPROVEMENT-PLAN.md` section 7.
- With airplane mode on, the whole flow works and the plan syncs later without duplicates.
- Costs above income show the amber message and never block Continue.
- Screen-reader users can finish the flow; every control has a label.
- A learner on an allowance, a business owner paying themselves and an employee can each finish step 2 without seeing a word that does not apply to them (no "salary", "employer" or "payday" unless they chose a job).
- A new user can create an account with Google in under 30 seconds and with email in under 60, without leaving the app.
- A person who never turns on two-step sign-in is never asked about it more than once, and can record entries from the first minute.
- A person can rename, delete, reorder and add lines in step 3, and the saving figure follows every change.
- Five test users (section 11) finish unaided, and none stalls for more than ten seconds on one screen.

### 7.8 Account, sign in and security

The goal: getting in is easy, the account is secure, and nobody is blocked
from recording money. "Optional" never means hidden: the choices are in
Security settings at all times.

**Today (from the code):** password rules need a capital, a lowercase
letter and a digit with a minimum of 8; five wrong attempts lock the
account for 15 minutes; when email is configured the account must be
confirmed before sign in; two-step sign in with an authenticator app and
recovery codes exists on the website; the phone app signs in with email
and password or an outside provider (Google, GitHub, Facebook, X), asks
for the code afterwards, and opens the website to register or reset a
password.

**What changes**

| Area | Decision | Why |
|---|---|---|
| One door | A single "Sign in or create account" screen. The email tells us which. | New and returning people never choose the wrong screen. |
| Google first | Biggest button. On the phone use the system account chooser (Android Credential Manager or Google Sign-In), send the signed ID token to the server and validate it there. On the web use Google's one-tap or the standard button. No extra form after. | One tap, no browser hop, no password to forget. |
| Registration in the app | Create account and reset password both happen inside the app and the site, with the same screens. | Removes the jump to the website (D10). |
| Passwords | Minimum 10 characters, no composition rules, refuse common and leaked passwords (check the first five characters of the password's hash against a breach list; the password itself is never sent). Show/hide eye, no confirm box. Allow paste and password managers. | Length and uniqueness protect better than symbols, and annoy less (D11). |
| Email code | "Email me a sign-in code" as an alternative to a password, on create and on sign in. | Helps people who forget passwords; no password to remember. |
| Email confirmation | Do not block first sign in. Let people record straight away and ask them to confirm in a small card. Require a confirmed email only for sensitive actions: reset password, export all data, invite someone, link another sign-in. | Removes the wait (D11) without weakening anything that matters. |
| Linking Google to an existing email | If the Google address already has an account, send a 6-digit code to that inbox and link on success. If the old account's email was never confirmed, replace its credentials rather than merging, so a pre-registered attacker cannot keep access. After linking, either method signs in. | No duplicate accounts and no lost data, and no account takeover. |
| Lockout | Keep five tries and 15 minutes, add per-address and per-network rate limits and a calm message that offers the emailed code as the way back in. | Security without a dead end. |
| Alerts and devices | Email on a sign in from a new device, and a Devices list (phone, web, last used, place) with Sign out per device and "Sign out of all other devices". | Visible control; helps recover from a lost phone. |
| App lock | Keep PIN and fingerprint on the phone, offered at the first useful moment, never as a gate in onboarding. | Already good; stays optional. |
| Step-up | Ask for a recent sign in only for risky actions: change email or password, turn off two-step sign-in, export all data, close the account. Never for entries, edits or reading. | Security where it counts. |

**Two-step sign-in is optional**
- Off by default. Offered once, as a dismissible "Secure your account" card on Home after the first entry (example A8): App lock, Two-step sign-in, Recovery email, each with "Set up", and a "Not now". After "Not now" it moves quietly to Security settings; it is not shown again unprompted.
- Setup is three short steps: scan or enter the key (on the same phone, offer "Open in authenticator app" since a screen cannot scan itself), enter the 6-digit code, save the recovery codes (copy, save, or email to self). Example A10.
- Passkeys are the easier option for many people (a fingerprint instead of a code). ASP.NET Core Identity in .NET 10 includes passkey support; confirm it fits the sign in flows during a spike and offer passkey first if it does, with the authenticator app as the alternative.
- When on, a trusted device is remembered for 30 days ("Trust this device"), so recording stays quick. Entries never ask for a code; only signing in on a new or expired device does (example A7).
- Losing the phone: recovery codes, or the emailed code plus a short waiting period with an alert to the old devices.
- Turning it off needs a recent sign in.

**Screens (all drawn in the example gallery):** A1 Welcome, A2 Email, A3 Create a password, A4 Sign in, A5 Google account chooser, A6 Connect Google to your account, A7 Two-step code, A8 Secure your account card, A9 Security settings, A10 Two-step setup, W1 Web sign in, W2 Web security.

**Acceptance criteria**
- New account with Google: install to Home in under 30 seconds, two taps plus the account choice.
- New account with email: under 60 seconds including the first password.
- A leaked or very common password is refused with a plain message and a suggestion; a long passphrase with no symbols is accepted.
- A returning person on the phone opens the app and is in with biometrics or a saved sign in, without typing.
- Google sign in for an existing email asks for one code and never creates a second account.
- Declining two-step sign in costs nothing: no limited features, no repeated prompts.
- With two-step sign in on, recording an entry never asks for a code.
- Signing out a device in the Devices list ends that session within a minute.
- All sign in and security screens work with a screen reader, at 200% text and in both themes.

**Measures (counts only):** share who choose Google, email or a code; time from install to Home; sign in failures by reason; share who turn on two-step sign in; share who skip it and still return on day 7; lockouts per 1,000 sign ins.

### 7.9 Onboarding on the web

- Same five steps and words. The page is a split view: the form on the left (a narrow, centred column), a live "Your plan so far" panel on the right.
- The panel shows the saving figure, a bar split into Giving, Needs, Family, Buffer and Saving, and the income, planned costs and saving rate, updating as the person types. Nothing is saved until they finish.
- Step 3 is a table-like list with the drag handle, tick, icon, name, group, mode (percent or fixed) and amount in one row, so a whole plan can be edited from the keyboard (Tab between fields, Enter to add a row).
- Import (step 1, second path) takes a file by drag and drop and shows the column mapping and a preview beside the file name.
- Sign in is the split screen in example W1: brand and a glimpse of the product on the left, the single door on the right.

---

## 8. Screen-by-screen redesign

### 8.1 Home
- App bar: cycle selector pill (payday to payday), eye, avatar.
- One status strip under it, only when needed (merges update, offline and waiting-to-sync into one line with one action).
- **Hero card:** "Left to spend", the figure, days left, per-day figure, and a verdict badge (On track, At risk, Off plan).
- Two cards: income (received of expected) and saving (planned and on pace).
- **Needs attention:** at most three items with one-tap actions.
- **Plan:** the top four lines by risk, as plan lines with bars.
- **Recent:** five entries, "See all" to Activity.
- Removed from Home once their new homes exist (until then they stay below the new top, so no feature is lost): the spending doughnut (to Activity > Insights), the goals list (Plan > Save), the bills list (merged into attention and a "Coming up" row).
- The monthly plan now exists (feature Phase 2), so "left to spend" and the hero card come from the plan for the current cycle; the interim budget-based calculation is no longer needed.

### 8.2 Quick add
Keep what works (number pad, tiles, offline queue). Change:
- Segmented type at the top: Out, In, Move, Lend.
- Amount first, then "To" chips (people and places, with "+ New"), then category tiles (eight, most used first), then optional chips for who spent it, intent and project.
- Account defaults to the last used and moves under "More details" with date, note and receipt.
- **Save is docked** at the bottom with a one-line trust note ("Works offline").
- After saving: a toast with the effect ("Saved · 22 left in groceries") and **Undo for 6 seconds**. No confirmation dialogs for routine actions.
- **When an entry pushes a line past its limit**, the saved toast turns into a short card: "Groceries is 50 over. Cover the extra from:" with chips Another line, Emergency fund, A savings goal, Next month, Leave it over. One tap records what covered it (feature plan 4.18); skipping keeps the entry and shows the line over. The card never blocks saving.
- "Repeat last" chip at the top for recurring costs.

### 8.3 Activity
- Search at the top; filter chips (type, category, person, date) that scroll sideways.
- Entries grouped by day with a daily total; amounts right-aligned with signs.
- Swipe to edit, delete (with Undo) or repeat, plus visible overflow for the same actions.
- An Insights toggle at the top shows the spending breakdown (the doughnut, optional), the plan lines, and a trend.

### 8.4 Plan
Selector pill: **Month, Save, Invest**.
- **Month:** all plan lines with bars, status and projections; the rebalance prompt when one line is over and another under; a "Covered from savings" row when a drawdown was used (for example "Covered from Emergency fund 50") and a verdict that says so.
- **Save:** saving rate, saved this month, this year and in total, ordered goals with plan and pace dates, the emergency fund with months of cover, earmarks, and a drawdown history with "Put it back".
- **Invest:** holdings with cost and value, gain or loss, projects with budget and spend, a net worth trend.

### 8.5 People
- Two totals (owed to you, you owe), segmented Everyone, I owe, Owed to me.
- One row per person: net, due date, status badge.
- Actions: Lend, Borrow, Remind. A person's page lists loans, repayments and gifts.

### 8.6 Entry, forms and sheets
- One decision per screen where possible; pickers as bottom sheets.
- Labels above fields, 14 px radius fields with a 1.5 to 2 px border, a brand ring on focus, helper text under the field, error text in words under the field.
- Sticky action bar for Save and Cancel on long forms.
- Choice tiles for amounts and options; steppers for counts; no free-text where a chip works.

### 8.7 Profile menu, settings, reports
- Menu grouped into Money, Plan, Data and Account.
- Reports open from Plan, Activity and the menu; each shows the figure first, then the chart, then the table, with Export in one place.

### 8.7a Tips and saving advice
- Home shows one tip card at a time (reason in the person's numbers, one action, "Not now"). Plan > Save has the benchmark meter and the "What if I saved more?" slider. When extra money arrives, a sheet offers a suggested split. See the guide section "Tips and saving advice" and feature plan 4.20.
- Suggested rates by situation are starting points, always editable, with "General guidance, not financial advice" on every sheet.

### 8.7b Your money coming in
- Onboarding step 2c and Plan > Money in list every source with its amount, frequency and a Counted or Extra badge. "Add another source" sits under the list and on every source form. Only counted money sets the plan; extra money is shown beside it. Phone and web use the same list.

### 8.7c Long lists and tables
- Activity, People statements, reports tables and the web Plan table are paginated with the stepper described in design goal 9. Charts have a Table view that is paged in the same way. See the guide sections "Tables and lists" and "Charts".

### 8.8 Sign in and account
- One door (section 7.8): Google, then email, then outline pills for the other providers; the same on phone and web.
- Plain error banners with an icon and one line of what to do ("That password doesn't match. Try again, or email me a sign-in code.").
- Security settings (example A9, W2): how you sign in, extra protection (optional), devices. Plain words, no jargon.
- **Password eye.** Every password box (sign in, create, change, reset) has a show and hide eye inside the box, 44 px to tap, with the accessible name "Show password" or "Hide password" and a pressed state. Hidden by default; hides again when the person leaves the screen, the app goes to the background, or after 30 seconds. Paste and password managers are allowed; no confirm box. Acceptance: the eye is present and works on every password box on phone and web.

### 8.9 States
- **Loading:** skeletons shaped like the final layout.
- **Empty:** a friendly icon, one line of benefit, one primary button.
- **Error:** an inline banner with an icon, a title and one instruction. No codes.
- **Offline:** a calm info strip, with the queue count.

### 8.10 Web screens

- **Home:** the same answer-first hero, with the plan and the attention list side by side.
- **Activity:** a sticky-header table grouped by day, row checkboxes, a bulk bar (change category, assign person, delete with Undo), import and export.
- **Plan:** the plan as a table (planned, spent, left, projected, status) with a side column for saving and the rebalance suggestion (example W3).
- **People:** master and detail: the list on the left, the selected person's timeline and actions (record repayment, send reminder, edit terms) on the right.
- **New entry:** a dialog with Out, In, Move and Lend, category tiles, and a keyboard-friendly save (example W4).

---

## Reference document

- Everything visual lives in one file: `docs/style-direction/MyFinances-Style-Direction.html`. Groups in its sidebar: How it should work (principles, voice, accessibility, do and don't), Foundations, Components, Screens, Flows, Guidance, Build, Example screens, Chart catalogue and Report pages. Load it when building any screen so nothing is guessed.
- Design tokens (CSS, MAUI and JSON) and setup notes: `docs/design-tokens/`.

## 9. Components to build

All live in the shared kit so a change in one place changes the whole app.

| Component | Purpose | Replaces or extends |
|---|---|---|
| `AppBar` | cycle pill, eye, avatar, bell | page-specific headers |
| `StatusStrip` | one line for update, offline, queue | three banner cards on Home |
| `HeroCard` | big figure, subline, verdict badge | Home masthead |
| `StatusBadge` | dot and word: On track, Stretch, Over, Info, Saving, Paused | ad hoc coloured labels |
| `PlanLine` | name, figures, bar, plan tick, ceiling, status, hint | budget rows |
| `Chip` and `ChipRow` | single and multi choice, "+ New" | category-only chips |
| `SelectorPill` | deep-indigo section switcher with a status dot | tab rows and segmented controls |
| `Segmented` | two to four options | existing toggles |
| `ActionBar` | docked primary action with a trust line | floating buttons on forms |
| `UndoToast` | message with Undo for 6 seconds | confirmation dialogs |
| `BottomSheet` | pickers and quick decisions | full-page pickers |
| `TabBar` with docked "+" | main navigation | Shell tab bar and floating "+" |
| `OnboardingStep` | progress, title, why, content, action bar | new |
| `LiveSaveBar` | sticky "you can save" figure | new |
| `EmptyState`, `Skeleton` | empty and loading | extends `Kit.Skeleton` |
| `PersonRow` | person, net, due, badge | debt rows |
| `Icon` | one line-icon family, sized and tinted by token | FontAwesome, Bootstrap Icons, emoji |
| `CostRow` | drag handle, tick, icon, editable name, group, amount or percent | fixed cost list in onboarding |
| `AuthCard`, `GoogleButton` | one-door sign in, Google first | separate sign in and register pages |
| `PasswordField` | show/hide eye, live length and leak checks | password plus confirm box |
| `OtpInput` | six boxes, auto advance, paste, one-time-code autofill | free text code box |
| `SecurityCard`, `DeviceRow` | optional security prompts, session list with sign out | scattered settings pages |
| `Sidebar`, `DataTable`, `Dialog`, `SidePanel` | web layout | per-page web markup |

`FAB` in `Kit.cs` is retired once the docked "+" ships. FontAwesome and Bootstrap Icons are removed once `Icon` covers every screen.

---

## 10. Roadmap

Each phase ships on its own and leaves the app better. Effort: S is days,
M is one to two weeks, L is more.

| Phase | Content | Effort | Depends on |
|---|---|---|---|
| **UX-0 Baseline** | Test the current app with five people; list the top ten problems; write the screenshot set for before and after. Record tap counts for five common tasks. | S | nothing |
| **UX-1 Foundations** | Tokens, the two fonts, radius, status colours; expenses no longer red; ivory background; the single icon set replaces FontAwesome and Bootstrap Icons and emoji are removed; dark theme check; the style guide copied into the app's resources and the website's CSS. No layout changes. | M | UX-0 |
| **UX-2 Shell and navigation** | Spike and build the docked-"+" tab bar; Home, Activity, Plan, People tabs; profile menu; page re-homing (section 6.3); `StatusStrip`. | L | UX-1 |
| **UX-2a Account and sign in** | One-door sign in and create account in the app and on the web; Google through the system account chooser with server-side ID token validation; in-app password reset; emailed sign-in code; password rules changed to length and leak check; email confirmation no longer blocks first sign in; Google linking with an emailed code. | L | UX-1 |
| **UX-2b Security settings** | Security screen, Devices list with sign out, new-device emails, "Secure your account" card, optional two-step setup in the app (authenticator, recovery codes, trusted device), passkey spike, step-up for risky actions. | M | UX-2a |
| **UX-3 Onboarding** | The five-step journey with the customisable costs step and templates, live saving bar and panel, resume, import path, first-run cards, existing-user card. | L | UX-1, UX-2a; plan data from the feature plan, phase 2 (built, so no interim budget target is needed) |
| **UX-4 Home** | Hero, attention list, plan lines, recent; remove the stacked panels. | M | UX-2; the month plan now exists (feature plan phase 2), so build the full version. The doughnut, goals and bills panels stay below the new top until their new homes exist (Activity > Insights, Plan > Save, a "Coming up" row), then go |
| **UX-5 Quick add** | Chips, docked Save, effect toast with Undo, repeat last, spender and intent chips. | M | UX-1; counterparty and spender fields from the feature plan, phase 1 |
| **UX-6 Activity and forms** | Day groups, filters, swipe actions, sheets, field styles, sticky action bars. | M | UX-1 |
| **UX-7 Plan and People** | Month, Save, Invest views; the people ledger. | L | UX-2; feature plan phases 2 to 6 |
| **UX-8 Polish** | Motion, haptics, high-contrast option, screen-reader pass, text at 200%, low-end phone performance. | M | all |
| **UX-9 Web** | Sidebar layout, tables with bulk actions, master and detail, dialogs, keyboard shortcuts, web onboarding split view, print and export. Can start after UX-1 and run alongside UX-3 to UX-7. | L | UX-1 |

Recommended order: **UX-0, UX-1, UX-2a, UX-3, UX-2**, then 2b, 4 to 9.
Sign in and onboarding come before the shell redesign because they are
the biggest lever on whether people stay, and they work inside the
current navigation. Security settings and the web can follow once people
are getting in easily.

---

## 11. Usability testing

Run in UX-0, again before releasing onboarding (UX-3), and again after the
shell (UX-2) and Home (UX-4).

- **Who:** five people who do not work on the app, at least two who
  have never used a finance app, using a mid-range Android phone.
- **How:** think aloud, no help, screen and voice recorded with consent,
  figures invented or the person's own kept private.
- **Tasks and targets:**

| Task | Target |
|---|---|
| Create an account with Google | under 30 seconds, unaided |
| Create an account with email | under 60 seconds, unaided |
| Set up income and a plan from a fresh install | under 3 minutes, unaided |
| Rename a cost line and add one of your own | under 30 seconds |
| Decide not to use two-step sign in and carry on | no hesitation, no repeat prompt |
| Record a purchase | under 10 seconds |
| Find out how much is left to spend this month | under 5 seconds |
| Find who owes you money and how much | under 10 seconds |
| Change a planned amount | under 20 seconds |
| Undo a mistaken entry | under 10 seconds |
| Hide amounts, then show them | under 5 seconds |

- **Also check:** text at 150% and 200%, dark mode, one-handed use,
  airplane mode, and a small phone.
- **Exit rule for each release:** no task fails for more than one of five
  people, and any moment of hesitation over ten seconds is fixed or
  logged.

---

## 12. Measures of success

| Measure | Direction |
|---|---|
| New users who finish the plan | 7 in 10 or better |
| Median time to finish onboarding | under 3 minutes |
| Entries per active user per week | rising |
| Share of entries with a source or recipient | rising |
| Return on day 2, day 7, day 30 | rising |
| Time from install to Home | falling |
| Share who turn on two-step sign in | rising, never forced |
| Sign in failures and lockouts | falling |
| Taps for the five common tasks | falling |
| Support questions about "where is ..." | falling |
| Accessibility audit findings | zero blocking |

Counts and timings only; never amounts or names.

---

## 13. Risks and open questions

| Item | Note |
|---|---|
| **Docked centre button** | Not built into Shell tabs; spike first and wrap in one component (6.5). |
| **Tabular figures** | MAUI may not align digits; fall back to right-aligned, fixed decimals (5.2). |
| **Feature plan dependency** | Home's "left to spend" and Plan need the monthly plan. It is now built (feature Phase 2), so no interim version from budgets is needed. |
| **Existing users** | Changing navigation surprises people; include a one-time "what moved" sheet and keep old page names as menu labels for a few releases. |
| **Onboarding length** | Resist adding questions; every extra field lowers completion. Move optional items to Home cards. |
| **Import quality** | Always review before saving; never import automatically. |
| **Colour change** | Switching expenses from red to ink removes a habit people may rely on; mitigate with the sign and with red used where it matters. The whole look also changes; show a one-time "what moved" sheet. |
| **Google on the phone** | Needs a Google client set up for Android and iOS and server-side ID token validation; spike it early and keep the browser flow as a fallback. |
| **Account linking** | Linking by email can be abused if an old unconfirmed account is merged; replace its credentials instead and require the emailed code (7.8). |
| **Email deliverability** | Sign-in codes and confirmations depend on email arriving; show a clear "didn't get it?" with resend and a wait time, and monitor delivery. |
| **Passkeys** | Support is new in the identity library and varies by device; treat as an offer, not a requirement, and keep authenticator codes. |
| **Fonts** | Bundle both fonts with the app and site, and test that big figures do not clip at 200% text. |
| **Web** | The website has its own CSS and two icon fonts; port the tokens and the icon set so phone and web look like one product (UX-9). |
| **Open question** | Bricolage Grotesque for titles and big figures only, or for all headings? Recommended: titles and figures only. |
| **Open question** | What is the minimum age to hold an account in each country the app serves, and does a younger learner need a parent or guardian to sign up? Settle with the business before launch (feature plan 4.19). |
| **Open question** | Should onboarding offer a household step (a partner or members) in the first run? Recommended: no; offer it as a Home card on day 3. |
| **Open question** | Is a short guided overlay on first Home visit wanted? Recommended: no; one dismissible card instead. |
| **Open question** | Should two-step sign in be pushed harder for people holding larger sums? Recommended: no pressure, but a stronger plain-words suggestion in Security settings. |

---

## Appendix: copy for the key onboarding moments

| Moment | Text |
|---|---|
| Welcome headline | Know where your money goes in 3 minutes. |
| Welcome support | We'll build your monthly plan together. You can change anything later. |
| Income source title | Where does your money come from? |
| Income source why | Choose everything that applies. You can add more later. |
| Job title | What do you take home? |
| Business title | What do you pay yourself? |
| Business why | Business money and your own money are different. This is the part you can spend. |
| Allowance title | How much do you get? |
| Allowance why | Even small amounts help you plan. |
| Weekly note | Your plan runs by month, so weekly money is counted as about 4.3 weeks. |
| How sure | How sure are you of it? I can count on it. It comes and goes. |
| Job why | After tax. This is what you can plan with. |
| Payday helper | Your month will run from payday to payday. |
| Variable pay | It changes? Enter your lowest usual month. Extra comes later. |
| Costs title | What do you pay every month? |
| Costs why | Start from a list, then make it yours. Tick what applies, rename anything, add your own. |
| Short plan | Your plan is 80 short each month. Remove something or lower an amount. |
| Goals title | What do you want to save for? |
| Goals why | We'll show how long each goal takes at your pace. |
| Ready title | Your plan is ready |
| Ready action | Record my first entry |
| Skipped steps card | Finish setting up your plan. 2 steps left. |
| Already saved | Already saved, if any |
| Cover prompt | Groceries is 50 over. Cover the extra from: |
| Covered | Covered from Emergency fund. 12 days later for Goal A. |
| Verdict with cover | On track, with 50 drawn from savings. |
| Put back | Put 50 back |
| Offline | Couldn't reach the server. Your plan is saved on this phone and will send when you're online. |
| Welcome (sign in) headline | All your money, in one clear view. |
| Welcome (sign in) support | Plan your month. Know what is left to spend. Reach your goals. |
| Same door | New or returning, it is the same door. |
| Email title | What is your email? |
| Email why | We will sign you in, or create your account if you are new. |
| Password title and hint | Create a password. Use 10 or more characters. A few words in a row work well. |
| Password note | No capitals or symbols required. Length and uniqueness protect you better. |
| Leaked password | That password has appeared in a data leak. Please choose another. |
| Email code | Email me a sign-in code instead |
| Wrong password | That password doesn't match. Try again, or email me a sign-in code. |
| Lockout | Too many tries. We emailed you a code to get back in, or try again in 15 minutes. |
| Linking title | Connect Google to your account |
| Linking why | This email already has a MyFinances account. We emailed a 6-digit code to confirm it is you. After this, either way signs you in. |
| Two-step code | Open your authenticator app and type the 6-digit code for MyFinances. |
| Trust device | Trust this device for 30 days |
| Secure card title | Secure your account. Optional. |
| Two-step explainer | A code when you sign in on a new device. |
| Not now | Not now |
| Two-step setup | Scan with your authenticator app. Cannot scan? Enter this key. |
| Recovery codes | Save these codes. Each works once if you lose your phone. |
| Add own line | Add my own line: name, icon, group, amount |
