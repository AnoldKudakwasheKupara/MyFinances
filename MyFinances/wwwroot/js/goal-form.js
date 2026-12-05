// The goal form shows the fields for the kind of goal picked: months of
// cover for an emergency fund, a due date for a sinking fund.
(function () {
    "use strict";

    var kind = document.getElementById("goal-kind");

    if (!kind) {
        return;
    }

    function show() {
        document.querySelectorAll("[data-kind]").forEach(function (el) {
            el.hidden = el.getAttribute("data-kind").split(" ").indexOf(kind.value) < 0;
        });
    }

    kind.addEventListener("change", show);
    show();
})();
