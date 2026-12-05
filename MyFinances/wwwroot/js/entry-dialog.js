// New entry as a dialog over the current page (style guide example W4). The same form the
// New entry page uses is fetched without the page frame and shown in a native <dialog>, so the
// list stays visible behind it. N, the sidebar button and the phone "+" open it; Ctrl+Enter
// saves; Esc closes. Saving is an ordinary form post, so if anything here fails the person
// simply lands on the full page form. Without JavaScript the links work as before.
(function () {
    "use strict";

    if (typeof HTMLDialogElement === "undefined" || !window.fetch) { return; }

    var dialog = null;
    var body = null;

    function build() {
        dialog = document.createElement("dialog");
        dialog.className = "mf-dialog";
        dialog.setAttribute("aria-label", "New entry");
        dialog.innerHTML =
            '<div class="mf-dialog__head"><h2 class="mf-dialog__title">New entry</h2>' +
            '<button type="button" class="mf-dialog__close" aria-label="Close"><i class="bi bi-x-lg" aria-hidden="true"></i></button></div>' +
            '<div class="mf-dialog__body"></div>' +
            '<p class="mf-dialog__hint"><kbd>Ctrl</kbd> <kbd>Enter</kbd> to save · <kbd>Esc</kbd> to close</p>';
        document.body.appendChild(dialog);
        body = dialog.querySelector(".mf-dialog__body");
        dialog.querySelector(".mf-dialog__close").addEventListener("click", function () { dialog.close(); });
        // A click on the dimmed area closes it.
        dialog.addEventListener("click", function (e) { if (e.target === dialog) { dialog.close(); } });
        dialog.addEventListener("submit", function (e) {
            var form = e.target;
            if (form.id === "transaction-form" && window.FormData) {
                e.preventDefault();
                save(form, e.submitter);
            }
        });
        dialog.addEventListener("keydown", function (e) {
            if ((e.ctrlKey || e.metaKey) && e.key === "Enter") {
                var form = body.querySelector("form");
                if (form) { e.preventDefault(); form.requestSubmit(); }
            }
        });
    }

    // Puts the form into the dialog and starts the form's own script on it.
    function show(html) {
        body.innerHTML = html;
        var form = body.querySelector("form#transaction-form");
        if (!form) { throw new Error("no form"); }
        // The form posts to the same place as the full page, whatever page this is.
        form.setAttribute("action", "/Transactions/Create");

        var s = document.createElement("script");
        // A fresh copy each time, so a changed script is never served from the browser cache.
        s.src = "/js/transaction-form.js?v=" + Date.now();
        body.appendChild(s);

        var bad = form.querySelector(".input-validation-error");
        var first = bad || form.querySelector("#Amount");
        if (first) { first.focus(); }
    }

    // Saving happens in the background: a refusal shows here with what was typed kept; a save
    // sends the person to the page, which shows the confirmation and the Undo.
    function save(form, submitter) {
        var data = new FormData(form);
        if (submitter && submitter.name) { data.append(submitter.name, submitter.value); }

        fetch(form.getAttribute("action"), { method: "POST", body: data, credentials: "same-origin", headers: { "X-Dialog": "1" } })
            .then(function (r) {
                if (r.redirected) { window.location.assign(r.url); return null; }
                return r.text();
            })
            .then(function (html) { if (html !== null) { show(html); } })
            .catch(function () { form.submit(); });
    }

    function open(href) {
        if (!dialog) { build(); }

        fetch(href, { credentials: "same-origin", headers: { "X-Dialog": "1" } })
            .then(function (r) {
                if (!r.ok || r.redirected) { throw new Error("not a form"); }
                return r.text();
            })
            .then(function (html) {
                show(html);
                if (!dialog.open) { dialog.showModal(); }
            })
            .catch(function () { window.location.assign(href); });
    }

    window.mfOpenEntry = open;

    document.addEventListener("click", function (e) {
        var a = e.target.closest && e.target.closest("a.new-entry, a.tabbar-add");
        if (a && !e.ctrlKey && !e.metaKey && !e.shiftKey && e.button === 0) {
            e.preventDefault();
            open(a.getAttribute("href"));
        }
    });
})();
