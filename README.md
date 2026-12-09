# MyFinances

A personal finance web app: accounts, income, expenses, transfers,
budgets, savings goals, debts, bills, assets and reports, in every
currency you use. ASP.NET Core MVC on .NET 10 with ASP.NET Identity and
EF Core on PostgreSQL (Neon), hosted on Render — set up the same way as My
Intellego (`HrPortal`).

The architecture, schema and money rules are in
[`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

## What it does

- **Dashboard** — available balance, income, expenses and net worth with
  change on the previous period; income vs expenses by month, quarter
  or year; a spending doughnut; balances; recent transactions; budgets;
  goals; bills due; a period summary; quick actions.
- **Transactions** — income, expenses and transfers (including between
  currencies) with receipts, search, filters, sorting, paging and CSV
  export. Each income or expense can name who paid or was paid.
- **Payers & payees** — employers, relatives, shops, your church: what
  you received from and paid to each, and their debts.
- **Household** — who spent it: each expense can name someone in the
  household (the account holder included), and spending adds up per person.
  An expense with nobody named is "not recorded", never guessed.
- **Habits** — mark spending categories such as alcohol, betting or
  takeaways as habits, with an optional monthly limit; the dashboard shows
  each one this month against its limit and the year so far.
- **Accounts** — bank, mobile money, cash, savings, investment. Balances
  are always worked out from the opening balance and the ledger.
- **Monthly plan** — the income you expect and where it goes each pay
  cycle (payday to payday), as amounts or a share of income. Planned
  saving is worked out, never typed. The month view shows each line's
  planned, spent, left and projected figures, income received and still
  expected, and a verdict: on track, at risk or off plan. Changes start
  from this cycle or the next, so past cycles never change. A first plan
  can be made from your budgets.
- **Allowances, giving and rebalancing** — a line with a ceiling is an
  allowance that may stretch, and every stretch shows what it costs your
  saving. Giving lines can be split into sub-lines for a church or a
  relative. Standing arrangements with family (monthly, per term, yearly
  or case by case) show paid against agreed and what went outside them.
  "Move X from A to B" changes one cycle only, can be undone, and asks
  first when it comes out of saving.
- **Savings and goal timelines** — your saving rate, what you saved this
  cycle, this year and in all (savings, investments and goals, each
  counted once) and the last twelve cycles. Goals sit in order: planned
  saving fills the first one not yet funded, then the next, and each
  shows when it is reached at the plan and at your pace (both
  estimates). An emergency fund with a suggested target from your
  essentials, sinking funds for costs that come round, a payday transfer
  you confirm with one tap, extra income given a home, and the days an
  overspend delays your first goal.
- **Starting position and covers** — say where you stand today: balances
  on a date, what each goal already holds, investments and who owes whom,
  and the date your records start from; a goal never earmarks more than
  its account holds. When a line goes over, choose what covers it:
  another line, the emergency fund, a goal (put it back later), next
  cycle's plan, or leave it over; the month view and verdict say so.
- **Money coming in, for everyone** — a job, a business, side work, an
  allowance, help from family, grants or investments, weekly to yearly
  or whenever it comes, with a lowest usual amount the plan counts on,
  and a starter plan for a learner on an allowance.
- **Budgets, savings goals, debts & loans, bills** — budgets stay as
  budget history; goals, debts and bills with warnings,
  progress, principal/interest split, pay-once bills and reminders.
- **Assets & liabilities** — valuations over time, what each asset cost (the amount put in plus
  the spending of the projects that build it) with its gain or loss, and net worth month by month.
- **Projects** — a budget for building, an event or a small business: spent and left, items
  needed and bought, spending by category, and for a business its sales, costs and result.
  Spending is tagged to a project in quick add or on the entry form.
- **People** — who owes you and whom you owe, one row per person with the
  net in each currency, due dates and an overdue badge; lend and borrow
  from quick add, a repayment in one tap (or part of it with a note), a
  reminder to ask for repayment, a gentle note when lending again to
  someone who still owes you, and "Was this a gift or a loan?" when the
  same person is paid again and again.
- **Watch list and reviews** — "What needs attention?" on Home and the
  phone: up to five facts in your own numbers (a line running out, income
  late, a bill the account cannot cover, a debt overdue and more), each
  with one action, every rule with its own on/off and threshold. A
  monthly review of plan against actual with raise, hold or cut for the
  biggest overruns (changing the plan from the next cycle), a year-end
  review with a PDF, an optional "Was it planned?" tag on spending, and
  at most one saving tip a week (general guidance, never advice), with a
  benchmark, a "What if I saved more?" slider and a suggested split of
  extra money on the Save view.
- **Capture** — regular entries (rent, pay, support sent home) that wait
  for you to confirm, change or skip each one and are never posted on
  their own; imports from a CSV or Excel file (debit and credit columns
  too) or a pasted statement, all waiting in review, with entries that
  look like ones you already have flagged; rules learned from your
  corrections; a balances sheet as your starting position; Undo after
  saving and an edit history on each entry; a note of days with nothing
  recorded on the month view; and an eye that hides every amount on
  screen. Every download says it holds personal data.
- **Sharing and insights** — invite a partner to see the plan lines and
  goals you choose, read-only, with their own account (nothing is shared
  until you share it, and either of you can stop at any time); insights
  on how each group's share of spending has moved, the biggest changes
  and costs that come at the same time each year; and an Android widget
  with what is left to spend this cycle.
- **Reports** — twenty-four reports, including a statement of financial position (assets and liabilities, current and non-current, beside a year before), spending insights, including planned, unplanned and impulse spending, plan vs actual, project spending, investments (put in, value, gain or loss), family support and giving, spending by group (needs, family
  support, giving…), income by source, spending by recipient, spending by
  household member, habit spending, the saving rate and who owes whom, each exportable to CSV and PDF with exactly
  the figures shown.
- **Settings** — main currency, date format, financial year, budget
  thresholds, theme, reminders, categories, exchange rates and a full
  data download.
- **Accounts for anyone** — open sign-up, with a password or with
  Google, GitHub, Facebook or X; every person sees only their own
  records.

## First run on a new machine

You need the .NET 10 SDK and PostgreSQL 16 or later, with a login that
may create databases. Create one once, as the `postgres` superuser:

```sql
CREATE ROLE myfinances_dev LOGIN CREATEDB PASSWORD 'choose-a-password';
```

(On the original development machine the existing `hrportal_dev` login
is used instead; any login with `CREATEDB` works.)

Put the connection string in user secrets, which live outside the
repository — a password must never go in `appsettings.json`:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=MyFinances;Username=myfinances_dev;Password=choose-a-password" --project MyFinances/MyFinances.csproj
```

Run it:

```bash
dotnet run --project MyFinances/MyFinances.csproj --launch-profile http
```

and open <http://localhost:5180>. On startup the app applies any pending
migrations, which **creates the `MyFinances` database if it does not
exist**. Choose **Create an account** to sign up; your account starts
with the default income and expense categories in the currency you
pick.

### If the database will not open

The startup log names the database and host it tried. Check that
PostgreSQL is running, that the login exists and has `CREATEDB`, and
that the password matches. `ConnectionStrings__DefaultConnection` as an
environment variable works in place of user secrets, and so does a
`postgres://user:password@host:5432/database` address in `DATABASE_URL`.

## Tests

```bash
dotnet test
```

The tests create a throwaway database next to yours (named
`myfinances_test_…`), apply the migrations, run, and drop it. They use
the same user secret as the app, or `MYFINANCES_TEST_DB` if set. Your
own data is never touched.

The solution includes the Android app, so building all of it needs the
Android tools below. To test only the website: `dotnet test
MyFinances.Tests`.

## Android app

`MyFinances.Mobile` is the Android app (.NET MAUI). It signs in to the
website and uses its JSON API under `/api/v1`, with the request and
response models shared through `MyFinances.Contracts`. It does
everything the website does, records changes without a connection and
sends them later, and turns the website's reminders into phone
notifications. It ships as one APK,
[`MyFinances/wwwroot/app/MyFinances.apk`](MyFinances/wwwroot/app/MyFinances.apk):
copy it to a phone, install, sign in, and it keeps itself up to date
from the website. How to run it and how it fits together:
[`docs/MOBILE-PLAN.md`](docs/MOBILE-PLAN.md). Installing, updating and
releasing a new version:
[`docs/ANDROID-RELEASE.md`](docs/ANDROID-RELEASE.md).

## Database changes

`dotnet-ef` is pinned in the repository's tool manifest:

```bash
dotnet tool restore
```

```bash
dotnet ef migrations add <Name> --project MyFinances/MyFinances.csproj
```

The migration is applied automatically the next time the app starts.

## Hosting: Render + Neon

Both are free and need no card:

- **[Neon](https://neon.tech)** holds the PostgreSQL database. Its free
  plan does not expire; the database pauses after five idle minutes and
  wakes on the next request in about a second. It holds 0.5 GB.
- **Render** runs the app from the [`Dockerfile`](Dockerfile), as
  described in [`render.yaml`](render.yaml). The free web service sleeps
  after 15 minutes without visits; the next visit takes about a minute.

Setting it up once:

1. In Neon, create a project in **AWS Europe (Frankfurt)**, next to
   Render's Frankfurt region. On the project dashboard choose
   **Connect**, turn **Connection pooling off** (the app pools its own
   connections and runs migrations), and copy the connection string,
   `postgresql://…?sslmode=require…`.
2. In Render choose **New → Blueprint**, pick this repository, and paste
   that string as `DATABASE_URL` when asked. Every push to `master`
   redeploys; the first start creates all the tables.

The sign-in keys are kept in the database, so restarts do not sign
anyone out. Render ends HTTPS at its proxy; the blueprint sets
`ForwardedHeaders__Enabled` so the app reads the forwarded headers, and
cookies are HTTPS-only. Dates follow Harare time whatever zone the
server is in.

There is no disk on the free web service, so **uploaded receipts are
lost** whenever it restarts or redeploys; everything else is in the
database. For receipts that last, move the service to a paid plan and
give it a disk:

```yaml
    plan: starter
    disk:
      name: app-data
      mountPath: /app/App_Data
      sizeGB: 1
```

Settings you may want under the service's **Environment** tab:

| Variable | Purpose |
| --- | --- |
| `Registration__Enabled` | `false` closes sign-up to new people (default `true`) |
| `Email__Enabled` | `true` turns on email; sign-up then asks people to confirm their address |
| `Email__Delivery` | `Smtp`, `Graph` (Microsoft 365) or `File` |
| `Email__FromAddress`, `Email__FromName` | the sender |
| `Email__Host`, `Email__Port`, `Email__UserName`, `Email__Password` | for SMTP |
| `Email__TenantId`, `Email__ClientId`, `Email__ClientSecret` | for Microsoft Graph, as set up for My Intellego |
| `Email__PortalBaseUrl` | the public address, used in links in emails |

Until email is enabled, password reset links cannot be sent, accounts
need no confirmation, and reminders are shown in the app only.

### Signing in with Google, GitHub, Facebook or X

The sign-in and sign-up pages offer a button for each provider whose
keys are set, and none for the others. For each one, register an app
with the provider, give it the callback address below (your own
address, if it differs), and put its two keys under the service's
**Environment** tab:

| Provider | Where to register | Callback address | Variables |
| --- | --- | --- | --- |
| Google | [Google Cloud Console](https://console.cloud.google.com/apis/credentials) → Create credentials → OAuth client ID → Web application | `https://myfinances-rm5j.onrender.com/signin-google` | `Authentication__Google__ClientId`, `Authentication__Google__ClientSecret` |
| GitHub | [GitHub → Settings → Developer settings → OAuth Apps](https://github.com/settings/developers) | `https://myfinances-rm5j.onrender.com/signin-github` | `Authentication__GitHub__ClientId`, `Authentication__GitHub__ClientSecret` |
| Facebook | [Meta for Developers](https://developers.facebook.com/apps) → Create app → Facebook Login | `https://myfinances-rm5j.onrender.com/signin-facebook` | `Authentication__Facebook__ClientId` (App ID), `Authentication__Facebook__ClientSecret` (App secret) |
| X | [X Developer Portal](https://developer.x.com/en/portal/dashboard) → project app → User authentication settings, OAuth 2.0, type *Web App* | `https://myfinances-rm5j.onrender.com/signin-twitter` | `Authentication__X__ClientId`, `Authentication__X__ClientSecret` (the OAuth 2.0 client keys) |

Saving the variables restarts the service and the button appears.
Locally, set the same keys with `dotnet user-secrets set
"Authentication:Google:ClientId" "…"` and use `http://localhost:5180`
in the callback address.

The first time someone signs in with a provider, they confirm their
name, email and main currency and get an account with no password. X
does not share email addresses, so people coming from X type theirs.
An email that already has an account is not joined to the provider
automatically, since that would hand the account to whoever controls
the provider login: its owner signs in with their password and links
the provider under *My profile → External logins*.

## Backups and recovery

- **Database.** Neon can restore the database to an earlier moment
  within its history window (short on the free plan) from the project's
  **Restore** page. For
  your own copy, take one from any machine with the PostgreSQL client:

  ```bash
  pg_dump --format=custom --no-owner --file=myfinances.dump "<Neon connection string>"
  ```

  and restore into an empty database with
  `pg_restore --no-owner --dbname="<database URL>" myfinances.dump`.
- **Files.** Receipts live under `App_Data/receipts`. On the free plan
  that folder is wiped on every restart; with a disk, Render snapshots
  it daily.
- **Each person's own copy.** *Settings → Download all my data* gives a
  zip with every record as JSON, the ledger as CSV and all receipts.

## Security

- Every financial table carries its owner. Query filters hide other
  people's rows and saving a row for anyone else is refused, on top of
  the checks in each service.
- All pages need a sign-in except the sign-in pages themselves; forms
  carry antiforgery tokens; sign-in, sign-up and reset are rate limited;
  five wrong passwords lock an account for 15 minutes; idle sessions end
  after 15 minutes. Two-factor sign-in is available under *My profile*.
- Receipts are PDF, JPG, PNG or WebP up to 5 MB, checked by their first
  bytes, stored outside the web root under random names and only served
  to their owner.
- Responses carry a content security policy and refuse framing.
- No secrets are in the repository: connection strings and mail
  credentials come from user secrets or environment variables.

## Limitations

- Exchange rates are typed in by hand; there is no rate feed. Totals
  leave out amounts with no rate and say so.
- Exports are CSV (which opens in Excel) and PDF; there is no `.xlsx`.
- Bills advance by calendar months, so a bill due on the 31st moves to
  the last day of shorter months and stays there.
- A savings goal contribution can only move money between accounts in
  the goal's currency; record the exchange as a transfer first.
- Reminder emails are a once-a-day digest; there are no push or SMS
  notifications.
