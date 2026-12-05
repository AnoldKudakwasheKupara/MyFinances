// Capture and polish (Phase 8): the Undo window in notices, the regular-entry
// form's type switch, and "Add another" rows that copy a <template>.
(function () {
    "use strict";

    // Undo is offered for a few seconds after a save, then goes quietly.
    document.querySelectorAll("[data-undo-seconds]").forEach(function (form) {
        var seconds = parseInt(form.getAttribute("data-undo-seconds"), 10) || 8;
        window.setTimeout(function () { form.remove(); }, seconds * 1000);
    });

    // Regular entries: show only the fields that fit money in, money out or a transfer.
    var recurring = document.querySelector("[data-recurring-form]");

    if (recurring) {
        var show = function () {
            var picked = recurring.querySelector("[data-type-pick]:checked");
            var type = picked ? picked.value : "Expense";

            recurring.querySelectorAll("[data-for-type]").forEach(function (el) {
                var on = el.getAttribute("data-for-type").split(" ").indexOf(type) >= 0;
                el.hidden = !on;
                if (el.tagName === "OPTGROUP") { el.disabled = !on; }
            });

            var category = recurring.querySelector("#rec-category");
            if (category && category.selectedOptions.length && category.selectedOptions[0].parentElement.disabled) {
                category.value = "";
            }
        };

        recurring.querySelectorAll("[data-type-pick]").forEach(function (r) { r.addEventListener("change", show); });
        show();
    }

    // "Add another": copies the template, numbering its fields after the rows already there.
    document.querySelectorAll("[data-add-row]").forEach(function (button) {
        button.addEventListener("click", function () {
            var template = document.getElementById(button.getAttribute("data-add-row"));
            var list = document.getElementById(button.getAttribute("data-into"));
            if (!template || !list) { return; }

            var next = parseInt(list.getAttribute("data-next"), 10) || 0;
            list.insertAdjacentHTML("beforeend", template.innerHTML.split("__i__").join(String(next)));
            list.setAttribute("data-next", String(next + 1));

            var added = list.lastElementChild && list.lastElementChild.querySelector("input, select");
            if (added) { added.focus(); }
        });
    });
})();
