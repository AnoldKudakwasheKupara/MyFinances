# MyFinances

## Git rules

- Never add a `Co-Authored-By` trailer (or any "Generated with Claude Code" attribution line) to commit messages or PR bodies in this repo.

## Where the work stands

Start with `docs/HANDOVER.md`: the current state, the next job, and how to run and release. Where it differs from the paragraph below (the branch, for one), it is the newer.

The UI revamp is tracked in `docs/UX-IMPROVEMENT-PLAN.md` (see "Build progress" and "Handover: where we stopped and how to continue") and the feature plan in `docs/IMPROVEMENT-PLAN.md`. Work happens on the `ui-revamp` branch. Merging to `master` deploys to production on Render, so only merge when the user asks.

## UI and style direction

The style direction in `docs/` is the single source of truth for how the app looks. It applies to every new feature, page, component and chart, on web and mobile.

- Reference: `docs/style-direction/MyFinances-Style-Direction.html` (living style guide, example screens and charts guide) and `docs/UX-IMPROVEMENT-PLAN.md`.
- Tokens: `docs/design-tokens/` (`myfinances.tokens.css` for web, `MyFinances.Tokens.xaml` for mobile, `myfinances.tokens.json` as the source). Use these tokens for colours, type, spacing, radius and shadows. Do not hard-code values.
- Before adding or changing anything visual, open the style direction and the example pages and follow what is there: layout, components, copy tone, icons (one icon family, no emoji) and chart styles.
- If something you need is not in the style direction, add it to the style direction first (and to the tokens if it needs a new value), then build it. Do not invent a one-off style in a page.
- Keep contrast verified and keep web and mobile consistent with each other.
