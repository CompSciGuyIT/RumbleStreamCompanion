/**
 * ws-client.js — Shared WebSocket connection with automatic reconnect.
 *
 * All overlay and dashboard pages include this script. It connects to the
 * OverlayHost /ws endpoint and dispatches parsed messages to registered handlers.
 *
 * Usage:
 *   WsClient.on("FollowerAdded", (payload) => { ... });
 *   WsClient.on("DiagnosticToast", (payload) => { ... });
 */
const WsClient = (() => {
    const handlers = {};
    let ws = null;
    let reconnectTimer = null;
    let reconnectDelay = 1000;
    const MAX_RECONNECT_DELAY = 15000;

    function getWsUrl() {
        const loc = window.location;
        const protocol = loc.protocol === "https:" ? "wss:" : "ws:";
        return protocol + "//" + loc.host + "/ws";
    }

    function connect() {
        if (ws && (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING)) {
            return;
        }

        ws = new WebSocket(getWsUrl());

        ws.onopen = () => {
            console.log("[WsClient] Connected");
            reconnectDelay = 1000;
            dispatch("_connected", {});
        };

        ws.onmessage = (event) => {
            try {
                const envelope = JSON.parse(event.data);
                const type = envelope.type;
                const payload = envelope.payload;

                if (type && handlers[type]) {
                    handlers[type].forEach((fn) => fn(payload));
                }

                /* Wildcard handler — receives every message */
                if (handlers["*"]) {
                    handlers["*"].forEach((fn) => fn(type, payload));
                }
            } catch (err) {
                console.warn("[WsClient] Failed to parse message:", err);
            }
        };

        ws.onclose = (event) => {
            console.log("[WsClient] Disconnected (code " + event.code + "). Reconnecting in " + reconnectDelay + "ms...");
            dispatch("_disconnected", {});
            scheduleReconnect();
        };

        ws.onerror = (err) => {
            console.warn("[WsClient] Error:", err);
            ws.close();
        };
    }

    function scheduleReconnect() {
        if (reconnectTimer) return;
        reconnectTimer = setTimeout(() => {
            reconnectTimer = null;
            reconnectDelay = Math.min(reconnectDelay * 1.5, MAX_RECONNECT_DELAY);
            connect();
        }, reconnectDelay);
    }

    function dispatch(type, payload) {
        if (handlers[type]) {
            handlers[type].forEach((fn) => fn(payload));
        }
    }

    /**
     * Register a handler for a specific message type.
     * Use "*" to receive all messages (callback receives type and payload).
     * Use "_connected" / "_disconnected" for connection state changes.
     */
    function on(type, callback) {
        if (!handlers[type]) {
            handlers[type] = [];
        }
        handlers[type].push(callback);
    }

    /**
     * Remove a previously registered handler.
     */
    function off(type, callback) {
        if (handlers[type]) {
            handlers[type] = handlers[type].filter((fn) => fn !== callback);
        }
    }

    /**
     * Returns true if the WebSocket is currently connected.
     */
    function isConnected() {
        return ws !== null && ws.readyState === WebSocket.OPEN;
    }

    /* Auto-connect when the script loads */
    if (typeof window !== "undefined") {
        if (document.readyState === "loading") {
            document.addEventListener("DOMContentLoaded", connect);
        } else {
            connect();
        }
    }

    return { on, off, isConnected, connect };
})();
