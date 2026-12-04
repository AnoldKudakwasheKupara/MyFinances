// The plan editor: add and remove income and line rows, and show the
// planned saving as the person types. The figure here is a preview; the
// server works it out again by the same rules when the plan is saved.
(function () {
    "use strict";

    var form = document.querySelector("[data-plan-editor]");
    if (!form) {
        return;
    }

    var rates = {};
    try { rates = JSON.parse(form.getAttribute("data-rates") || "{}"); } catch (e) { rates = {}; }

    var incomes = form.querySelector("[data-incomes]");
    var lines = form.querySelector("[data-lines]");
    var counter = 1;

    function number(input) {
        var v = parseFloat(input && input.value);
        return isNaN(v) ? 0 : v;
    }

    function monthly(amount, frequency) {
        switch (frequency) {
            case "Weekly": return amount * 52 / 12;
            case "Quarterly": return amount / 3;
            case "Yearly": return amount / 12;
            default: return amount;
        }
    }

    function rate(from, to) {
        if (from === to) { return 1; }
        return rates[from] && rates[from][to] !== undefined ? rates[from][to] : null;
    }

    function money(value, currency) {
        var sign = value < 0 ? "-" : "";
        return sign + currency + " " + Math.abs(value).toLocaleString("en-GB", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    // Rows post as Incomes[0], Incomes[1]...: renumber after any change to the list.
    function renumber() {
        [["Incomes", incomes], ["Lines", lines]].forEach(function (pair) {
            var rows = pair[1].querySelectorAll("[data-row]");
            rows.forEach(function (row, i) {
                row.querySelectorAll("[name]").forEach(function (el) {
                    // Sub-lines sit inside their line's row: each row renames only its own fields.
                    if (el.closest("[data-row]") !== row) { return; }
                    el.name = el.name.replace(new RegExp("^" + pair[0] + "\\[[^\\]]*\\]"), pair[0] + "[" + i + "]");
                });
            });
        });
    }

    // A percent line can be a share of one income: keep its list in step with the incomes.
    function refreshSources() {
        var options = [];
        incomes.querySelectorAll("[data-row]").forEach(function (row) {
            var key = row.querySelector("[data-key]").value;
            var name = row.querySelector("[data-source-name]").value.trim();
            options.push({ key: key, name: name || "This income" });
        });

        lines.querySelectorAll("[data-source]").forEach(function (select) {
            var chosen = select.value || select.getAttribute("data-selected") || "";
            select.innerHTML = "";
            var all = document.createElement("option");
            all.value = "";
            all.textContent = "All income counted on";
            select.appendChild(all);
            options.forEach(function (o) {
                var opt = document.createElement("option");
                opt.value = o.key;
                opt.textContent = o.name;
                if (o.key === chosen) { opt.selected = true; }
                select.appendChild(opt);
            });
        });
    }

    function recalc() {
        var currency = form.querySelector("[name=Currency]").value;
        var guaranteed = 0;
        var anyGuaranteed = false;
        var missing = false;
        var byKey = {};

        incomes.querySelectorAll("[data-row]").forEach(function (row) {
            var key = row.querySelector("[data-key]").value;
            var amount = monthly(number(row.querySelector("[data-amount-input]")), row.querySelector("[data-frequency]").value);
            var r = rate(row.querySelector("[data-currency]").value, currency);
            var counted = row.querySelector("[data-guaranteed]").checked;

            if (r === null) {
                missing = missing || amount > 0;
                byKey[key] = 0;
                return;
            }

            byKey[key] = amount * r;
            if (counted) {
                guaranteed += amount * r;
                anyGuaranteed = true;
            }
        });

        var total = 0;
        lines.querySelectorAll("[data-line]").forEach(function (row) {
            var mode = row.querySelector("[data-mode]").value;
            var value = number(row.querySelector("[data-value]"));
            var source = row.querySelector("[data-source]");
            var field = row.querySelector("[data-source-field]");
            var amount;

            if (mode === "PercentOfIncome") {
                field.hidden = false;
                amount = value / 100 * (source.value ? (byKey[source.value] || 0) : guaranteed);
            } else {
                field.hidden = true;
                amount = value;
            }

            amount = Math.round(amount * 100) / 100;
            total += amount;
            row.querySelector("[data-amount]").textContent = money(amount, currency);
        });

        var saving = guaranteed - total;
        var savingEl = form.querySelector("[data-saving]");
        var note = form.querySelector("[data-saving-note]");

        form.querySelector("[data-income-total]").textContent = money(guaranteed, currency);
        form.querySelector("[data-lines-total]").textContent = money(total, currency);
        form.querySelector("[data-rate-note]").hidden = !missing;

        if (!anyGuaranteed) {
            savingEl.textContent = "Not known yet";
            note.textContent = "Add the income you can count on to see what you can save.";
        } else if (saving < 0) {
            savingEl.textContent = money(saving, currency);
            note.textContent = "Your plan is " + money(-saving, currency) + " short each month. Remove something or lower an amount.";
        } else {
            savingEl.textContent = money(saving, currency) + " a month";
            note.textContent = guaranteed > 0
                ? "After " + money(total, currency) + " of planned lines · " + Math.round(saving / guaranteed * 100) + "% of income"
                : "";
        }
    }

    form.addEventListener("click", function (event) {
        var addSub = event.target.closest("[data-add-sub]");
        if (addSub) {
            var parent = addSub.closest("[data-line]");
            var parentKey = parent.querySelector("[data-line-key]").value;
            var subKey = "n" + Date.now().toString(36) + (counter++);
            var subHtml = document.getElementById("subline-template").innerHTML.split("__i__").join(subKey).split("__p__").join(parentKey);
            var subs = parent.querySelector("[data-subs]");
            subs.insertAdjacentHTML("beforeend", subHtml);
            renumber();
            var added = subs.lastElementChild.querySelector("input:not([type=hidden])");
            if (added) { added.focus(); }
            return;
        }

        var add = event.target.closest("[data-add]");
        if (add) {
            var template = document.getElementById(add.getAttribute("data-add"));
            var key = "n" + Date.now().toString(36) + (counter++);
            var html = template.innerHTML.split("__i__").join(key);
            var list = add.getAttribute("data-add") === "income-template" ? incomes : lines;
            list.insertAdjacentHTML("beforeend", html);
            renumber();
            refreshSources();
            recalc();
            var rows = list.querySelectorAll("[data-row]");
            var first = rows[rows.length - 1].querySelector("input:not([type=hidden]), select");
            if (first) { first.focus(); }
            return;
        }

        var remove = event.target.closest("[data-remove]");
        if (remove) {
            remove.closest("[data-row]").remove();
            renumber();
            refreshSources();
            recalc();
        }
    });

    form.addEventListener("input", function (event) {
        if (event.target.matches("[data-source-name]")) {
            refreshSources();
        }
        recalc();
    });

    form.addEventListener("change", recalc);
    form.addEventListener("submit", renumber);

    refreshSources();
    recalc();
})();
