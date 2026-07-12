/**
 * overlay-base.js — Shared animation and transition helpers for OBS overlays.
 *
 * Provides show/hide with CSS class toggling and timed auto-dismiss.
 * All overlay pages include this after ws-client.js.
 */
const OverlayBase = (() => {
    /**
     * Shows an element by adding the "visible" class and removing "hidden".
     * @param {HTMLElement} el  The element to show.
     */
    function show(el) {
        if (!el) return;
        el.classList.remove("hidden");
        el.classList.add("visible");
    }

    /**
     * Hides an element by adding the "hidden" class and removing "visible".
     * @param {HTMLElement} el  The element to hide.
     */
    function hide(el) {
        if (!el) return;
        el.classList.remove("visible");
        el.classList.add("hidden");
    }

    /**
     * Shows an element, then auto-hides it after the given duration.
     * @param {HTMLElement} el        The element to animate.
     * @param {number}      durationMs How long to stay visible (milliseconds).
     * @returns {number} The timeout ID (can be cleared with clearTimeout).
     */
    function showThenHide(el, durationMs) {
        show(el);
        return setTimeout(() => hide(el), durationMs);
    }

    /**
     * Formats a DateTimeOffset/ISO string as a short local time (HH:MM:SS).
     * @param {string} isoString  ISO 8601 timestamp.
     * @returns {string} Formatted time string.
     */
    function formatTime(isoString) {
        if (!isoString) return "--:--:--";
        const d = new Date(isoString);
        return d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" });
    }

    /**
     * Formats a duration in seconds as HH:MM:SS.
     * @param {number} totalSeconds  Duration in seconds.
     * @returns {string} Formatted duration string.
     */
    function formatDuration(totalSeconds) {
        const h = Math.floor(totalSeconds / 3600);
        const m = Math.floor((totalSeconds % 3600) / 60);
        const s = Math.floor(totalSeconds % 60);
        return [h, m, s].map((v) => String(v).padStart(2, "0")).join(":");
    }

    /**
     * Safely sets textContent on an element found by ID.
     * @param {string} id   The element ID.
     * @param {string} text The text to set.
     */
    function setText(id, text) {
        const el = document.getElementById(id);
        if (el) el.textContent = text;
    }

    /**
     * Creates a DOM element with optional classes and text.
     * @param {string}   tag       Tag name (e.g. "div", "span").
     * @param {string[]} classes   CSS class names.
     * @param {string}   [text]    Optional text content.
     * @returns {HTMLElement}
     */
    function createElement(tag, classes, text) {
        const el = document.createElement(tag);
        if (classes && classes.length) el.classList.add(...classes);
        if (text) el.textContent = text;
        return el;
    }

    return { show, hide, showThenHide, formatTime, formatDuration, setText, createElement };
})();
