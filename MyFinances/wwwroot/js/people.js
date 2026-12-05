// People: "Record repayment" picks which way and which currency, and fills in what is open.

(function () {
    "use strict";

    var which = document.querySelector("[data-repay-which]");

    if (!which) {
        return;
    }

    which.addEventListener("change", function () {
        var option = which.options[which.selectedIndex];
        var parts = option.value.split("|");

        document.querySelector("[data-repay-direction]").value = parts[0];
        document.querySelector("[data-repay-currency]").value = parts[1];
        document.querySelector("[data-repay-amount]").value = option.dataset.amount;
    });
})();
