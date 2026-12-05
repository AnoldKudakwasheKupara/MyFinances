// FormSteps (style guide: Forms). A long form becomes short steps, one question group at a time.
//
//   <form data-steps> ... <div data-step data-step-title="About it"> fields </div> ... </form>
//
// Each [data-step] is one step. The form's own submit buttons stay at the end: only the last step
// shows them; earlier steps show Back and Next. Next checks the fields of the step first. After the
// server refuses a save, the form opens on the first step that holds an error. Without JavaScript
// every step simply shows, so the form still works.
(function () {
    "use strict";

    function init(form) {
        var steps = Array.prototype.slice.call(form.querySelectorAll("[data-step]"));
        if (steps.length < 2) { return; }

        var submits = Array.prototype.slice.call(form.querySelectorAll("button[type=submit], input[type=submit]"));
        var actions = submits.length ? submits[0].parentNode : form;
        var current = 0;

        var bar = document.createElement("div");
        bar.className = "mf-steps";
        bar.setAttribute("role", "group");
        bar.setAttribute("aria-label", "Progress");
        bar.innerHTML = '<div class="mf-steps__label" aria-live="polite"></div><div class="mf-steps__dots" aria-hidden="true"></div>';
        steps[0].parentNode.insertBefore(bar, steps[0]);
        var label = bar.querySelector(".mf-steps__label");
        var dots = bar.querySelector(".mf-steps__dots");
        steps.forEach(function () { dots.appendChild(document.createElement("i")); });

        function button(text, cls, handler) {
            var b = document.createElement("button");
            b.type = "button";
            b.className = cls;
            b.textContent = text;
            b.addEventListener("click", handler);
            return b;
        }

        var back = button("Back", "mf-btn mf-btn--ghost", function () { show(current - 1); });
        var next = button("Next", "mf-btn mf-btn--primary", function () { advance(); });

        // Normally Back and Next join the form's own buttons. When those sit inside a step (the
        // plan editor), the buttons would vanish with it, so Back and Next get a bar of their own.
        var lastStep = steps[steps.length - 1];
        if (lastStep.contains(actions)) {
            var nav = document.createElement("div");
            nav.className = "form-actions mf-steps__nav";
            nav.appendChild(back);
            nav.appendChild(next);
            lastStep.parentNode.insertBefore(nav, lastStep.nextSibling);
        } else {
            actions.insertBefore(back, actions.firstChild);
            actions.appendChild(next);
        }

        function stepValid(index) {
            var fields = steps[index].querySelectorAll("input, select, textarea");
            for (var i = 0; i < fields.length; i++) {
                var f = fields[i];
                if (!f.disabled && f.type !== "hidden" && f.offsetParent !== null && !f.checkValidity()) {
                    f.reportValidity();
                    return false;
                }
            }
            return true;
        }

        function advance() {
            if (stepValid(current)) { show(current + 1); }
        }

        function show(index) {
            current = Math.max(0, Math.min(steps.length - 1, index));
            steps.forEach(function (s, i) { s.hidden = i !== current; });
            var last = current === steps.length - 1;
            back.hidden = current === 0;
            next.hidden = last;
            submits.forEach(function (b) { b.hidden = !last; });
            label.textContent = "Step " + (current + 1) + " of " + steps.length + " · " + (steps[current].getAttribute("data-step-title") || "");
            Array.prototype.forEach.call(dots.children, function (d, i) { d.className = i <= current ? "d" : ""; });
            var first = steps[current].querySelector("input:not([type=hidden]), select, textarea");
            if (first && index !== 0 && first.offsetParent !== null) { first.focus({ preventScroll: true }); }
        }

        // Enter moves on instead of saving half a form.
        form.addEventListener("keydown", function (e) {
            if (e.key === "Enter" && current < steps.length - 1 && e.target.tagName !== "TEXTAREA" && e.target.tagName !== "BUTTON") {
                e.preventDefault();
                advance();
            }
        });

        // Open on the step that holds the first refused field.
        var bad = -1;
        steps.forEach(function (s, i) {
            if (bad < 0 && s.querySelector(".input-validation-error, .field-validation-error")) { bad = i; }
        });
        show(bad < 0 ? 0 : bad);
    }

    document.addEventListener("DOMContentLoaded", function () {
        Array.prototype.forEach.call(document.querySelectorAll("form[data-steps]"), init);
    });
})();
