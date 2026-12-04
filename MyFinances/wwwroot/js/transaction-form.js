// The transaction form shows only the fields its type uses, and asks
// for the amount received when a transfer crosses currencies.

(function () {
    "use strict";

    var form = document.getElementById("transaction-form");

    if (!form) {
        return;
    }

    var from = form.querySelector("#AccountId");
    var to = form.querySelector("#ToAccountId");
    var cross = form.querySelector("[data-cross-currency]");

    function currentType() {
        var checked = form.querySelector("[data-type-switch]:checked");
        return checked ? checked.value : "Expense";
    }

    function currencyOf(select) {
        var option = select && select.options[select.selectedIndex];
        return option && option.dataset.currency ? option.dataset.currency : "";
    }

    function update() {
        var type = currentType();

        form.querySelectorAll("[data-show-for]").forEach(function (element) {
            var show = element.dataset.showFor.split(",").indexOf(type) !== -1;
            element.hidden = !show;

            // Hidden fields are not checked in the browser either.
            element.querySelectorAll("input, select").forEach(function (input) {
                input.disabled = !show;
            });
        });

        form.querySelectorAll("[data-currency-of]").forEach(function (badge) {
            var select = form.querySelector("#" + badge.dataset.currencyOf);
            badge.textContent = currencyOf(select) || "—";
        });

        var crosses = type === "Transfer" &&
            currencyOf(from) && currencyOf(to) &&
            currencyOf(from) !== currencyOf(to);

        if (cross) {
            cross.hidden = !crosses;
            cross.querySelectorAll("input").forEach(function (input) {
                input.disabled = !crosses;
                input.required = !!crosses;
            });
        }
    }

    // A payee with a standing arrangement: offer "Outside the usual
    // arrangement" when this payment goes beyond what is left of it (or
    // when it is in another currency, which the form cannot compare).
    var arrangement = form.querySelector("[data-arrangement]");
    var arrangements = {};
    if (arrangement) {
        try { arrangements = JSON.parse(arrangement.getAttribute("data-arrangements") || "{}"); } catch (e) { arrangements = {}; }
    }

    function normalise(name) {
        return (name || "").replace(/\s+/g, " ").trim().toUpperCase();
    }

    function money(value, currency) {
        return currency + " " + Number(value).toLocaleString("en-GB", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function checkArrangement() {
        if (!arrangement) {
            return;
        }

        var box = arrangement.querySelector("input[type=checkbox]");
        var note = arrangement.querySelector("[data-arrangement-note]");
        var payee = form.querySelector("#Counterparty");
        var amount = parseFloat((form.querySelector("#Amount") || {}).value);
        var hint = arrangements[normalise(payee && payee.value)];
        var currency = currencyOf(from);
        var show = false;

        if (currentType() === "Expense" && hint) {
            var beyond = !isNaN(amount) && currency === hint.Currency && amount > hint.Left;
            show = beyond || currency !== hint.Currency || arrangement.getAttribute("data-editing") === "true" || (box && box.checked);
            note.textContent = hint.Name + ": " + hint.Summary + ". " +
                (hint.Currency === currency || !currency
                    ? money(hint.Left, hint.Currency) + " left inside it for " + hint.Period + "."
                    : "") +
                " Tick if this is a request beyond the usual; the year then shows the real total.";
        }

        arrangement.hidden = !show;
    }

    form.addEventListener("change", update);
    form.addEventListener("change", checkArrangement);
    form.addEventListener("input", checkArrangement);
    update();
    checkArrangement();
})();
