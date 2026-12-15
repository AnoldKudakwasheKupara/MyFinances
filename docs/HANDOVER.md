# MyFinances: where things stand, and how to carry on

Written 15 December 2026, just after version 3.8. Read this first in a new
Claude session, then `CLAUDE.md`. It holds no passwords, keys or personal
figures, and should stay that way.

**To start a new session:** open this project folder
(`C:\Users\ano\source\repos\MyFinances`) and say:

> Read docs/HANDOVER.md and carry on from where we stopped.

---

## 1. Where we are

| | |
|---|---|
| Live website | https://myfinances-rm5j.onrender.com, hosted on Render, database on Neon (PostgreSQL) |
| Live version | **3.8** (Android version code 43), commit `1f926a1` |
| Branches | `mobile-app` and `master` on GitHub are both at `1f926a1` |
| Tests | 329 of 329 pass (15 December 2026) |
| Not finished | The phone app's move to the new design: agreed, **not started** (section 4) |
| Not committed | `docs/logo-proposals/` (the logo drawings; only "D. Growing savings" was chosen). Leave it out of releases. |

The website has the new indigo and copper design. The phone app has the same
features and the new logo, but is still green and beige inside.

## 2. What the project is made of

| Folder | What it is |
|---|---|
| `MyFinances/` | The website and the API (`/api/v1`): ASP.NET Core, EF Core, PostgreSQL |
| `MyFinances.Contracts/` | The request and response types the website and phone share |
| `MyFinances.Mobile/` | The Android app, in .NET MAUI |
| `MyFinances.Mobile.Core/` | Phone logic that does not need a device |
| `MyFinances.Tests/` | The automated tests; they need PostgreSQL |
| `docs/` | Plans, the style direction and the design tokens |
| `scripts/` | Release, signing key and icon scripts |

Other documents: `README.md` (local setup), `ARCHITECTURE.md`,
`IMPROVEMENT-PLAN.md` (features: every phase is built),
`UX-IMPROVEMENT-PLAN.md` (the redesign and what is open),
`MOBILE-PLAN.md`, `ANDROID-RELEASE.md`, and
`style-direction/MyFinances-Style-Direction.html` (how everything must look).

## 3. What changed most recently

| Version | Change |
|---|---|
| 3.3 | Statement of financial position report; fixes to several pages |
| 3.4 | Adding to a saving goal can move the money from an account |
| 3.5 | Fix: a goal moves only the amount entered and never overdraws an account |
| 3.6 | Accounts the app makes for goals no longer show under Accounts |
| 3.7 | A repayment can be more than what is owed |
| 3.8 | New logo, "Growing savings", on the website and phone |

### Decisions the owner made (keep to these)

- **Saving is moving money, not spending it.** Putting money in a goal, or
  taking it out, is a transfer between accounts. It is never an expense or
  income. (`GoalService.PrepareAsync`)
- **Money set aside earlier stays where it is.** Only the amount being entered
  moves. One goal on the live site therefore shows more saved than its own
  account holds. The owner was asked and chose to keep those earlier entries,
  so this is not a bug: do not "repair" it.
- **Goal accounts are hidden** from the Accounts list and its "Total
  available", with a note of how much is set aside. They still count in net
  worth. (`Account.IsForGoal`; the API calls it `ForGoal`)
- **Paying back too much:** the loan settles at what was owed and the extra is
  interest, as income when money was lent and an expense when it was borrowed.
  (`DebtService.PayAsync`, `PeopleService.RepayAsync`)
- **The "No account" account** (`Account.IsAutomatic`) is hidden everywhere and
  left out of net worth. It is a different thing from a goal account.
- **The logo** is three rising bars and a copper coin. Its rules are in the
  style direction under "Logo & icons"; the artwork is
  `MyFinances/wwwroot/images/icon.svg`.

## 4. The next job: move the phone app to the new design

The owner asked for this on 15 December 2026. It was stopped before any file
changed, only to write this document. This is the visual foundation, not a
rearrangement of the screens.

1. **Colours.** Use the tokens in `docs/design-tokens/MyFinances.Tokens.xaml`
   in place of the old palette in `MyFinances.Mobile/Resources/Styles/Colors.xaml`
   and `Styles.xaml`, in light and dark.
2. **Colours written into the code.** Replace the old greens and beiges in:
   - `Pages/Lock/LockPage.cs`, `Pages/Lock/PinPad.cs`, `Pages/Lock/PinSetupPage.cs`
   - `Pages/Onboarding/OnboardingPage.cs`
   - `Pages/SignInPage.xaml` (the green header)
   - `ViewModels/DashboardViewModel.cs` (the tile tones)
   - `Services/Feedback.cs`
   - `Platforms/Android/Resources/values/colors.xml`

   Search for others; this list came from a first look.
3. **Fonts.** Replace Montserrat with Bricolage Grotesque (titles and big
   figures) and Manrope (everything else), as bundled static font files with
   their licences. The website has its own copies; its Montserrat `.ttf` files
   were once deleted by mistake and had to be restored, so leave those alone.
4. **Icons.** Replace the solid Font Awesome glyphs with the line icons in the
   style direction. List any that are left.

**It is done when** no old green or beige is left, text contrast is at least
4.5:1 in both themes, the Android build succeeds, the main pages have been seen
in light and dark on the test emulator, and "Build progress" in
`UX-IMPROVEMENT-PLAN.md` is updated. Show the owner screenshots and ask before
releasing.

### After that

- See how the new notification icon looks on a real phone (not yet seen).
- See the phone's welcome page with the new logo (not yet seen).
- See the 3.7 help text on the two repayment forms on screen (not yet seen).
- The open items in `UX-IMPROVEMENT-PLAN.md`: the phone's navigation with the
  "+" in the middle, the new onboarding, the sign-in security work, and a
  page-by-page check of the website's dark theme.

## 5. How to work here

### Rules

- **Pushing to `master` puts the change live.** Release only when the owner
  says so.
- No `Co-Authored-By` or "Generated with" lines in commits or pull requests.
- Anything visual follows the style direction and the tokens. If something is
  missing, add it there first.
- The two copies of `myfinances.tokens.css` (`docs/design-tokens/` and
  `MyFinances/wwwroot/css/`) must stay identical.
- Never print or commit passwords, the signing key or connection strings.
- Use simple, plain language with the owner. Ask before deleting or changing
  anything in the live data.
- When checking something in a browser, use Claude's own built-in browser, not
  the owner's Chrome.

### Branches

Recent work and every release since 3.3 came from **`mobile-app`**.
`CLAUDE.md` and `UX-IMPROVEMENT-PLAN.md` still name `ui-revamp`, the branch the
website redesign was done on; all of it is already in `mobile-app`. The local
`master` branch on this computer is far behind, so compare with
`origin/master` instead.

A colleague has also pushed redesign work straight to `master`. Always fetch
and merge `origin/master` before a release.

### Run and test

- Website: `dotnet run --project MyFinances --launch-profile http`, then
  http://localhost:5180. The database connection and a test account are in user
  secrets on this computer (see `README.md`).
- Tests: `dotnet test MyFinances.Tests/MyFinances.Tests.csproj`, about five
  minutes. They use the same user secret, or `MYFINANCES_TEST_DB` if it is set.
- Phone: `dotnet build MyFinances.Mobile/MyFinances.Mobile.csproj -f net10.0-android`.
- Emulator: use only `MyFinances_Test` on port 5560, and install with
  `-t:Install "-p:AdbTarget=-s emulator-5560"`. Never touch emulator-5554 or
  emulator-5570; other projects use them.

### Release

1. `git fetch`, and merge `origin/master` if it has anything new.
2. Run the tests.
3. `powershell -File scripts\release-apk.ps1 -Version 3.9`. It raises the
   version, builds and signs the app, and puts it in `MyFinances/wwwroot/app`.
4. Commit, then `git push origin mobile-app` and
   `git push origin mobile-app:master`.
5. Wait about two minutes for Render. Check that `/app/latest.json` shows the
   new version and that the sign-in page opens. Phones update themselves.

## 6. What does not move to a new Claude account

- **This conversation.** This document stands in for it.
- **Task cards,** such as "Move the phone app to the indigo design". Its full
  brief is section 4.

These belong to the computer, not to Claude, so they keep working here but are
**not** on GitHub. On another computer they must be copied or set up again:

- The signing key folder, `%USERPROFILE%\.myfinances`. **Keep a safe backup.**
  Without it, installed phone apps cannot be updated.
- The user secrets for local runs.
- GitHub sign-in, needed to push.
