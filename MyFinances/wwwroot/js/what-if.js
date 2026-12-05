// "What if I saved more?" on the Save view: the slider asks the server for
// the effect on each goal's plan date. Nothing changes until Apply.
(function () {
    var card = document.querySelector("[data-what-if]");

    if (!card)
        return;

    var range = card.querySelector("[data-what-if-range]");
    var amount = card.querySelector("[data-what-if-amount]");
    var effect = card.querySelector("[data-what-if-effect]");
    var apply = card.querySelector("[data-what-if-apply]");
    var value = card.querySelector("[data-what-if-value]");
    var timer = null;
    var asked = 0;

    function money(v, currency) {
        if (document.documentElement.getAttribute("data-hide-amounts") === "true") { return "••••"; }
        return currency + " " + Number(v).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function row(key, now, was, change) {
        var div = document.createElement("div");
        div.className = "mf-effect__row";

        var k = document.createElement("span");
        k.className = "mf-effect__key";
        k.textContent = key;

        var v = document.createElement("span");
        v.textContent = now;

        if (was) {
            var small = document.createElement("small");
            small.textContent = "was " + was;
            v.appendChild(small);
        }

        var ch = document.createElement("span");
        ch.className = "mf-effect__change";
        ch.textContent = change || "";

        div.append(k, v, ch);
        return div;
    }

    function show(r) {
        effect.replaceChildren();

        var text = document.createElement("p");
        text.className = "small mb-1";
        text.textContent = r.text;
        effect.appendChild(text);

        if (r.newSaving != null)
            effect.appendChild(row("Saving", money(r.newSaving, r.currency) + " a month", r.plannedSaving != null ? money(r.plannedSaving, r.currency) : null,
                r.newRate != null ? Number(r.newRate).toFixed(1).replace(/\.0$/, "") + "%" : ""));

        (r.goals || []).forEach(function (g) {
            effect.appendChild(row(g.name, g.nowText, g.wasText !== g.nowText ? g.wasText : null,
                g.daysSooner ? g.daysSooner + " days sooner" : ""));
        });

        (r.trims || []).forEach(function (t) {
            effect.appendChild(row(t.name, money(t.planned - t.trim, r.currency), money(t.planned, r.currency), "−" + money(t.trim, r.currency)));
        });

        apply.hidden = !(r.extra > 0) || !(r.trims && r.trims.length);
    }

    function ask() {
        var extra = range.value;
        var mine = ++asked;
        value.value = extra;

        fetch(card.dataset.url + "?extra=" + encodeURIComponent(extra), { headers: { "Accept": "application/json" }, credentials: "same-origin" })
            .then(function (r) { return r.ok ? r.json() : null; })
            .then(function (r) {
                if (r && mine === asked)
                    show(r);
            });
    }

    range.addEventListener("input", function () {
        amount.textContent = money(range.value, card.dataset.currency);
        clearTimeout(timer);
        timer = setTimeout(ask, 250);
    });
})();
