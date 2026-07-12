/**
 * toast.js — Toast notification renderer for the operator dashboard.
 *
 * Renders floating notification cards in the top-right corner.
 * - Maximum 5 visible simultaneously.
 * - Critical toasts require manual dismissal (click the X).
 * - All others auto-dismiss after the specified duration.
 * - If more than 5 arrive, the oldest auto-dismiss toast is removed early.
 */
const ToastManager = (() => {
    const MAX_VISIBLE = 5;
    let container = null;
    const activeToasts = [];

    function init() {
        container = document.getElementById("toast-container");
        if (!container) {
            container = document.createElement("div");
            container.id = "toast-container";
            container.className = "toast-container";
            document.body.appendChild(container);
        }
    }

    function show(toast) {
        if (!container) init();

        /* Enforce max visible — remove oldest auto-dismiss toast */
        while (activeToasts.length >= MAX_VISIBLE) {
            const removable = activeToasts.find((t) => t.autoDismiss);
            if (removable) {
                dismiss(removable.id);
            } else {
                break;
            }
        }

        const severity = (toast.severity || "info").toLowerCase();
        const autoDismissSeconds = toast.autoDismissSeconds;
        const toastId = toast.id || ("toast-" + Date.now() + "-" + Math.random().toString(36).slice(2, 6));

        const el = document.createElement("div");
        el.className = "toast severity-" + severity;
        el.dataset.toastId = toastId;

        const severityBadge = '<span class="toast-severity-badge ' + severity + '">' + escapeHtml(severity) + '</span>';

        el.innerHTML =
            '<div class="toast-header">' +
                '<span class="toast-title">' + severityBadge + escapeHtml(toast.title || "") + '</span>' +
                '<button class="toast-close" aria-label="Dismiss">&times;</button>' +
            '</div>' +
            '<div class="toast-message">' + escapeHtml(toast.message || "") + '</div>';

        /* Close button */
        el.querySelector(".toast-close").addEventListener("click", () => dismiss(toastId));

        container.appendChild(el);

        const entry = {
            id: toastId,
            el: el,
            autoDismiss: autoDismissSeconds != null,
            timer: null
        };

        /* Auto-dismiss timer (null = manual dismiss only, used for Critical toasts) */
        if (autoDismissSeconds != null && autoDismissSeconds > 0) {
            entry.timer = setTimeout(() => dismiss(toastId), autoDismissSeconds * 1000);
        }

        activeToasts.push(entry);
    }

    function dismiss(toastId) {
        const idx = activeToasts.findIndex((t) => t.id === toastId);
        if (idx === -1) return;

        const entry = activeToasts[idx];
        if (entry.timer) clearTimeout(entry.timer);

        entry.el.classList.add("exiting");
        setTimeout(() => {
            entry.el.remove();
        }, 350);

        activeToasts.splice(idx, 1);
    }

    function escapeHtml(text) {
        const div = document.createElement("div");
        div.textContent = text;
        return div.innerHTML;
    }

    return { init, show, dismiss };
})();
