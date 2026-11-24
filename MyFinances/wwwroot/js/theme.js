// The light/dark switch in the top bar. The choice is kept with the
// person's settings, so it follows them to other devices.

(function () {
    "use strict";

    var form = document.querySelector("[data-theme-form]");
    var root = document.documentElement;

    if (!form) {
        return;
    }

    var button = form.querySelector("button");

    function isDark() {
        return root.getAttribute("data-theme") === "dark";
    }

    function apply(theme) {
        root.setAttribute("data-theme", theme);
        root.setAttribute("data-bs-theme", theme);

        var label = isDark() ? "Switch to light theme" : "Switch to dark theme";
        button.setAttribute("aria-label", label);
        button.setAttribute("title", label);
    }

    apply(isDark() ? "dark" : "light");

    // Stopped here so the shared submit handling does not show the page
    // as loading: it stays where it is.
    form.addEventListener("submit", function (event) {
        event.preventDefault();
        event.stopPropagation();

        var before = isDark() ? "dark" : "light";
        var after = before === "dark" ? "light" : "dark";
        var data = new FormData(form);
        data.set("theme", after === "dark" ? "Dark" : "Light");

        apply(after);

        fetch(form.action, { method: "POST", body: data, credentials: "same-origin" })
            .then(function (response) {
                if (!response.ok || response.redirected) {
                    throw new Error("not saved");
                }

                // Charts take their colours when they are drawn.
                if (document.querySelector("canvas[data-chart]")) {
                    window.location.reload();
                }
            })
            .catch(function () {
                apply(before);
            });
    });
})();
