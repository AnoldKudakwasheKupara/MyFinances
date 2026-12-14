// On a goal with no account of its own, the "Take the money from" picker
// is for adding only: what the goal holds never left your accounts, so a
// withdrawal just releases it. The picker hides (and is cleared) while
// Withdraw is chosen.
(function () {
    "use strict";

    var field = document.querySelector("[data-add-only]");

    if (!field) {
        return;
    }

    var select = field.querySelector("select");
    var take = document.getElementById("w-take");

    function show() {
        field.hidden = take.checked;

        if (take.checked) {
            select.value = "";
        }
    }

    document.querySelectorAll("input[name='Form.Withdraw']").forEach(function (radio) {
        radio.addEventListener("change", show);
    });
    show();
})();
