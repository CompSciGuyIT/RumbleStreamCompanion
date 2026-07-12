/**
 * dashboard.js — Operator dashboard logic.
 *
 * Renders panels, handles WebSocket events, polls REST endpoints,
 * and updates the diagnostics panel.
 *
 * Phase 15a — adds a no-key banner check that shows the banner when no
 * Rumble API key is configured and links the user to the settings page.
 */
(() => {
    /* ── State ────────────────────────────────────────────────────── */
    const MAX_EVENTS = 200;
    const MAX_CHAT = 100;
    const DIAGNOSTICS_POLL_MS = 5000;

    let streamLive = false;
    let viewers = 0;
    let likes = 0;
    let dislikes = 0;
    let followers = 0;
    let subscribers = 0;
    let rantTotal = 0;
    let rantCount = 0;
    let peakViewers = 0;
    let streamStartTime = null;
    let durationTimer = null;

    /* ── Helpers ──────────────────────────────────────────────────── */
    function escapeHtml(text) {
        const div = document.createElement("div");
        div.textContent = text;
        return div.innerHTML;
    }

    function formatTime(isoString) {
        if (!isoString) return "--:--:--";
        return new Date(isoString).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" });
    }

    function formatDuration(totalSeconds) {
        const h = Math.floor(totalSeconds / 3600);
        const m = Math.floor((totalSeconds % 3600) / 60);
        const s = Math.floor(totalSeconds % 60);
        return [h, m, s].map((v) => String(v).padStart(2, "0")).join(":");
    }

    function setText(id, text) {
        const el = document.getElementById(id);
        if (el) el.textContent = text;
    }

    function setHtml(id, html) {
        const el = document.getElementById(id);
        if (el) el.innerHTML = html;
    }

    /* ── Panel Collapsing ─────────────────────────────────────────── */
    function initCollapsible() {
        document.querySelectorAll(".panel-header").forEach((header) => {
            header.addEventListener("click", () => {
                header.closest(".panel").classList.toggle("collapsed");
            });
        });
    }

    /* ── Status Bar ───────────────────────────────────────────────── */
    function updateStatusBar() {
        const dot = document.getElementById("status-dot");
        const label = document.getElementById("status-label");
        const meta = document.getElementById("status-meta");

        if (dot) dot.className = "status-dot " + (streamLive ? "live" : "offline");
        if (label) label.textContent = streamLive ? "LIVE" : "OFFLINE";

        const parts = [];
        if (viewers > 0) parts.push(viewers.toLocaleString() + " viewers");
        if (likes > 0) parts.push(likes + " likes");
        if (meta) meta.textContent = parts.join(" · ");
    }

    /* ── No-Key Banner (Phase 15a) ───────────────────────────────── */
    /**
     * Fetches /api/settings/ and shows the no-key banner if Rumble.ApiKey is
     * empty. The endpoint returns the API key masked when present, so any
     * non-empty value indicates the user has saved a key — that is the signal
     * we use to hide the banner. Silent fail keeps the dashboard usable even
     * if the settings API is unavailable.
     */
    async function checkApiKeyStatus() {
        const banner = document.getElementById("no-key-banner");
        if (!banner) return;

        try {
            const resp = await fetch("/api/settings/");
            if (!resp.ok) return;
            const data = await resp.json();

            // GET /api/settings emits the section as "RumbleApi" with the value keyed
            // "apiKey" (camelCase; the merge layer preserves the client-patch casing).
            // Tolerate a PascalCase "ApiKey" too, in case a saved patch used that casing.
            const rumble = (data && data.RumbleApi) || {};
            const apiKey = rumble.apiKey || rumble.ApiKey || "";

            banner.hidden = !!(apiKey && apiKey.length > 0);
        } catch (err) {
            console.warn("[Dashboard] Settings fetch failed:", err);
            // Leave banner in its current state — do not surface a fake
            // "no key" warning if the endpoint just happens to be down.
        }
    }

    /* ── Event Feed ───────────────────────────────────────────────── */
    function addEventToFeed(type, payload) {
        const feed = document.getElementById("event-feed");
        if (!feed) return;

        const time = formatTime(payload.occurredAt || new Date().toISOString());
        const badgeClass = getBadgeClass(type);
        const text = getEventText(type, payload);

        const item = document.createElement("div");
        item.className = "event-item";
        item.innerHTML =
            '<span class="event-time">' + time + '</span>' +
            '<span class="event-type-badge ' + badgeClass + '">' + escapeHtml(getShortType(type)) + '</span>' +
            '<span class="event-text">' + escapeHtml(text) + '</span>';

        feed.insertBefore(item, feed.firstChild);

        while (feed.children.length > MAX_EVENTS) {
            feed.removeChild(feed.lastChild);
        }
    }

    function getBadgeClass(type) {
        switch (type) {
            case "FollowerAdded": return "follower";
            case "SubscriberAdded": return "subscriber";
            case "GiftedSubReceived": return "gifted";
            case "RantReceived": return "rant";
            case "MilestoneReached": return "milestone";
            case "StreamStarted":
            case "StreamEnded": return "stream";
            case "ApiHealthChanged":
            case "ApiSchemaDriftDetected": return "health";
            case "ViewerCountChanged": return "viewer";
            default: return "";
        }
    }

    function getShortType(type) {
        switch (type) {
            case "FollowerAdded": return "Follow";
            case "SubscriberAdded": return "Sub";
            case "GiftedSubReceived": return "Gift";
            case "RantReceived": return "Rant";
            case "MilestoneReached": return "Goal";
            case "StreamStarted": return "Live";
            case "StreamEnded": return "End";
            case "ViewerCountChanged": return "Viewers";
            case "ApiHealthChanged": return "Health";
            case "ApiSchemaDriftDetected": return "Schema";
            default: return type;
        }
    }

    function getEventText(type, payload) {
        switch (type) {
            case "FollowerAdded":
                return (payload.username || "Someone") + " followed";
            case "SubscriberAdded":
                return (payload.username || "Someone") + " subscribed" +
                    (payload.amountDollars ? " ($" + payload.amountDollars + ")" : "");
            case "GiftedSubReceived":
                return (payload.purchasedBy || "Anonymous") + " gifted " + (payload.totalGifts || 1) + " sub(s)";
            case "RantReceived":
                return (payload.username || "Someone") + " ranted $" + (payload.amountDollars || 0) +
                    (payload.message ? ": " + payload.message : "");
            case "MilestoneReached":
                return (payload.threshold || 0) + " " + (payload.milestoneType || "") + " milestone";
            case "StreamStarted":
                return "Stream started: " + (payload.title || "Untitled");
            case "StreamEnded":
                return "Stream ended";
            case "ViewerCountChanged":
                return payload.current + " viewers" + (payload.previous != null ? " (was " + payload.previous + ")" : "");
            case "ApiHealthChanged":
                return (payload.isHealthy ? "Healthy: " : "Degraded: ") + (payload.feature || "") +
                    (payload.reason ? " — " + payload.reason : "");
            default:
                return type;
        }
    }

    /* ── Chat Panel ───────────────────────────────────────────────── */
    function addChatMessage(payload, isRant) {
        const chat = document.getElementById("chat-feed");
        if (!chat) return;

        const username = escapeHtml(payload.username || "Anonymous");
        const text = escapeHtml(payload.message || payload.text || "");
        const rantAmount = isRant && payload.amountDollars
            ? '<span class="rant-amount">$' + payload.amountDollars + '</span>'
            : "";

        const item = document.createElement("div");
        item.className = "chat-item" + (isRant ? " rant-msg" : "");
        item.innerHTML = '<span class="username">' + username + '</span>' + rantAmount + text;

        chat.insertBefore(item, chat.firstChild);

        while (chat.children.length > MAX_CHAT) {
            chat.removeChild(chat.lastChild);
        }
    }

    /* ── Stats Panel ──────────────────────────────────────────────── */
    function updateStats() {
        setText("stat-viewers", viewers.toLocaleString());
        setText("stat-peak", peakViewers.toLocaleString());
        setText("stat-followers", followers.toLocaleString());
        setText("stat-subscribers", subscribers.toLocaleString());
        setText("stat-rants", "$" + rantTotal.toLocaleString());
        setText("stat-rant-count", rantCount.toLocaleString());
    }

    function startDurationTimer() {
        if (durationTimer) clearInterval(durationTimer);
        durationTimer = setInterval(() => {
            if (!streamStartTime) return;
            const elapsed = (Date.now() - streamStartTime.getTime()) / 1000;
            setText("stat-duration", formatDuration(elapsed));
        }, 1000);
    }

    /* ── Diagnostics Panel ────────────────────────────────────────── */
    function pollDiagnostics() {
        fetch("/api/diagnostics")
            .then((res) => res.json())
            .then((data) => renderDiagnostics(data))
            .catch((err) => console.warn("[Dashboard] Diagnostics fetch failed:", err));
    }

    function renderDiagnostics(data) {
        /* Feature health grid */
        const featureGrid = document.getElementById("feature-health-grid");
        if (featureGrid && data.featureHealth) {
            featureGrid.innerHTML = data.featureHealth.map((f) => {
                const statusClass = (f.status || "healthy").toLowerCase();
                return '<div class="feature-row">' +
                    '<span>' + escapeHtml(f.feature) + '</span>' +
                    '<span class="feature-status ' + statusClass + '">' + escapeHtml(f.status) + '</span>' +
                    '</div>';
            }).join("");
        }

        /* Schema drift */
        if (data.schemaDrift) {
            const d = data.schemaDrift;
            setText("drift-baseline", d.baselineDate ? formatTime(d.baselineDate) : "Not established");
            setText("drift-added", "+" + (d.addedCount || 0));
            setText("drift-removed", "-" + (d.removedCount || 0));
            setText("drift-changed", "~" + (d.typeChangedCount || 0));
        }

        /* Connection status */
        if (data.connections) {
            const obs = data.connections.obsWebSocket;
            const overlay = data.connections.overlayHost;

            if (obs) {
                const obsEl = document.getElementById("conn-obs");
                if (obsEl) {
                    const statusClass = obs.status === "Connected" ? "connected"
                        : obs.status === "Disconnected" ? "disconnected"
                        : "not-configured";
                    obsEl.innerHTML = '<span>OBS WebSocket</span><span class="conn-status ' + statusClass + '">' +
                        escapeHtml(obs.status) + '</span>';
                }
            }

            if (overlay) {
                const overlayEl = document.getElementById("conn-overlay");
                if (overlayEl) {
                    overlayEl.innerHTML = '<span>Overlay Host</span><span class="conn-status ' +
                        (overlay.listening ? "connected" : "disconnected") + '">' +
                        (overlay.listening ? "Listening" : "Not Listening") +
                        ' (' + (overlay.activeClients || 0) + ' clients)</span>';
                }
            }
        }

        /* Recent errors */
        const errorList = document.getElementById("error-history");
        if (errorList && data.recentErrors) {
            errorList.innerHTML = data.recentErrors.map((e) => {
                const severity = (e.severity || "info").toLowerCase();
                return '<div class="error-entry">' +
                    '<span class="error-time">' + formatTime(e.timestamp) + '</span>' +
                    '<span class="error-severity ' + severity + '">' + escapeHtml(severity) + '</span>' +
                    '<span class="error-message">' + escapeHtml(e.message) + '</span>' +
                    '</div>';
            }).join("");
        }

        /* Session uptime */
        if (data.sessionUptime) {
            setText("stat-uptime", data.sessionUptime);
        }
    }

    /* ── WebSocket Event Handlers ─────────────────────────────────── */
    function initWebSocket() {
        /* All events go to the event feed */
        WsClient.on("*", (type, payload) => {
            if (type === "ChatMessageReceived") return;
            addEventToFeed(type, payload);
        });

        WsClient.on("FollowerAdded", () => {
            followers++;
            updateStats();
        });

        WsClient.on("SubscriberAdded", () => {
            subscribers++;
            updateStats();
        });

        WsClient.on("RantReceived", (p) => {
            rantCount++;
            rantTotal += (p.amountDollars || 0);
            addChatMessage(p, true);
            updateStats();
        });

        WsClient.on("ChatMessageReceived", (p) => {
            addChatMessage(p, false);
        });

        WsClient.on("ViewerCountChanged", (p) => {
            viewers = p.current || 0;
            if (typeof p.likes === "number") likes = p.likes;
            if (typeof p.dislikes === "number") dislikes = p.dislikes;
            if (viewers > peakViewers) peakViewers = viewers;
            updateStats();
            updateStatusBar();
        });

        WsClient.on("StreamStarted", (p) => {
            streamLive = true;
            streamStartTime = p.occurredAt ? new Date(p.occurredAt) : new Date();
            setText("status-title", p.title || "");
            updateStatusBar();
            startDurationTimer();
        });

        WsClient.on("StreamEnded", () => {
            streamLive = false;
            if (durationTimer) {
                clearInterval(durationTimer);
                durationTimer = null;
            }
            updateStatusBar();
        });

        WsClient.on("DiagnosticToast", (toast) => {
            ToastManager.show(toast);
        });

        WsClient.on("_connected", () => {
            setText("ws-status", "Connected");
        });

        WsClient.on("_disconnected", () => {
            setText("ws-status", "Reconnecting...");
        });
    }

    /* ── Chat & Games panel ───────────────────────────────────────── */
    function initChatGames() {
        const responses = [];

        function on(id, fn) { const el = document.getElementById(id); if (el) el.addEventListener("click", fn); }
        function val(id) { const el = document.getElementById(id); return el ? el.value.trim() : ""; }

        async function postJson(url, body) {
            try {
                const resp = await fetch(url, {
                    method: "POST",
                    headers: body ? { "Content-Type": "application/json" } : {},
                    body: body ? JSON.stringify(body) : undefined
                });
                const data = await resp.json().catch(() => ({}));
                if (!resp.ok || data.ok === false) {
                    ToastManager.show({ severity: "warning", title: "Chat & Games",
                        message: data.message || ("Request failed (" + resp.status + ")"), autoDismissSeconds: 6 });
                    return null;
                }
                return data;
            } catch {
                ToastManager.show({ severity: "error", title: "Chat & Games", message: "Network error", autoDismissSeconds: 6 });
                return null;
            }
        }

        function collectOptions() {
            return Array.from(document.querySelectorAll("#cg-options .cg-option"))
                .map((i) => i.value.trim()).filter((v) => v.length);
        }

        on("cg-start-scramble", () => postJson("/api/chat/game/start", { gameType: "WordScramble" }));
        on("cg-start-trivia", () => postJson("/api/chat/game/start", { gameType: "Trivia" }));
        on("cg-end-game", () => postJson("/api/chat/game/end"));
        on("cg-start-prediction", () => {
            const opts = collectOptions();
            postJson("/api/chat/game/start", { gameType: "Prediction", args: [val("cg-question"), ...opts].join(" | ") });
        });
        on("cg-start-poll", () => postJson("/api/chat/poll/start", { question: val("cg-question"), options: collectOptions() }));
        on("cg-end-poll", () => postJson("/api/chat/poll/end"));
        on("cg-resolve-btn", () => {
            const opt = parseInt((document.getElementById("cg-resolve-option") || {}).value, 10) || 1;
            postJson("/api/chat/game/resolve", { option: opt });
        });
        on("cg-add-option", () => {
            const container = document.getElementById("cg-options");
            if (!container || container.children.length >= 6) return;
            const input = document.createElement("input");
            input.type = "text"; input.className = "cg-option";
            input.placeholder = "Option " + (container.children.length + 1);
            container.appendChild(input);
        });

        function renderLeaderboard(entries) {
            const el = document.getElementById("cg-leaderboard");
            if (!el) return;
            el.innerHTML = (entries && entries.length)
                ? entries.map((e) => '<div class="cg-row"><span>' + escapeHtml(e.username)
                    + '</span><span>' + escapeHtml(e.points) + '</span></div>').join("")
                : "<em>empty</em>";
        }

        /* Enums arrive camelCase from the serializer (none/idle/running/ended,
           wordScramble/trivia/prediction). */
        function renderGameState(s) {
            if (!s || s.gameType === "none" || s.phase === "idle") {
                setText("cg-status", "No game running.");
            } else if (s.phase === "ended") {
                setText("cg-status", s.message || "No game running.");
            } else {
                setText("cg-status", s.gameType + " (" + s.phase + ")" + (s.prompt ? " — " + s.prompt : ""));
            }
            const resolveBtn = document.getElementById("cg-resolve-btn");
            if (resolveBtn) resolveBtn.hidden = !(s && s.gameType === "prediction" && s.phase === "running");
            renderLeaderboard(s && s.leaderboard);
        }

        function renderPoll(s) {
            if (!s) return;
            setText("cg-status", "Poll: " + s.question + " [" + (s.tallies || []).join("/") + "]"
                + (s.isActive ? "" : " (ended)"));
        }

        function addResponse(r) {
            responses.unshift(r);
            if (responses.length > 10) responses.pop();
            const el = document.getElementById("cg-responses");
            if (el) el.innerHTML = responses.map((x) => '<div class="cg-row"><span>!'
                + escapeHtml(x.command) + '</span><span>' + escapeHtml(x.text) + '</span></div>').join("");
        }

        WsClient.on("GameStateChanged", renderGameState);
        WsClient.on("PollStateChanged", renderPoll);
        WsClient.on("CommandResponse", addResponse);

        function hydrate() {
            fetch("/api/chat/state").then((r) => r.ok ? r.json() : null).then((state) => {
                if (!state) return;
                if (state.game) renderGameState(state.game);
                if (state.poll) renderPoll(state.poll);
            }).catch(() => { /* WS will populate */ });
        }
        WsClient.on("_connected", hydrate);
        hydrate();
    }

    /* B.8.1: seed the dashboard's counters from the session so a reload mid-stream
       doesn't show zeros until the next event. */
    function hydrateOverlayState() {
        fetch("/api/overlay/state").then((r) => r.ok ? r.json() : null).then((s) => {
            if (!s || !s.isLive) return;
            streamLive = true;
            viewers = s.currentViewers || 0;
            peakViewers = s.peakViewers || 0;
            likes = s.likes || 0;
            followers = s.followersGained || 0;
            subscribers = s.subscribersGained || 0;
            rantTotal = s.totalRantDollars || 0;
            if (s.title) setText("status-title", s.title);
            if (s.startedAt) { streamStartTime = new Date(s.startedAt); startDurationTimer(); }
            updateStats();
            updateStatusBar();
        }).catch(() => {});
    }

    /* ── Initialization ───────────────────────────────────────────── */
    function init() {
        initCollapsible();
        initWebSocket();
        initChatGames();
        ToastManager.init();
        updateStats();
        updateStatusBar();
        hydrateOverlayState();
        WsClient.on("_connected", hydrateOverlayState);

        /* Phase 15a — show no-key banner on initial load if needed. */
        checkApiKeyStatus();

        /* Poll diagnostics endpoint periodically */
        pollDiagnostics();
        setInterval(pollDiagnostics, DIAGNOSTICS_POLL_MS);
    }

    /* ── Go-Live Intent Button (contracts §8.4) ────────────────── */
    function initGoLive() {
        const btn = document.getElementById("golive-btn");
        if (!btn) return;

        async function fireGoLive() {
            btn.disabled = true;
            btn.textContent = "Sending...";
            try {
                const resp = await fetch("/api/golive", { method: "POST" });
                if (resp.ok) {
                    btn.textContent = "Sent!";
                    btn.classList.add("fired");
                    setTimeout(() => {
                        btn.textContent = "Go Live";
                        btn.classList.remove("fired");
                        btn.disabled = false;
                    }, 3000);
                } else {
                    btn.textContent = "Failed";
                    setTimeout(() => { btn.textContent = "Go Live"; btn.disabled = false; }, 2000);
                }
            } catch {
                btn.textContent = "Error";
                setTimeout(() => { btn.textContent = "Go Live"; btn.disabled = false; }, 2000);
            }
        }

        btn.addEventListener("click", fireGoLive);

        document.addEventListener("keydown", (e) => {
            if (e.ctrlKey && e.key === "g") {
                e.preventDefault();
                if (!btn.disabled) fireGoLive();
            }
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", () => { init(); initGoLive(); });
    } else {
        init();
        initGoLive();
    }
})();
