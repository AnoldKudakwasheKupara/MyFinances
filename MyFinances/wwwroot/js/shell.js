// Keyboard shortcuts for the website (style direction, "Web navigation"):
//   N          New entry
//   /          Search entries
//   G then H   Home        G then A   Activity
//   G then P   Plan        G then L   People
//   ?          Show the list      Esc  closes a dialog
// They are ignored while someone is typing in a field, and when a modifier
// key is held, so they never get in the way of normal typing or the browser.

(function () {
    "use strict";

    var routes = {
        h: "/",
        a: "/Transactions",
        p: "/Plan",
        l: "/People"
    };

    var chordTimer = null;
    var waitingForSecondKey = false;

    function typing(target) {
        if (!target) {
            return false;
        }

        var tag = (target.tagName || "").toLowerCase();

        return tag === "input" || tag === "textarea" || tag === "select" || target.isContentEditable;
    }

    function endChord() {
        waitingForSecondKey = false;

        if (chordTimer !== null) {
            window.clearTimeout(chordTimer);
            chordTimer = null;
        }
    }

    function openShortcuts() {
        var dialog = document.getElementById("shortcuts");

        if (dialog && typeof dialog.showModal === "function" && !dialog.open) {
            dialog.showModal();
        }
    }

    document.addEventListener("click", function (event) {
        if (event.target.closest("[data-shortcuts-open]")) {
            openShortcuts();
        }
    });

    document.addEventListener("keydown", function (event) {
        if (event.ctrlKey || event.metaKey || event.altKey || event.defaultPrevented) {
            return;
        }

        if (typing(event.target) || document.querySelector("dialog[open]")) {
            return;
        }

        var key = event.key;

        if (waitingForSecondKey) {
            var route = routes[key.toLowerCase()];

            endChord();

            if (route) {
                event.preventDefault();
                window.location.assign(route);
            }

            return;
        }

        if (key === "n" || key === "N") {
            var add = document.querySelector(".new-entry");

            if (add) {
                event.preventDefault();
                if (window.mfOpenEntry) {
                    window.mfOpenEntry(add.getAttribute("href"));
                } else {
                    window.location.assign(add.getAttribute("href"));
                }
            }
        } else if (key === "/") {
            var search = document.getElementById("topbar-q");

            if (search) {
                event.preventDefault();
                search.focus();
                search.select();
            }
        } else if (key === "g" || key === "G") {
            waitingForSecondKey = true;
            chordTimer = window.setTimeout(endChord, 1500);
        } else if (key === "?") {
            event.preventDefault();
            openShortcuts();
        }
    });
})();
