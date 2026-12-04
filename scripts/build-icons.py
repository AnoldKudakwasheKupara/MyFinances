#!/usr/bin/env python3
"""Build the web icon set from Lucide (ISC licence).

One line-icon family for the whole product: 24 px grid, 2 px round strokes,
the same drawing rules as the style guide's own icons.

    python scripts/build-icons.py <path to lucide-static/icons>

Writes:
  docs/design-tokens/myfinances.icons.json            name -> svg inner markup
  MyFinances/wwwroot/css/icons.css                    the .bi-* names drawn as masks
  docs/style-direction/MyFinances-Style-Direction.html  adds missing <symbol>s to the guide's sprite

Views keep writing <i class="bi bi-wallet2"></i>. The old Bootstrap Icons names
are kept as the app's icon names (categories and goals store them), and each
one is drawn with the Lucide glyph below. Add an icon here, rerun, commit.
"""
import json, re, sys, urllib.parse
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

# app icon name -> Lucide icon
MAP = {
 "airplane": "plane", "alarm": "alarm-clock", "archive": "archive",
 "arrow-counterclockwise": "rotate-ccw", "arrow-down-left": "arrow-down-left",
 "arrow-down-short": "arrow-down", "arrow-left-right": "arrow-left-right",
 "arrow-repeat": "repeat", "arrow-right": "arrow-right", "arrow-up-right": "arrow-up-right",
 "arrow-up-short": "arrow-up", "bag": "shopping-bag", "bag-heart": "shopping-bag",
 "bank": "landmark", "bar-chart": "chart-column", "bar-chart-line": "chart-no-axes-column",
 "basket": "shopping-basket", "bell": "bell", "book": "book-open",
 "box-arrow-in-down-left": "square-arrow-down-left", "box-arrow-right": "log-out",
 "box-arrow-up": "upload", "box-arrow-up-right": "external-link", "box-seam": "package",
 "briefcase": "briefcase", "bus-front": "bus", "calendar-check": "calendar-check",
 "calendar-day": "calendar", "capsule": "pill", "car-front": "car", "cart": "shopping-cart",
 "cash-coin": "coins", "cash-stack": "banknote", "check-circle": "circle-check",
 "check2": "check", "check2-circle": "circle-check", "chevron-down": "chevron-down",
 "chevron-left": "chevron-left", "chevron-right": "chevron-right", "controller": "gamepad-2",
 "credit-card": "credit-card", "cup-hot": "coffee", "currency-exchange": "arrow-right-left",
 "dash": "minus", "dash-circle": "circle-minus", "dash-lg": "minus", "database": "database",
 "download": "download", "droplet": "droplet", "envelope": "mail",
 "exclamation-octagon": "octagon-alert", "exclamation-octagon-fill": "octagon-alert",
 "exclamation-triangle": "triangle-alert", "exclamation-triangle-fill": "triangle-alert",
 "eye": "eye", "eye-slash": "eye-off", "filetype-csv": "file-spreadsheet",
 "filetype-pdf": "file-text", "film": "film", "flag": "flag", "fuel-pump": "fuel",
 "funnel": "funnel", "gear": "settings", "gift": "gift", "graph-up-arrow": "trending-up",
 "hash": "hash", "heart": "heart", "heart-pulse": "heart-pulse", "hourglass-bottom": "hourglass",
 "hourglass-split": "hourglass", "house": "house", "house-door": "house", "house-heart": "house",
 "info-circle": "info", "key": "key-round", "laptop": "laptop", "lightning-charge": "zap",
 "link-45deg": "link", "list": "menu", "list-check": "list-checks", "list-ul": "list",
 "lock": "lock", "moon": "moon", "mortarboard": "graduation-cap", "music-note": "music",
 "paperclip": "paperclip", "paw": "paw-print", "pencil": "pencil", "people": "users",
 "percent": "percent", "person": "user", "person-circle": "circle-user", "person-down": "user-minus",
 "phone": "smartphone", "pie-chart": "chart-pie", "piggy-bank": "piggy-bank",
 "plus-circle": "circle-plus", "plus-lg": "plus", "receipt": "receipt", "rocket-takeoff": "rocket",
 "safe2": "vault", "scissors": "scissors", "search": "search", "shield-check": "shield-check",
 "shield-lock": "lock-keyhole", "shop": "store", "signpost-split": "signpost",
 "skip-forward": "skip-forward", "sliders": "sliders-horizontal", "speedometer": "gauge",
 "speedometer2": "gauge", "sun": "sun", "tag": "tag", "tags": "tags", "three-dots": "ellipsis",
 "tools": "wrench", "trash3": "trash-2", "wallet2": "wallet", "water": "waves", "wifi": "wifi",
 "x-lg": "x", "bullseye": "target", "keyboard": "keyboard", "journal-text": "notebook-text", "shield": "shield", "1-circle": "circle-dot", "2-circle": "circle-dot", "diagram-3": "network",
}

# page head tile per section, and the sidebar chevron
SECTIONS = {
 "Transactions": "arrow-left-right", "Accounts": "landmark", "Budgets": "chart-pie",
 "Goals": "piggy-bank", "Debts": "hand-coins", "Bills": "calendar-check", "Holdings": "vault",
 "Reports": "chart-column", "Settings": "settings", "Categories": "tag",
 "ExchangeRates": "arrow-right-left", "Notifications": "bell", "Counterparties": "users",
 "Plan": "target", "Household": "users",
}
DEFAULT_SECTION_ICON = "user"
LIGHT_INK, DARK_INK = "#2F3B8F", "#B4BFFF"   # --brand-ink, light and dark


def main(src):
    icons = Path(src)
    need = set(MAP.values()) | set(SECTIONS.values()) | {DEFAULT_SECTION_ICON, "chevron-right"}
    inner = {}
    for name in sorted(need):
        f = icons / f"{name}.svg"
        if not f.exists():
            sys.exit(f"Lucide has no icon called '{name}'")
        m = re.search(r"<svg[^>]*>(.*)</svg>", f.read_text(encoding="utf-8"), re.S)
        inner[name] = re.sub(r"\s+", " ", m.group(1)).strip()

    (ROOT / "docs/design-tokens/myfinances.icons.json").write_text(
        json.dumps({"source": "Lucide (ISC)", "viewBox": "0 0 24 24", "stroke": 2, "icons": inner}, indent=1) + "\n",
        encoding="utf-8")

    def uri(name, color="black"):
        svg = ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" '
               f'stroke="{color}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">{inner[name]}</svg>')
        return 'url("data:image/svg+xml,' + urllib.parse.quote(svg, safe="/:=\"' ()@!*,;") .replace('"', "%22") + '")'

    out = ["/* Icons. GENERATED by scripts/build-icons.py from Lucide (ISC). Do not edit by hand.",
           "",
           "   One line-icon family: 24 px grid, 2 px round strokes, drawn in the text colour.",
           "   Views keep writing <i class=\"bi bi-wallet2\"></i>; those names are the app's icon",
           "   names (categories and goals store them), each drawn with the glyph listed in",
           "   the script. To add an icon: add it to the script, rerun, commit. */",
           "",
           '.bi::before, [class^="bi-"]::before, [class*=" bi-"]::before {',
           '    content: "";',
           "    display: inline-block;",
           "    width: 1em;",
           "    height: 1em;",
           "    vertical-align: -0.14em;",
           "    background-color: currentColor;",
           "    -webkit-mask: var(--bi) center / contain no-repeat;",
           "    mask: var(--bi) center / contain no-repeat;",
           "}", ""]
    for app_name in sorted(MAP):
        out.append(f".bi-{app_name} {{ --bi: {uri(MAP[app_name])}; }}")
    out += ["", "/* Sidebar chevron */", f":root {{ --bi-chevron: {uri('chevron-right')}; }}", "",
            "/* Section icon on each page head: drawn as a background so it keeps the tile.",
            "   The ink colour cannot come from a variable inside an image, so each icon",
            "   exists once for light and once for dark. */"]
    out.append(f":root {{ --pi-l: {uri(DEFAULT_SECTION_ICON, LIGHT_INK)}; --pi-d: {uri(DEFAULT_SECTION_ICON, DARK_INK)}; }}")
    for sec, name in SECTIONS.items():
        out.append(f'[data-section="{sec}"] {{ --pi-l: {uri(name, LIGHT_INK)}; --pi-d: {uri(name, DARK_INK)}; }}')
    (ROOT / "MyFinances/wwwroot/css/icons.css").write_text("\n".join(out) + "\n", encoding="utf-8")

    # the style guide gets the same glyphs, so the guide stays the reference
    guide = ROOT / "docs/style-direction/MyFinances-Style-Direction.html"
    html = guide.read_text(encoding="utf-8")
    html = re.sub(r"\n?<!-- icons:begin -->.*?<!-- icons:end -->", "", html, flags=re.S)
    have = set(re.findall(r'<symbol id="([^"]+)"', html))
    extra = [f'  <symbol id="{n}" viewBox="0 0 24 24">{inner[n]}</symbol>' for n in sorted(inner) if n not in have]
    block = "\n<!-- icons:begin -->\n" + "\n".join(extra) + "\n<!-- icons:end -->"
    i = html.index('<symbol id="home"')
    i = html.rfind("\n", 0, i)
    html = html[:i] + block + html[i:]
    guide.write_text(html, encoding="utf-8")
    print(f"{len(MAP)} app icons from {len(inner)} Lucide glyphs; {len(extra)} symbols added to the guide")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else sys.exit(__doc__))
