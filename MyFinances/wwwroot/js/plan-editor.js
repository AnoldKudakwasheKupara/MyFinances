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

    // As IncomeKinds.Monthly on the server: weekly is 52 ÷ 12 weeks a month,
    // every two weeks 26 ÷ 12, and money that comes whenever counts nothing.
    function monthly(amount, frequency) {
        switch (frequency) {
            case "Weekly": return amount * 52 / 12;
            case "Fortnightly": return amount * 26 / 12;
            case "Quarterly": return amount / 3;
            case "Yearly": return amount / 12;
            case "Irregular": return 0;
            default: return amount;
        }
    }

    // One income row's kind, frequency and "how sure", kept in step with each other.
    function syncIncome(row, kindChanged) {
        var kind = row.querySelector("[data-kind]");
        var option = kind.options[kind.selectedIndex];
        var frequency = row.querySelector("[data-frequency]").value;
        var sure = row.querySelector("[data-guaranteed]");
        var irregular = frequency === "Irregular";

        row.querySelector("[data-kind-help]").textContent = option.getAttribute("data-help") || "";

        if (kindChanged) {
            sure.checked = option.getAttribute("data-count-on") === "true";
        }

        var lowestField = row.querySelector("[data-lowest-field]");
        var lowest = row.querySelector("[data-lowest]");
        lowestField.hidden = option.getAttribute("data-lowest") !== "true" && !lowest.value;

        sure.disabled = irregular;
        if (irregular) { sure.checked = false; }
        row.querySelector("[data-amount-input]").placeholder = irregular ? "Optional" : "";
        row.querySelector("[data-sure-note]").textContent = irregular ? "Money that comes whenever is shown as extra when it arrives." : "";
    }

    // The cycle starts on payday for a job, and on the 1st for everyone else.
    function syncPayday() {
        var help = form.querySelector("[data-payday-help]");
        var payday = form.querySelector("[name=PayDay]");
        var job = false;
        var allowance = false;

        incomes.querySelectorAll("[data-kind]").forEach(function (k) {
            job = job || k.value === "Job";
            allowance = allowance || k.value === "Allowance";
        });

        help.textContent = job
            ? "Day 1 to 28. With a job, start the cycle on your payday: it runs to the day before the next."
            : "Day 1 to 28. Without a payday, the 1st of the month works well.";

        if (!job && help.getAttribute("data-new") === "true" && !payday.hasAttribute("data-touched")) {
            payday.value = 1;
        }

        var learner = form.querySelector("[data-learner]");
        if (learner) { learner.hidden = !allowance; }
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
        var summary = form.querySelector("[data-income-summary]");
        if (summary) { summary.innerHTML = ""; }

        incomes.querySelectorAll("[data-row]").forEach(function (row) {
            var key = row.querySelector("[data-key]").value;
            var frequency = row.querySelector("[data-frequency]").value;
            var counted = row.querySelector("[data-guaranteed]").checked && frequency !== "Irregular";
            var lowest = number(row.querySelector("[data-lowest]"));
            // Counted money with a lowest usual amount plans on that lean month.
            var basis = counted && lowest > 0 ? lowest : number(row.querySelector("[data-amount-input]"));
            var amount = monthly(basis, frequency);
            var own = row.querySelector("[data-currency]").value;
            var r = rate(own, currency);
            var name = row.querySelector("[data-source-name]").value.trim();
            var kind = row.querySelector("[data-kind]");

            if (summary && (name || amount > 0)) {
                var li = document.createElement("li");
                li.className = "list-row";
                var main = document.createElement("div");
                main.className = "list-row-main";
                var title = document.createElement("span");
                title.className = "list-row-title";
                title.textContent = name || "A source";
                var sub = document.createElement("span");
                sub.className = "list-row-sub";
                sub.textContent = kind.options[kind.selectedIndex].text + " · " + (frequency === "Irregular"
                    ? "whenever it comes"
                    : money(Math.round(amount * 100) / 100, own) + (counted && lowest > 0 ? " (lowest usual month)" : ""));
                main.appendChild(title);
                main.appendChild(sub);
                var pill = document.createElement("span");
                pill.className = "mf-badge " + (counted ? "mf-badge--ok" : "mf-badge--info");
                pill.textContent = counted ? "Counted" : "Extra";
                li.appendChild(main);
                li.appendChild(pill);
                summary.appendChild(li);
            }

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

        if (summary && !summary.children.length) {
            var empty = document.createElement("li");
            empty.className = "list-row";
            empty.innerHTML = '<span class="list-row-sub">Add where your money comes from: a job, a business, an allowance, help from family.</span>';
            summary.appendChild(empty);
        }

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

    function token() {
        var input = form.querySelector("input[name=__RequestVerificationToken]");
        return input ? input.value : "";
    }

    // The learner template: lines on categories found or added on the server, added here unsaved.
    function addLearnerLines(button) {
        var note = form.querySelector("[data-learner-note]");
        button.disabled = true;
        note.textContent = "Adding lines…";

        fetch(button.getAttribute("data-url"), {
            method: "POST",
            headers: { "RequestVerificationToken": token() },
            credentials: "same-origin"
        }).then(function (response) {
            if (!response.ok) { throw new Error(); }
            return response.json();
        }).then(function (template) {
            var templateEl = document.getElementById("line-template");
            var added = 0;

            template.lines.forEach(function (t) {
                var target = "c:" + t.categoryId;
                var taken = false;
                lines.querySelectorAll("[name$='.Target']").forEach(function (sel) { taken = taken || sel.value === target; });
                if (taken) { return; }

                // A category just added is not in the lists yet.
                [templateEl.content].concat(Array.prototype.slice.call(lines.querySelectorAll("[data-line]"))).forEach(function (scope) {
                    scope.querySelectorAll("[name$='.Target'] optgroup:first-of-type").forEach(function (group) {
                        if (!group.querySelector("option[value='" + target + "']")) {
                            var opt = document.createElement("option");
                            opt.value = target;
                            opt.textContent = t.name;
                            group.appendChild(opt);
                        }
                    });
                });

                var key = "n" + Date.now().toString(36) + (counter++);
                lines.insertAdjacentHTML("beforeend", templateEl.innerHTML.split("__i__").join(key));
                var row = lines.lastElementChild;
                row.querySelector("[name$='.Target']").value = target;
                row.querySelector("[name$='.Name']").value = t.name;
                row.querySelector("[name$='.Behaviour']").value = t.behaviour;
                added++;
            });

            renumber();
            refreshSources();
            recalc();
            note.textContent = added > 0
                ? added + " lines added. Put an amount on each and remove any you do not need, then save the plan. " + template.text
                : "Those lines are already in your plan.";
        }).catch(function () {
            note.textContent = "The lines could not be added just now. Try again.";
        }).then(function () {
            button.disabled = false;
        });
    }

    form.addEventListener("click", function (event) {
        var learner = event.target.closest("[data-learner-add]");
        if (learner) {
            addLearnerLines(learner);
            return;
        }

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
            if (list === incomes) {
                syncIncome(list.lastElementChild, true);
                syncPayday();
            }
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
            syncPayday();
            recalc();
        }
    });

    form.addEventListener("input", function (event) {
        if (event.target.matches("[data-source-name]")) {
            refreshSources();
        }
        if (event.target.matches("[name=PayDay]")) {
            event.target.setAttribute("data-touched", "");
        }
        recalc();
    });

    form.addEventListener("change", function (event) {
        var row = event.target.closest("[data-income]");
        if (row && event.target.matches("[data-kind], [data-frequency]")) {
            syncIncome(row, event.target.matches("[data-kind]"));
            syncPayday();
        }
        recalc();
    });
    form.addEventListener("submit", renumber);

    incomes.querySelectorAll("[data-income]").forEach(function (row) { syncIncome(row, false); });
    syncPayday();
    refreshSources();
    recalc();
})();
