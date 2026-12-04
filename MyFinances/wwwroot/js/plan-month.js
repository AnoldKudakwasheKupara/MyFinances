// The month view's "Move between lines" form: when the money comes from
// saving, show what this cycle's planned saving becomes and ask for the
// tick that confirms it. The server refuses the move without it.
(function () {
    "use strict";

    var form = document.querySelector("[data-plan-move]");
    if (!form) {
        return;
    }

    var from = form.querySelector("[data-move-from]");
    var amount = form.querySelector("[data-move-amount]");
    var confirm = form.querySelector("[data-move-confirm]");
    var impact = form.querySelector("[data-move-impact]");
    var box = confirm.querySelector("input");
    var saving = parseFloat(form.getAttribute("data-saving"));
    var currency = form.getAttribute("data-currency");

    function money(value) {
        if (document.documentElement.getAttribute("data-hide-amounts") === "true") { return "••••"; }
        var sign = value < 0 ? "-" : "";
        return sign + currency + " " + Math.abs(value).toLocaleString("en-GB", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function update() {
        var fromSaving = from.value === "";
        var value = parseFloat(amount.value);

        confirm.hidden = !fromSaving;
        box.required = fromSaving;

        if (fromSaving) {
            impact.textContent = !isNaN(saving) && !isNaN(value)
                ? "I understand this lowers this cycle's planned saving from " + money(saving) + " to " + money(saving - value) + "."
                : "I understand this lowers this cycle's planned saving.";
        }
    }

    form.addEventListener("change", update);
    form.addEventListener("input", update);
    update();
})();
