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

    form.addEventListener("change", update);
    update();
})();
