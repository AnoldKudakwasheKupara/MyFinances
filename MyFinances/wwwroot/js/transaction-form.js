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
            // With no account chosen, an entry is in the reporting currency.
            badge.textContent = currencyOf(select) || (badge.dataset.currencyOf === "AccountId" && form.dataset.defaultCurrency) || "—";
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

    // "Who spent it": pick a chip, or press New and type a name that is added to the household on save.
    var spenderChips = form.querySelector("[data-spender-chips]");
    var spenderNewChip = form.querySelector("[data-spender-new-chip]");
    var spenderNew = form.querySelector("[data-spender-new]");

    if (spenderChips && spenderNewChip && spenderNew) {
        var spenderInput = spenderNew.querySelector("input");
        var spenderRadios = spenderChips.querySelectorAll("input[type=radio]");

        var showSpenderName = function (show) {
            spenderNew.hidden = !show;
            spenderNewChip.classList.toggle("is-on", show);
            spenderNewChip.setAttribute("aria-expanded", show ? "true" : "false");

            if (show) {
                spenderRadios.forEach(function (radio) { radio.checked = false; });
                spenderInput.focus();
            } else {
                spenderInput.value = "";
            }
        };

        spenderNewChip.addEventListener("click", function () {
            showSpenderName(spenderNew.hidden);
        });

        // Picking someone from the row puts the typed name away.
        spenderChips.addEventListener("change", function () {
            if (!spenderNew.hidden) {
                showSpenderName(false);
            }
        });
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

    // Lend and Borrow: the currency is asked only when no account is picked,
    // and lending to someone who still owes you says so, gently.
    var lendAccount = form.querySelector("[data-lend-account]");
    var lendCurrency = form.querySelector("[data-lend-currency]");
    var stillOwesNote = form.querySelector("[data-still-owes]");
    var stillOwes = {};
    if (stillOwesNote) {
        try { stillOwes = JSON.parse(stillOwesNote.getAttribute("data-still-owes") || "{}"); } catch (e) { stillOwes = {}; }
    }

    function checkLend() {
        var type = currentType();
        var lending = type === "DebtOut" || type === "DebtIn";

        if (lendCurrency && lending) {
            var none = !lendAccount || !lendAccount.value;
            lendCurrency.hidden = !none;
            lendCurrency.querySelectorAll("select").forEach(function (s) { s.disabled = !none; });
        }

        if (stillOwesNote) {
            var person = form.querySelector("#Counterparty");
            var lines = type === "DebtOut" ? stillOwes[normalise(person && person.value)] : null;
            stillOwesNote.textContent = lines ? lines.join(" ") : "";
        }
    }

    // Planned, unplanned or impulse: a new entry suggests the last choice
    // made for its category, until the person picks one themselves.
    var intentChips = form.querySelector("[data-intent-chips]");
    var intents = {};
    var intentTouched = false;
    if (intentChips) {
        try { intents = JSON.parse(intentChips.getAttribute("data-intents") || "{}"); } catch (e) { intents = {}; }
        intentTouched = intentChips.getAttribute("data-editing") === "true" ||
            !!intentChips.querySelector("input[type=radio]:checked:not([value=''])");
        intentChips.addEventListener("change", function () { intentTouched = true; });
    }

    function suggestIntent() {
        if (!intentChips || intentTouched) {
            return;
        }

        var category = form.querySelector("#ExpenseCategoryId");
        var last = category ? intents[category.value] : null;
        intentChips.querySelectorAll("input[type=radio]").forEach(function (radio) {
            radio.checked = last ? radio.value === last : radio.value === "";
        });
    }

    var expenseCategory = form.querySelector("#ExpenseCategoryId");
    if (expenseCategory) {
        expenseCategory.addEventListener("change", suggestIntent);
    }

    form.addEventListener("change", update);
    form.addEventListener("change", checkLend);
    form.addEventListener("input", checkLend);
    form.addEventListener("change", checkArrangement);
    form.addEventListener("input", checkArrangement);
    update();
    checkArrangement();
    checkLend();
    suggestIntent();
})();
