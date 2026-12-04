# MyFinances design tokens

One look for the phone app and the website. These files were generated from the
style guide (`docs/style-direction/MyFinances-Style-Direction.html`), so the
guide and the code start in step. Change the guide and these files together.

| File | Use it in |
|---|---|
| `myfinances.tokens.json` | Anything else (design tools, scripts, tests) |
| `myfinances.tokens.css` | The ASP.NET Core MVC site: CSS variables, light and dark, plus small `mf-` components |
| `MyFinances.Tokens.xaml` | The .NET MAUI app: colours, sizes and styles for light and dark |

Read the guide first (one file, `docs/style-direction/MyFinances-Style-Direction.html`). It shows every token, component, screen and chart. This page only says
how to plug them in.

## Web setup

1. Copy `myfinances.tokens.css` to `wwwroot/css/` and link it before `site.css`.
2. Self-host the two fonts (open licence, Google Fonts): Bricolage Grotesque
   (titles and big figures) and Manrope (everything else). Do not load them from
   a CDN in production.
3. Light is the default. Dark follows the system, and `data-theme="dark"` or
   `"light"` on `<html>` forces one.
4. Use tokens, never hex values:

```css
.my-panel { background: var(--surface); color: var(--ink); border-radius: var(--r-lg); }
```

Components use the `mf-` prefix so they never collide with Bootstrap:
`mf-btn` (`--primary`, `--outline`, `--soft`, `--ghost`, `--danger`, `--add`),
`mf-card`, `mf-field` (with `mf-field__label`, `mf-field__row`, `mf-eye`),
`mf-badge`, `mf-plan`, `mf-amt`, `mf-pager`.

## Mobile setup (.NET MAUI)

1. Add `MyFinances.Tokens.xaml` to `Resources/Styles/` and merge it in `App.xaml`.
2. Register the two fonts in `MauiProgram.cs` as `MfDisplay` and `MfUi`.
3. Use styles by key: `MfPage`, `MfCard`, `MfHeroCard`, `MfField`, and the
   colour keys, which switch with the system theme.

The guide's Build kit section has copy-and-paste snippets for both.

## Old names to new names

The current app uses ad hoc colours. Map them as you touch each screen:

| Old | New token |
|---|---|
| Page background | `--bg` / `Background` |
| Card or panel | `--surface` / `Surface` |
| Main text | `--ink` / `Ink` |
| Secondary text | `--muted` / `Muted` |
| Primary button | `--brand` with `--on-brand` |
| Add button (the "+" only) | `--accent` |
| Money in | `--in` on `--in-bg` |
| Over plan, errors | `--over` on `--over-bg` |
| Running close to plan | `--amber` on `--amber-bg` |

## Rules every screen follows

These are the project rules. A screen that breaks one is not finished.

1. **Responsive on every device.** Works from a 360 px phone to a wide desktop.
   Fluid grids, charts that scale, tables that stack or page, 44 px (web) and
   48 dp (phone) touch targets. Test at 360, 768 and 1400 px.
2. **Page long tables.** Tables and lists with a lot of data use a Previous and
   Next stepper ("Page 2 of 7", "Showing 11 to 20 of 64"), not long scrolling or
   sideways scrolling. Small counts use a stepper too.
3. **No emoji and no dashes** in the product. Use the one line-icon set.
   Amounts keep a real minus sign.
4. **Colour means one thing.** Spending is ink with a minus sign. Red is only
   for over plan and errors. Status always has a word or an icon.
5. **Every password box has the show and hide eye.** No confirm box.
6. **Everything the person lists is theirs.** Cost lines, categories and goals
   can be renamed, deleted, reordered and added.
7. **Built for everyone.** Never assume a salary, an adult or one income.
8. **Facts, not blame.** Plain words, the cost shown, no scolding.
9. **Navigation shows where you are.**

## Regenerating

The three files were produced by a small generator that reads the guide's CSS and
checks that the files match it. That generator is not in the repository yet.
Until it is added, change a colour or size in the guide and in these three files
in the same commit.
