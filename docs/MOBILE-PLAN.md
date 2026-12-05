# MyFinances for Android — plan

Decided on 2 December 2026:

| Question | Decision |
| --- | --- |
| How it is built | .NET MAUI in C#, so the app shares its models with the website |
| Phones | Android first; iPhone later (needs a Mac or a cloud build and an Apple developer account) |
| What it does | Everything the website does: every module and all twenty-three reports |
| Without signal | Record now, send later; everything last seen stays readable |

## How the pieces fit

```
MyFinances.Contracts   shared request/response models (plain C#, no ASP.NET)
        ▲                         ▲
MyFinances (website)       MyFinances.Mobile (MAUI, Android)
  /api/v1/... JSON           calls the API, keeps an offline copy
  same services as the       and a queue of changes in SQLite
  pages use
```

- **One set of money rules.** The API calls the same services the pages
  call (`LedgerService`, `BudgetService`, `ReportService`, …). The app
  never works out a balance, budget or report on its own: it shows what
  the server worked out, plus its own not-yet-sent entries marked as
  pending.
- **Sign-in.** Email and password (and the two-factor code, if turned
  on) return a bearer token and a refresh token, stored in Android's
  secure storage. Tokens are signed with the same keys the site already
  keeps in the database, so restarts do not sign anyone out. Lockout,
  the per-address sign-in limit and the open-registration switch apply
  exactly as on the site. Google, GitHub, Facebook and X sign-in come
  later, through the phone's browser.
- **Offline.** Every change the app sends carries an `Idempotency-Key`
  header made on the phone; the server keeps the first answer for each
  key (table `ApiRequests`), so a change sent again after a lost answer
  returns that answer instead of being made twice. Transactions and
  accounts also carry an id made on the
  phone (`ClientId`). The server stores it with a unique index, so a
  change sent twice — after a dropped connection, say — is recorded
  once. Changes wait in a queue on the phone and are sent in order when
  the connection returns; anything the server refuses (an account
  deleted on the website meanwhile, say) is shown to the person to fix
  or discard, never silently dropped. Reads are cached so every screen
  opens without signal, showing when it was last brought up to date.
- **Look.** The same as the website and HR Portal: green and beige,
  gold buttons, Montserrat, Font Awesome icons, light and dark.

## Running it

You need the .NET 10 SDK with the `maui-android` workload, JDK 17,
and the Android SDK with an emulator (in `%LOCALAPPDATA%\Android\Sdk`,
with `ANDROID_HOME` pointing at it). The emulator used so far is
`MyFinances_Pixel_7` (Android 16).

1. Start the website as usual (`dotnet run --project
   MyFinances/MyFinances.csproj --launch-profile http`).
2. Start the emulator: `emulator -avd MyFinances_Pixel_7`.
3. Build, install and open the app:
   `dotnet build MyFinances.Mobile -t:Run -f net10.0-android`.

A development build of the app talks to `http://10.0.2.2:5180`, which
is how the emulator reaches the website on this computer. Plain http is
allowed to that address only; a release build asks for an `https`
address and refuses anything else. **Server → Change** on the sign-in
page points the app elsewhere.

## Where it stands

| Phase | State |
| --- | --- |
| 1. API foundation | Done: sign-in, refresh, accounts, categories, transactions, receipts, dashboard; tested over HTTP |
| 2. App shell | Done: sign-in (with two-factor code), secure tokens and refresh, the green menu, the dashboard with chart, light and dark, last copy shown offline |
| 3. Money | Done: accounts list, account screen and form; transactions with search and filters; add, edit and delete expenses, income and transfers (across currencies); receipts from the camera or files; changes saved on the phone offline and sent when the connection returns, each once only |
| 4. Planning | Done: budgets (by month, with history), savings goals (contributions and withdrawals, optionally moving money between accounts), debts and loans (payments split into principal and interest), bills (pay, skip, undo), assets and liabilities with the net worth statement; every change can be made offline and is sent once |
| 5. Reports and settings | Done: the seventeen reports with their charts and date choices, CSV and PDF through the share sheet; categories, exchange rates, settings, the data download, closing the account; the website's reminders as phone notifications, checked every few hours |
| 6. Release | Done: one signed APK (`MyFinances/wwwroot/app/MyFinances.apk`, version 1.0) with the website's address built in, which updates itself from the website as Fiscal Star does; `scripts/release-apk.ps1` makes each new version. See [ANDROID-RELEASE.md](ANDROID-RELEASE.md) |
| Savings (improvement plan, phase 4) | Done: the Savings screen (from More) with the saving rate, saved this cycle, this year and so far, the twelve-cycle trend, goals in order with up and down, pause and resume, plan and pace dates, payday transfers confirmed with one tap, extra income placed in a goal or left as buffer, the emergency fund and sinking fund templates; the goal form's kind, due date and months of cover; the goal screen's dates, payday transfer setup, yearly check and earlier targets; "Set aside this cycle" in the month view; and the days an expense delays the first goal in quick add's toast |
| Starting position, covers and income kinds (improvement plan, 4.18 and 4.19) | Done: the Starting position screen (from More and the Save view) for balances on a date, already saved per goal, investments, people and the ledger start, sent through the outbox; "Cover it" on quick add's toast and a cover sheet on the transaction screen (another line, the emergency fund, a goal, next cycle's plan, or leave it over), "Put it back" and undo; "Covered from …" and the verdict in the month view; drawdowns and months of cover on the goal screens; the plan form's income kinds, how often, lowest usual amount, Counted or Extra summary and the learner template (online only) |
| Capture and polish (improvement plan, phase 8) | Done: Regular entries (from More, and a "waiting" badge on the dashboard card) with confirm as it is, change, or skip, sent through the outbox with a `ClientId`; Import (from More): a CSV or Excel file picked on the phone or a pasted statement, the review list with likely duplicates flagged, row corrections that teach rules, post and discard, and the rules list (changing the column mapping is left to the website, and the screen says so); Undo on the quick-add toast for 8 seconds and the edit history with "Undo last save" on the transaction screen; the full form gains the "outside the usual arrangement" switch and the intent suggestion and keeps what was typed when something is refused; the Plan month shows the unrecorded days; an eye that hides every amount, kept on the device; the learning template still needs a connection and says so |

## Design round (version 1.1)

- **Bottom tabs**: Home, Activity, Budgets, Reports, More; the rest of the website's sections are under More.
- **Quick add** from the round gold "+" on every list (and by long-pressing the app icon): amount on the app's own number pad, category tiles with the most used first, account and date chips, Repeat last, receipt. "More details" opens the full form with what was typed.
- **One title per screen**; each screen's explanation sits behind the ⓘ in the top bar.
- **Sync sign** in the top bar (cloud, cloud with arrow, warning, offline), tap to send now.
- **Swipe a transaction** left to edit or delete; deleting shows Undo for five seconds instead of asking first.
- **Saved / Undo messages** at the bottom, with a light buzz.
- **Grey placeholder rows** while a screen loads for the first time.
- **Hide amounts**: the eye on Home (or on every opening, in Settings → Security).
- **App lock**: a 4–6 digit PIN, with fingerprint or face where the phone has it; asks on opening and after a minute away; blocks screenshots while on.
- **Settings** as short pages: Profile, Security, Money & dates, Budgets & bills, Notifications, Appearance, Your data, App version.
- **Home-screen widget** with the balance, this month's spending and "+ Add".
- **Plan widget** with what is left to spend this cycle, the verdict and the days left ("Hidden" when amounts are hidden; a tap opens the Plan page).
- **Sharing** (Settings › Sharing), **Shared household** and **Insights** (More), as on the website; sharing changes need a connection.
- **Bill reminders** have Mark paid and Snooze (until the next morning) on the notification.
- **First-run guide** for someone with no accounts: currency, first account, optional budget.
- **Accessibility**: 48 dp touch targets, darker grey text, descriptions on icon-only buttons.

## Updates that install themselves (version 1.9)

The app installs its updates through Android's package installer. The
first time, Android asks once to let MyFinances install apps, and once
more to confirm. After that, on Android 12 and later (with
`UPDATE_PACKAGES_WITHOUT_USER_ACTION`), each new version goes in by
itself when the person leaves the app; the next opening is the new
version. Releasing is `scripts/release-apk.ps1`, commit and push: Render
serves the new APK and every phone picks it up.

## Phases

Each phase ends with something that runs and is tested.

1. **API foundation (website).** `MyFinances.Contracts`; bearer sign-in,
   refresh and sign-out; `/api/v1/me`; accounts and transactions
   (list, search, add, edit, delete, receipts) with `ClientId`
   idempotency; integration tests against PostgreSQL.
2. **App shell.** Android SDK and emulator; `MyFinances.Mobile` project;
   sign-in, secure token storage, sidebar-style menu, dashboard, light
   and dark.
3. **Money.** Accounts, transactions with camera receipts, transfers
   between currencies, search and filters; the offline queue and cache.
4. **Planning.** Budgets, savings goals, debts and loans, bills and
   recurring payments, assets and liabilities — the API for each, then
   the screens, all able to queue offline.
5. **Reports and settings.** The seventeen reports on screen, CSV and PDF
   downloads through the share sheet; categories, exchange rates,
   settings, profile, data download, closing the account; reminders as
   phone notifications.
6. **Release.** App icon and splash, signing key, version numbers,
   Google Play internal testing. Release builds already leave out the
   `10.0.2.2` exception (debug builds swap in
   `Platforms/Android/DebugResources/xml/network_security_config.xml`).

## Before it can go to real users

- **A server the app can reach.** Locally the emulator reaches the
  development site at `http://10.0.2.2:5180`. A release needs the
  website on Render with its Neon database (see README) and
  HTTPS.
- **Google Play developer account** (one-off US$25) to publish, and a
  signing key kept safe outside the repository: losing it means the
  app can never be updated.
