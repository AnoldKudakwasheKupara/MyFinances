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

    // Category tiles (guide example W4): the most used categories as tiles, with More for the
    // rest. The select stays underneath, so nothing changes for the form's post.
    function buildTiles(select) {
        if (!select || select.dataset.tilesBuilt) { return; }
        var options = Array.prototype.slice.call(select.options).filter(function (o) { return o.value; });
        if (options.length < 2) { return; }
        select.dataset.tilesBuilt = "1";

        options.sort(function (a, b) {
            return (parseInt(b.dataset.use || "0", 10) - parseInt(a.dataset.use || "0", 10)) || a.text.localeCompare(b.text);
        });
        var shown = options.slice(0, 7);
        var chosen = options.filter(function (o) { return o.selected; })[0];
        if (chosen && shown.indexOf(chosen) < 0) { shown[shown.length - 1] = chosen; }

        var grid = document.createElement("div");
        grid.className = "mf-tiles";
        grid.setAttribute("role", "radiogroup");
        grid.setAttribute("aria-label", "Category");

        function paint() {
            Array.prototype.forEach.call(grid.querySelectorAll("[data-value]"), function (b) {
                var on = b.dataset.value === select.value;
                b.classList.toggle("is-on", on);
                b.setAttribute("aria-checked", on ? "true" : "false");
            });
        }

        shown.forEach(function (o) {
            var b = document.createElement("button");
            b.type = "button";
            b.className = "mf-tile";
            b.dataset.value = o.value;
            b.setAttribute("role", "radio");
            b.innerHTML = '<i class="bi bi-' + (o.dataset.icon || "tag") + '" aria-hidden="true"></i><span></span>';
            b.querySelector("span").textContent = o.text;
            b.addEventListener("click", function () {
                select.value = select.value === o.value ? "" : o.value;
                select.dispatchEvent(new Event("change", { bubbles: true }));
                paint();
            });
            grid.appendChild(b);
        });

        if (options.length > shown.length) {
            var more = document.createElement("button");
            more.type = "button";
            more.className = "mf-tile";
            more.innerHTML = '<i class="bi bi-three-dots" aria-hidden="true"></i><span>More</span>';
            more.addEventListener("click", function () {
                select.hidden = false;
                more.hidden = true;
                select.focus();
            });
            grid.appendChild(more);
        }

        select.parentNode.insertBefore(grid, select);
        select.hidden = true;
        select.addEventListener("change", paint);
        paint();
    }

    // Payee chips: the most used payees in one tap, with Other for a new name.
    function buildPayeeChips() {
        var input = form.querySelector("#Counterparty");
        var list = form.querySelector("#counterparty-names");
        if (!input || !list || input.dataset.chipsBuilt) { return; }
        var names = Array.prototype.map.call(list.options, function (o) { return o.value; }).slice(0, 4);
        if (names.length === 0) { return; }
        input.dataset.chipsBuilt = "1";

        var row = document.createElement("div");
        row.className = "mf-chips";
        row.style.marginBottom = "8px";

        function sync() {
            Array.prototype.forEach.call(row.querySelectorAll("[data-name]"), function (c) {
                c.classList.toggle("is-on", c.dataset.name.toLowerCase() === input.value.trim().toLowerCase());
            });
        }

        names.forEach(function (n) {
            var c = document.createElement("button");
            c.type = "button";
            c.className = "mf-chip";
            c.dataset.name = n;
            c.textContent = n;
            c.addEventListener("click", function () {
                input.value = input.value.trim().toLowerCase() === n.toLowerCase() ? "" : n;
                input.dispatchEvent(new Event("input", { bubbles: true }));
                sync();
            });
            row.appendChild(c);
        });

        var other = document.createElement("button");
        other.type = "button";
        other.className = "mf-chip mf-chip--add";
        other.innerHTML = '<i class="bi bi-plus-lg" aria-hidden="true"></i>Other';
        other.addEventListener("click", function () {
            input.hidden = false;
            input.focus();
        });
        row.appendChild(other);

        input.parentNode.insertBefore(row, input);
        // The box shows only when the name is not one of the chips, or after Other.
        var known = names.some(function (n) { return n.toLowerCase() === input.value.trim().toLowerCase(); });
        input.hidden = input.value.trim() === "" || known;
        input.addEventListener("input", sync);
        sync();
    }

    Array.prototype.forEach.call(form.querySelectorAll("select[data-tiles]"), buildTiles);
    buildPayeeChips();

    form.addEventListener("input", checkArrangement);
    update();
    checkArrangement();
    checkLend();
    suggestIntent();
})();
