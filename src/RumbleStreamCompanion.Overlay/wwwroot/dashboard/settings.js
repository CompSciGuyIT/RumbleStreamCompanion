// settings.js — Phase 15b.2 settings page logic.
//
// Extends Phase 15b.1 with Export and Import functionality:
//   Export  — GET /api/settings/export  (browser download via Content-Disposition)
//   Import  — POST /api/settings/import/preview + /apply with per-section checkboxes
//
// Section key → JSON top-level key mapping:
//   rumbleApi     → RumbleApi
//   polling       → Polling
//   obs           → Obs
//   watchdog      → Watchdog
//   alerts        → AlertRules   (stored under AlertRules.Rules array)
//   session       → Session
//   overlay       → Overlay
//   schemaMonitor → SchemaMonitor
//   report        → Report

const API_BASE = "/api/settings";

// Map from UI section key to JSON property name used in the API payload.
const SECTION_KEY_MAP = {
  rumbleApi:     "RumbleApi",
  polling:       "Polling",
  obs:           "Obs",
  watchdog:      "Watchdog",
  alerts:        "AlertRules",
  session:       "Session",
  overlay:       "Overlay",
  schemaMonitor: "SchemaMonitor",
  report:        "Report",
  chatCommands:  "ChatCommands",
  chatGames:     "ChatGames",
};

// All 9 section keys in sidebar order.
const ALL_SECTIONS = Object.keys(SECTION_KEY_MAP);

// Event types available in the Alerts rule editor dropdown.
const ALERT_EVENT_TYPES = [
  "FollowerAdded",
  "SubscriberAdded",
  "GiftedSubReceived",
  "RantReceived",
  "ChatMessageReceived",
  "ViewerCountChanged",
  "MilestoneReached",
  "StreamStarted",
  "StreamEnded",
  "ApiHealthChanged",
  "ApiSchemaDriftDetected",
];

// ── Application state ─────────────────────────────────────────────

const state = {
  // Full merged data as loaded from GET /api/settings
  loaded: {},
  // Per-section dirty flag (true when the user has edited fields)
  dirty: Object.fromEntries(ALL_SECTIONS.map(k => [k, false])),
  // Track whether the user has edited each secret field since load.
  // If untouched we omit the field from PUT (avoids overwriting stored value with mask).
  secretsDirty: {
    apiKey:      false,
    obsPassword: false,
  },
  // Alerts-specific state
  alerts: {
    rules:         [],   // in-memory array of rule objects
    selectedIndex: null, // currently selected rule index (null = none)
  },
  // In-memory array of allowed origins for the Overlay chip-list
  overlayOrigins: [],
  // In-memory chip-list arrays for the ChatCommands section
  chatModeratorBadges: [],
  chatDisabledCommands: [],
};

// ── Bootstrap ─────────────────────────────────────────────────────

document.addEventListener("DOMContentLoaded", async () => {
  attachTabHandlers();
  attachToolbarHandlers();
  attachImportModalHandlers();
  attachPerSectionHandlers();
  attachAlertsHandlers();
  attachOverlayChipHandlers();
  attachChatChipHandlers();
  attachSecretToggleHandlers();
  await loadSettings();
});

// ── Load ──────────────────────────────────────────────────────────

async function loadSettings() {
  try {
    const resp = await fetch(API_BASE + "/");
    if (!resp.ok) throw new Error("HTTP " + resp.status);
    const data = await resp.json();
    state.loaded = data;
    populateAllPanels(data);
    updateAllStatusDots(data);
    resetAllDirtyFlags();
  } catch (err) {
    showToast("Failed to load settings: " + err.message, "error");
  }
}

// ── Populate panels ───────────────────────────────────────────────

function populateAllPanels(data) {
  populateRumbleApi(data.RumbleApi || {});
  populatePolling(data.Polling || {});
  populateObs(data.Obs || {});
  populateWatchdog(data.Watchdog || {});
  populateAlerts(data.AlertRules || {});
  populateSession(data.Session || {});
  populateOverlay(data.Overlay || {});
  populateSchemaMonitor(data.SchemaMonitor || {});
  populateReport(data.Report || {});
  populateChatCommands(data.ChatCommands || {});
  populateChatGames(data.ChatGames || {});
}

function setInputValue(id, value) {
  const el = document.getElementById(id);
  if (!el) return;
  if (el.type === "checkbox") {
    el.checked = value === true || value === "true";
  } else {
    el.value = value ?? "";
  }
}

function populateRumbleApi(d) {
  setInputValue("rumbleApi-ApiKey",         d.ApiKey ?? "");
  setInputValue("rumbleApi-BaseUrl",         d.BaseUrl ?? "");
  setInputValue("rumbleApi-TimeoutSeconds",  d.TimeoutSeconds ?? "");
  setInputValue("rumbleApi-UseSampleData",   d.UseSampleData ?? false);
  setInputValue("rumbleApi-SampleDataPath",  d.SampleDataPath ?? "");
  state.secretsDirty.apiKey = false;
}

function populatePolling(d) {
  setInputValue("polling-LiveIntervalSeconds",       d.LiveIntervalSeconds ?? "");
  setInputValue("polling-OfflineIntervalSeconds",    d.OfflineIntervalSeconds ?? "");
  setInputValue("polling-ViewerSampleEveryNthPoll",  d.ViewerSampleEveryNthPoll ?? "");
}

function populateObs(d) {
  setInputValue("obs-Enabled",   d.Enabled ?? false);
  setInputValue("obs-Host",      d.Host ?? "");
  setInputValue("obs-Port",      d.Port ?? "");
  setInputValue("obs-Password",  d.Password ?? "");
  state.secretsDirty.obsPassword = false;
}

function populateWatchdog(d) {
  setInputValue("watchdog-IntervalSeconds",           d.IntervalSeconds ?? "");
  setInputValue("watchdog-StalePollThresholdSeconds", d.StalePollThresholdSeconds ?? "");
  setInputValue("watchdog-ConsecutiveFailureThreshold", d.ConsecutiveFailureThreshold ?? "");
}

function populateAlerts(d) {
  state.alerts.rules = Array.isArray(d.Rules) ? d.Rules.map(r => Object.assign({}, r)) : [];
  state.alerts.selectedIndex = null;
  renderAlertsList();
  showAlertsEmptyState();
}

function populateSession(d) {
  setInputValue("session-GapTimeoutMinutes",          d.GapTimeoutMinutes ?? "");
  setInputValue("session-MaxChatRetained",            d.MaxChatRetained ?? "");
  setInputValue("session-MaxErrorLogEntries",         d.MaxErrorLogEntries ?? "");
  setInputValue("session-MilestoneFollowerInterval",  d.MilestoneFollowerInterval ?? "");
  setInputValue("session-MilestoneSubscriberInterval", d.MilestoneSubscriberInterval ?? "");
}

function populateOverlay(d) {
  setInputValue("overlay-Port", d.Port ?? "");
  state.overlayOrigins = Array.isArray(d.AllowedOrigins) ? [...d.AllowedOrigins] : [];
  renderOriginChips();
}

function populateSchemaMonitor(d) {
  setInputValue("schemaMonitor-SnapshotDirectory", d.SnapshotDirectory ?? "");
}

function populateReport(d) {
  setInputValue("report-OutputDirectory",     d.OutputDirectory ?? "");
  setInputValue("report-Format",              d.Format ?? "json+markdown");
  setInputValue("report-AutoSaveOnStreamEnd", d.AutoSaveOnStreamEnd ?? true);
}

function populateChatCommands(d) {
  setInputValue("chatCommands-Enabled",           d.Enabled ?? true);
  setInputValue("chatCommands-Prefix",            d.Prefix ?? "!");
  setInputValue("chatCommands-GlobalCooldownMs",  d.GlobalCooldownMs ?? "");
  setInputValue("chatCommands-PerUserCooldownMs", d.PerUserCooldownMs ?? "");
  state.chatModeratorBadges  = Array.isArray(d.ModeratorBadges)  ? [...d.ModeratorBadges]  : [];
  state.chatDisabledCommands = Array.isArray(d.DisabledCommands) ? [...d.DisabledCommands] : [];
  renderChatChips("ModeratorBadges", state.chatModeratorBadges);
  renderChatChips("DisabledCommands", state.chatDisabledCommands);
}

function populateChatGames(d) {
  setInputValue("chatGames-Enabled",             d.Enabled ?? true);
  setInputValue("chatGames-RoundSeconds",        d.RoundSeconds ?? "");
  setInputValue("chatGames-PointsPerWin",        d.PointsPerWin ?? "");
  setInputValue("chatGames-MaxLeaderboardEntries", d.MaxLeaderboardEntries ?? "");
  setInputValue("chatGames-TriviaQuestionsPath", d.TriviaQuestionsPath ?? "");
  setInputValue("chatGames-ScrambleWordsPath",   d.ScrambleWordsPath ?? "");
}

// ── Status dots ───────────────────────────────────────────────────

function updateAllStatusDots(data) {
  const rumble = data.RumbleApi || {};
  const obs    = data.Obs || {};

  // rumbleApi: ok if ApiKey present and not empty
  const apiKey = rumble.ApiKey || "";
  setStatusDot("rumbleApi", apiKey.length > 0 ? "ok" : "neutral");

  // obs: ok if Enabled + Host present, warn if Enabled but no host, neutral if disabled
  if (obs.Enabled) {
    const host = (obs.Host || "").trim();
    setStatusDot("obs", host.length > 0 ? "ok" : "warn");
  } else {
    setStatusDot("obs", "neutral");
  }

  // All others neutral on load
  ["polling", "watchdog", "alerts", "session", "overlay", "schemaMonitor", "report"]
    .forEach(key => setStatusDot(key, "neutral"));
}

function setStatusDot(sectionKey, status) {
  const dot = document.querySelector("[data-status-tab='" + sectionKey + "']");
  if (!dot) return;
  dot.className = "status-dot status-dot--" + status;
}

function flashOkDot(sectionKey) {
  setStatusDot(sectionKey, "ok");
}

// ── Tab switching ─────────────────────────────────────────────────

function attachTabHandlers() {
  document.querySelectorAll(".settings-tab").forEach(btn => {
    btn.addEventListener("click", () => {
      const key = btn.dataset.tab;
      activateTab(key);
    });
  });
}

function activateTab(key) {
  document.querySelectorAll(".settings-tab").forEach(btn => {
    btn.classList.toggle("is-active", btn.dataset.tab === key);
  });
  document.querySelectorAll(".settings-panel").forEach(panel => {
    panel.classList.toggle("is-active", panel.dataset.panel === key);
  });
}

// ── Toolbar ───────────────────────────────────────────────────────

function attachToolbarHandlers() {
  document.getElementById("btn-reset")?.addEventListener("click", onReset);
  document.getElementById("btn-export")?.addEventListener("click", onExport);
  document.getElementById("btn-import")?.addEventListener("click", onImportOpen);
}

// ── Export ────────────────────────────────────────────────────────

function onExport() {
  // Trigger the browser's native file download.
  // The server sets Content-Disposition: attachment so the browser saves the file.
  window.location.assign(API_BASE + "/export");
}

// ── Import ────────────────────────────────────────────────────────

// Import workflow state (scoped to a single modal session).
const importState = {
  rawPayload: null,  // the parsed JSON object from the file (full envelope or bare sections)
  preview:    null,  // the ImportPreview returned by the server
};

function onImportOpen() {
  resetImportModal();
  const modal = document.getElementById("import-modal");
  modal?.showModal();
}

function resetImportModal() {
  importState.rawPayload = null;
  importState.preview    = null;

  const fileInput  = document.getElementById("import-file-input");
  const fileName   = document.getElementById("import-file-name");
  const preview    = document.getElementById("import-preview");
  const errorBox   = document.getElementById("import-error");
  const applyBtn   = document.getElementById("btn-import-apply");

  if (fileInput)  fileInput.value  = "";
  if (fileName)   fileName.textContent = "No file selected";
  if (preview)    preview.hidden = true;
  if (errorBox) { errorBox.hidden = true; errorBox.textContent = ""; }
  if (applyBtn)   applyBtn.disabled = true;
}

function attachImportModalHandlers() {
  const modal     = document.getElementById("import-modal");
  const fileInput = document.getElementById("import-file-input");
  const cancelBtn = document.getElementById("btn-import-cancel");
  const closeBtn  = document.getElementById("btn-import-close");
  const applyBtn  = document.getElementById("btn-import-apply");

  fileInput?.addEventListener("change", onImportFileSelected);
  cancelBtn?.addEventListener("click", () => modal?.close());
  closeBtn?.addEventListener("click",  () => modal?.close());
  applyBtn?.addEventListener("click",  onImportApply);

  // Close when backdrop is clicked.
  modal?.addEventListener("click", (e) => {
    if (e.target === modal) modal.close();
  });
}

async function onImportFileSelected(e) {
  const file = e.target.files?.[0];
  if (!file) return;

  const fileName = document.getElementById("import-file-name");
  if (fileName) fileName.textContent = file.name;

  const errorBox = document.getElementById("import-error");
  const preview  = document.getElementById("import-preview");
  const applyBtn = document.getElementById("btn-import-apply");

  // Hide previous results.
  if (errorBox) { errorBox.hidden = true; errorBox.textContent = ""; }
  if (preview)    preview.hidden = true;
  if (applyBtn)   applyBtn.disabled = true;

  // Read and parse the file.
  let parsed;
  try {
    const text = await file.text();
    parsed = JSON.parse(text);
  } catch (err) {
    showImportError("Could not read file: " + err.message);
    return;
  }

  importState.rawPayload = parsed;

  // Ask the server to preview.
  try {
    const resp = await fetch(API_BASE + "/import/preview", {
      method:  "POST",
      headers: { "Content-Type": "application/json" },
      body:    JSON.stringify(parsed),
    });
    if (!resp.ok) throw new Error("HTTP " + resp.status);
    const data = await resp.json();
    importState.preview = data;
    renderImportPreview(data);
  } catch (err) {
    showImportError("Preview failed: " + err.message);
  }
}

function renderImportPreview(preview) {
  const previewEl  = document.getElementById("import-preview");
  const metaEl     = document.getElementById("import-meta");
  const listEl     = document.getElementById("import-section-list");
  const warningsEl = document.getElementById("import-warnings");
  const warnListEl = document.getElementById("import-warnings-list");
  const applyBtn   = document.getElementById("btn-import-apply");

  if (!previewEl) return;

  // Meta summary.
  if (metaEl) {
    const parts = [];
    if (preview.App)        parts.push(preview.App);
    if (preview.AppVersion) parts.push("v" + preview.AppVersion);
    if (preview.ExportedAt) {
      try {
        const d = new Date(preview.ExportedAt);
        parts.push("exported " + d.toLocaleString());
      } catch { /* ignore parse error */ }
    }
    metaEl.textContent = parts.join(" · ") || "";
  }

  // Section checkboxes.
  if (listEl) {
    listEl.innerHTML = "";

    const known   = Array.isArray(preview.KnownSections)   ? preview.KnownSections   : [];
    const unknown = Array.isArray(preview.UnknownSections) ? preview.UnknownSections : [];

    known.forEach(sectionName => {
      const li       = document.createElement("li");
      li.className   = "import-modal__list-item";
      const checkbox = document.createElement("input");
      checkbox.type    = "checkbox";
      checkbox.id      = "import-chk-" + sectionName;
      checkbox.name    = "import-section";
      checkbox.value   = sectionName;
      checkbox.checked = true;
      checkbox.setAttribute("aria-label", sectionName);
      const label      = document.createElement("label");
      label.htmlFor    = "import-chk-" + sectionName;
      label.textContent = sectionName;
      li.appendChild(checkbox);
      li.appendChild(label);
      listEl.appendChild(li);
    });

    unknown.forEach(sectionName => {
      const li     = document.createElement("li");
      li.className = "import-modal__list-item import-modal__list-item--unknown";
      li.textContent = sectionName + " (unknown — will be ignored)";
      listEl.appendChild(li);
    });
  }

  // Warnings.
  const warnings = Array.isArray(preview.Warnings) ? preview.Warnings : [];
  if (warningsEl && warnListEl) {
    if (warnings.length > 0) {
      warnListEl.innerHTML = "";
      warnings.forEach(w => {
        const li = document.createElement("li");
        li.textContent = w;
        warnListEl.appendChild(li);
      });
      warningsEl.hidden = false;
    } else {
      warningsEl.hidden = true;
    }
  }

  const knownCount = Array.isArray(preview.KnownSections) ? preview.KnownSections.length : 0;
  if (applyBtn) applyBtn.disabled = (knownCount === 0);
  previewEl.hidden = false;
}

async function onImportApply() {
  if (!importState.rawPayload || !importState.preview) return;

  // Collect checked sections.
  const checked = Array.from(
    document.querySelectorAll("input[name='import-section']:checked")
  ).map(cb => cb.value);

  if (checked.length === 0) {
    showToast("Select at least one section to apply.", "info");
    return;
  }

  const applyBtn = document.getElementById("btn-import-apply");
  if (applyBtn) { applyBtn.disabled = true; applyBtn.textContent = "Applying..."; }

  try {
    const resp = await fetch(API_BASE + "/import/apply", {
      method:  "POST",
      headers: { "Content-Type": "application/json" },
      body:    JSON.stringify({
        payload:  importState.rawPayload,
        sections: checked,
      }),
    });

    if (!resp.ok) {
      const msg = await resp.text();
      throw new Error(msg || "HTTP " + resp.status);
    }

    const result = await resp.json();

    if (result.Success) {
      const applied = Array.isArray(result.Applied) ? result.Applied : [];
      showToast(
        "Import applied: " + (applied.length > 0 ? applied.join(", ") : "(none)") + ".",
        "success"
      );
      document.getElementById("import-modal")?.close();
      await loadSettings();
    } else {
      const warnings = Array.isArray(result.Warnings) ? result.Warnings : [];
      showToast("Import failed: " + (warnings[0] || "Unknown error."), "error");
    }
  } catch (err) {
    showToast("Import apply failed: " + err.message, "error");
  } finally {
    if (applyBtn) { applyBtn.disabled = false; applyBtn.textContent = "Apply Selected"; }
  }
}

function showImportError(message) {
  const errorBox = document.getElementById("import-error");
  if (!errorBox) return;
  errorBox.textContent = message;
  errorBox.hidden = false;
}

async function onReset() {
  const confirmed = window.confirm(
    "Reset ALL settings to defaults?\n\n"
    + "This clears your user-settings.json. Your API key and all custom configuration will be removed."
  );
  if (!confirmed) return;
  try {
    const resp = await fetch(API_BASE + "/reset", { method: "POST" });
    if (!resp.ok) throw new Error("HTTP " + resp.status);
    showToast("Settings reset to defaults.", "success");
    await loadSettings();
  } catch (err) {
    showToast("Reset failed: " + err.message, "error");
  }
}

// ── Per-section Save / Cancel ─────────────────────────────────────

function attachPerSectionHandlers() {
  document.querySelectorAll("[data-save]").forEach(btn => {
    btn.addEventListener("click", () => onSave(btn.dataset.save));
  });
  document.querySelectorAll("[data-cancel]").forEach(btn => {
    btn.addEventListener("click", () => onCancel(btn.dataset.cancel));
  });

  // Validate buttons
  document.getElementById("btn-validate-rumble")
    ?.addEventListener("click", onValidateRumble);
  document.getElementById("btn-validate-obs")
    ?.addEventListener("click", onValidateObs);

  // Track API key edits
  document.getElementById("rumbleApi-ApiKey")
    ?.addEventListener("input", () => { state.secretsDirty.apiKey = true; });
  document.getElementById("obs-Password")
    ?.addEventListener("input", () => { state.secretsDirty.obsPassword = true; });
}

async function onSave(sectionKey) {
  const patch = buildPatch(sectionKey);
  if (patch === null) {
    showToast("Nothing to save.", "info");
    return;
  }

  const saveBtn = document.querySelector("[data-save='" + sectionKey + "']");
  if (saveBtn) {
    saveBtn.disabled = true;
    saveBtn.textContent = "Saving...";
  }

  try {
    const resp = await fetch(API_BASE + "/", {
      method:  "PUT",
      headers: { "Content-Type": "application/json" },
      body:    JSON.stringify(patch),
    });
    if (!resp.ok) {
      const msg = await resp.text();
      throw new Error(msg || "HTTP " + resp.status);
    }
    showToast("Saved " + labelFor(sectionKey) + " settings.", "success");
    updateLastSaved();
    flashOkDot(sectionKey);
    await loadSettings();
  } catch (err) {
    showToast("Save failed: " + err.message, "error");
  } finally {
    if (saveBtn) {
      saveBtn.disabled = false;
      saveBtn.textContent = "Save";
    }
  }
}

function onCancel(sectionKey) {
  const loaded = state.loaded;
  switch (sectionKey) {
    case "rumbleApi":     populateRumbleApi(loaded.RumbleApi || {}); break;
    case "polling":       populatePolling(loaded.Polling || {}); break;
    case "obs":           populateObs(loaded.Obs || {}); break;
    case "watchdog":      populateWatchdog(loaded.Watchdog || {}); break;
    case "alerts":        populateAlerts(loaded.AlertRules || {}); break;
    case "session":       populateSession(loaded.Session || {}); break;
    case "overlay":       populateOverlay(loaded.Overlay || {}); break;
    case "schemaMonitor": populateSchemaMonitor(loaded.SchemaMonitor || {}); break;
    case "report":        populateReport(loaded.Report || {}); break;
    case "chatCommands":  populateChatCommands(loaded.ChatCommands || {}); break;
    case "chatGames":     populateChatGames(loaded.ChatGames || {}); break;
  }
  hideChip(sectionKey);
}

// ── Patch builders ────────────────────────────────────────────────

function buildPatch(sectionKey) {
  switch (sectionKey) {
    case "rumbleApi":     return buildRumbleApiPatch();
    case "polling":       return buildPollingPatch();
    case "obs":           return buildObsPatch();
    case "watchdog":      return buildWatchdogPatch();
    case "alerts":        return buildAlertsPatch();
    case "session":       return buildSessionPatch();
    case "overlay":       return buildOverlayPatch();
    case "schemaMonitor": return buildSchemaMonitorPatch();
    case "report":        return buildReportPatch();
    case "chatCommands":  return buildChatCommandsPatch();
    case "chatGames":     return buildChatGamesPatch();
    default:              return null;
  }
}

function buildChatCommandsPatch() {
  const section = {};
  const enabled = getVal("chatCommands-Enabled");
  const prefix  = getVal("chatCommands-Prefix");
  const glob    = getNum("chatCommands-GlobalCooldownMs");
  const perUser = getNum("chatCommands-PerUserCooldownMs");
  if (enabled !== undefined) section.Enabled = enabled;
  if (prefix  !== undefined) section.Prefix  = prefix;
  if (glob    !== undefined) section.GlobalCooldownMs  = glob;
  if (perUser !== undefined) section.PerUserCooldownMs = perUser;
  section.ModeratorBadges  = state.chatModeratorBadges;
  section.DisabledCommands = state.chatDisabledCommands;
  return { ChatCommands: section };
}

function buildChatGamesPatch() {
  const section = {};
  const enabled = getVal("chatGames-Enabled");
  const round   = getNum("chatGames-RoundSeconds");
  const points  = getNum("chatGames-PointsPerWin");
  const maxLb   = getNum("chatGames-MaxLeaderboardEntries");
  const trivia  = getVal("chatGames-TriviaQuestionsPath");
  const scramble = getVal("chatGames-ScrambleWordsPath");
  if (enabled  !== undefined) section.Enabled = enabled;
  if (round    !== undefined) section.RoundSeconds = round;
  if (points   !== undefined) section.PointsPerWin = points;
  if (maxLb    !== undefined) section.MaxLeaderboardEntries = maxLb;
  if (trivia   !== undefined) section.TriviaQuestionsPath = trivia;
  if (scramble !== undefined) section.ScrambleWordsPath = scramble;
  return Object.keys(section).length > 0 ? { ChatGames: section } : null;
}

// Strip a field whose value is entirely bullet characters (masked placeholder).
// Defence-in-depth: server also strips these, but we do it client-side too.
function isMaskedPlaceholder(value) {
  if (typeof value !== "string" || value.length === 0) return false;
  return [...value].every(c => c === "\u2022");
}

function getVal(id) {
  const el = document.getElementById(id);
  if (!el) return undefined;
  if (el.type === "checkbox") return el.checked;
  const v = el.value;
  return v === "" ? undefined : v;
}

function getNum(id) {
  const v = getVal(id);
  if (v === undefined) return undefined;
  const n = Number(v);
  return Number.isFinite(n) ? n : undefined;
}

function buildRumbleApiPatch() {
  const section = {};
  if (state.secretsDirty.apiKey) {
    const v = getVal("rumbleApi-ApiKey");
    if (v !== undefined && !isMaskedPlaceholder(v)) section.ApiKey = v;
  }
  const baseUrl = getVal("rumbleApi-BaseUrl");
  if (baseUrl !== undefined) section.BaseUrl = baseUrl;
  const timeout = getNum("rumbleApi-TimeoutSeconds");
  if (timeout !== undefined) section.TimeoutSeconds = timeout;
  const useSample = getVal("rumbleApi-UseSampleData");
  if (useSample !== undefined) section.UseSampleData = useSample;   // checkbox → bool
  const samplePath = getVal("rumbleApi-SampleDataPath");
  if (samplePath !== undefined) section.SampleDataPath = samplePath;
  return Object.keys(section).length > 0 ? { RumbleApi: section } : null;
}

function buildPollingPatch() {
  const section = {};
  const live    = getNum("polling-LiveIntervalSeconds");
  const offline = getNum("polling-OfflineIntervalSeconds");
  const sample  = getNum("polling-ViewerSampleEveryNthPoll");
  if (live    !== undefined) section.LiveIntervalSeconds      = live;
  if (offline !== undefined) section.OfflineIntervalSeconds   = offline;
  if (sample  !== undefined) section.ViewerSampleEveryNthPoll = sample;
  return Object.keys(section).length > 0 ? { Polling: section } : null;
}

function buildObsPatch() {
  const section = {};
  const enabled = getVal("obs-Enabled");
  const host    = getVal("obs-Host");
  const port    = getNum("obs-Port");
  if (enabled !== undefined) section.Enabled = enabled;
  if (host    !== undefined) section.Host    = host;
  if (port    !== undefined) section.Port    = port;
  if (state.secretsDirty.obsPassword) {
    const pw = getVal("obs-Password");
    if (pw !== undefined && !isMaskedPlaceholder(pw)) section.Password = pw;
  }
  return Object.keys(section).length > 0 ? { Obs: section } : null;
}

function buildWatchdogPatch() {
  const section = {};
  const interval  = getNum("watchdog-IntervalSeconds");
  const stale     = getNum("watchdog-StalePollThresholdSeconds");
  const threshold = getNum("watchdog-ConsecutiveFailureThreshold");
  if (interval  !== undefined) section.IntervalSeconds             = interval;
  if (stale     !== undefined) section.StalePollThresholdSeconds   = stale;
  if (threshold !== undefined) section.ConsecutiveFailureThreshold = threshold;
  return Object.keys(section).length > 0 ? { Watchdog: section } : null;
}

function buildAlertsPatch() {
  // Snapshot current in-memory rules. ObsActions are gathered from the DOM if a
  // rule is currently being edited (editor has focus).
  syncEditorToSelectedRule();
  return { AlertRules: { Rules: state.alerts.rules } };
}

function buildSessionPatch() {
  const section = {};
  const gap     = getNum("session-GapTimeoutMinutes");
  const chat    = getNum("session-MaxChatRetained");
  const errs    = getNum("session-MaxErrorLogEntries");
  const folMil  = getNum("session-MilestoneFollowerInterval");
  const subMil  = getNum("session-MilestoneSubscriberInterval");
  if (gap    !== undefined) section.GapTimeoutMinutes          = gap;
  if (chat   !== undefined) section.MaxChatRetained            = chat;
  if (errs   !== undefined) section.MaxErrorLogEntries         = errs;
  if (folMil !== undefined) section.MilestoneFollowerInterval  = folMil;
  if (subMil !== undefined) section.MilestoneSubscriberInterval = subMil;
  return Object.keys(section).length > 0 ? { Session: section } : null;
}

function buildOverlayPatch() {
  const section = {};
  const port = getNum("overlay-Port");
  if (port !== undefined) section.Port = port;
  section.AllowedOrigins = state.overlayOrigins;
  return { Overlay: section };
}

function buildSchemaMonitorPatch() {
  const section = {};
  const dir = getVal("schemaMonitor-SnapshotDirectory");
  if (dir !== undefined) section.SnapshotDirectory = dir;
  return Object.keys(section).length > 0 ? { SchemaMonitor: section } : null;
}

function buildReportPatch() {
  const section = {};
  const dir     = getVal("report-OutputDirectory");
  const format  = getVal("report-Format");
  const auto    = getVal("report-AutoSaveOnStreamEnd");
  if (dir    !== undefined) section.OutputDirectory    = dir;
  if (format !== undefined) section.Format             = format;
  if (auto   !== undefined) section.AutoSaveOnStreamEnd = auto;
  return Object.keys(section).length > 0 ? { Report: section } : null;
}

// ── Validation ────────────────────────────────────────────────────

async function onValidateRumble() {
  const btn = document.getElementById("btn-validate-rumble");
  showChipPending("rumbleApi", "Testing...");
  if (btn) { btn.disabled = true; btn.textContent = "Testing..."; }

  const body = { RumbleApi: {} };
  if (state.secretsDirty.apiKey) {
    const v = getVal("rumbleApi-ApiKey");
    if (v && !isMaskedPlaceholder(v)) body.RumbleApi.ApiKey = v;
  }

  try {
    const resp = await fetch(API_BASE + "/validate", {
      method:  "POST",
      headers: { "Content-Type": "application/json" },
      body:    JSON.stringify(body),
    });
    const data = await resp.json();
    showChip("rumbleApi", data.Ok === true, data.Message || "No message.");
  } catch (err) {
    showChip("rumbleApi", false, "Network error: " + err.message);
  } finally {
    if (btn) { btn.disabled = false; btn.textContent = "Test connection"; }
  }
}

async function onValidateObs() {
  const btn = document.getElementById("btn-validate-obs");
  showChipPending("obs", "Testing...");
  if (btn) { btn.disabled = true; btn.textContent = "Testing..."; }

  const host = getVal("obs-Host") || "";
  const port = getNum("obs-Port");
  const body = { Obs: { Host: host } };
  if (port !== undefined) body.Obs.Port = port;

  try {
    const resp = await fetch(API_BASE + "/validate/obs", {
      method:  "POST",
      headers: { "Content-Type": "application/json" },
      body:    JSON.stringify(body),
    });
    const data = await resp.json();
    showChip("obs", data.Ok === true, data.Message || "No message.");
  } catch (err) {
    showChip("obs", false, "Network error: " + err.message);
  } finally {
    if (btn) { btn.disabled = false; btn.textContent = "Test connection"; }
  }
}

// ── Chip helpers ──────────────────────────────────────────────────

function showChip(sectionKey, ok, message) {
  const chip = document.getElementById("chip-" + sectionKey);
  if (!chip) return;
  chip.hidden = false;
  chip.textContent = message;
  chip.className = "panel-result-chip " + (ok ? "is-ok" : "is-err");
}

function showChipPending(sectionKey, message) {
  const chip = document.getElementById("chip-" + sectionKey);
  if (!chip) return;
  chip.hidden = false;
  chip.textContent = message;
  chip.className = "panel-result-chip is-pending";
}

function hideChip(sectionKey) {
  const chip = document.getElementById("chip-" + sectionKey);
  if (!chip) return;
  chip.hidden = true;
  chip.textContent = "";
  chip.className = "panel-result-chip";
}

// ── Alerts master/detail ──────────────────────────────────────────

function attachAlertsHandlers() {
  document.getElementById("btn-alerts-add")
    ?.addEventListener("click", onAlertsAddRule);
  document.getElementById("btn-alerts-delete")
    ?.addEventListener("click", onAlertsDeleteRule);

  // Editor field change handlers (update in-memory rule immediately)
  document.getElementById("alert-EventType")
    ?.addEventListener("change", onAlertEditorChange);
  document.getElementById("alert-Enabled")
    ?.addEventListener("change", onAlertEditorChange);
  document.getElementById("alert-OverlayDurationMs")
    ?.addEventListener("input", onAlertEditorChange);
  document.getElementById("alert-CooldownMs")
    ?.addEventListener("input", onAlertEditorChange);
  document.getElementById("alert-Priority")
    ?.addEventListener("input", onAlertEditorChange);
  document.getElementById("alert-MinAmountCents")
    ?.addEventListener("input", onAlertEditorChange);

  document.getElementById("btn-obs-action-add")
    ?.addEventListener("click", onObsActionAdd);
}

function onAlertsAddRule() {
  const newRule = {
    EventType:        "FollowerAdded",
    Enabled:          true,
    OverlayDurationMs: 5000,
    CooldownMs:       0,
    Priority:         50,
    ObsActions:       [],
    MinAmountCents:   null,
  };
  state.alerts.rules.push(newRule);
  renderAlertsList();
  selectAlertRule(state.alerts.rules.length - 1);
}

function onAlertsDeleteRule() {
  const idx = state.alerts.selectedIndex;
  if (idx === null) return;
  state.alerts.rules.splice(idx, 1);
  state.alerts.selectedIndex = null;
  renderAlertsList();
  showAlertsEmptyState();
}

function onAlertEditorChange() {
  syncEditorToSelectedRule();
  renderAlertsList(); // refresh list item label
}

function syncEditorToSelectedRule() {
  const idx = state.alerts.selectedIndex;
  if (idx === null) return;
  const rule = state.alerts.rules[idx];
  if (!rule) return;

  const et = document.getElementById("alert-EventType");
  if (et) rule.EventType = et.value;

  const enabled = document.getElementById("alert-Enabled");
  if (enabled) rule.Enabled = enabled.checked;

  const dur = document.getElementById("alert-OverlayDurationMs");
  if (dur) rule.OverlayDurationMs = parseInt(dur.value, 10) || 0;

  const cd = document.getElementById("alert-CooldownMs");
  if (cd) rule.CooldownMs = parseInt(cd.value, 10) || 0;

  const pri = document.getElementById("alert-Priority");
  if (pri) rule.Priority = parseInt(pri.value, 10) || 50;

  if (rule.EventType === "RantReceived") {
    const mac = document.getElementById("alert-MinAmountCents");
    rule.MinAmountCents = mac && mac.value !== "" ? parseInt(mac.value, 10) : null;
  } else {
    rule.MinAmountCents = null;
  }

  // Gather OBS actions from the DOM list
  rule.ObsActions = [];
  document.querySelectorAll(".obs-action-row input[type='text']").forEach(input => {
    const v = input.value.trim();
    if (v) rule.ObsActions.push(v);
  });

  // Show/hide MinAmountCents row
  const minRow = document.getElementById("alert-row-MinAmountCents");
  if (minRow) minRow.hidden = rule.EventType !== "RantReceived";
}

function renderAlertsList() {
  const list = document.getElementById("alerts-list");
  if (!list) return;
  list.innerHTML = "";

  state.alerts.rules.forEach((rule, idx) => {
    const li = document.createElement("li");
    li.className = "alerts-list__item" + (idx === state.alerts.selectedIndex ? " is-selected" : "");
    li.setAttribute("role", "listitem");

    const eventSpan = document.createElement("span");
    eventSpan.className = "alerts-list__item__event";
    eventSpan.textContent = escapeHtml(rule.EventType || "(no type)");

    const enabledSpan = document.createElement("span");
    enabledSpan.className = "alerts-list__item__enabled";
    enabledSpan.textContent = rule.Enabled ? "on" : "off";

    li.appendChild(eventSpan);
    li.appendChild(enabledSpan);

    li.addEventListener("click", () => selectAlertRule(idx));
    list.appendChild(li);
  });
}

function selectAlertRule(idx) {
  state.alerts.selectedIndex = idx;
  renderAlertsList();

  const rule = state.alerts.rules[idx];
  if (!rule) {
    showAlertsEmptyState();
    return;
  }

  // Show editor, hide empty state
  const emptyState = document.getElementById("alerts-empty-state");
  const editor     = document.getElementById("alerts-editor");
  if (emptyState) emptyState.hidden = true;
  if (editor)     editor.hidden = false;

  // Populate editor fields
  const et = document.getElementById("alert-EventType");
  if (et) et.value = rule.EventType || "FollowerAdded";

  const enabled = document.getElementById("alert-Enabled");
  if (enabled) enabled.checked = rule.Enabled !== false;

  const dur = document.getElementById("alert-OverlayDurationMs");
  if (dur) dur.value = rule.OverlayDurationMs ?? 5000;

  const cd = document.getElementById("alert-CooldownMs");
  if (cd) cd.value = rule.CooldownMs ?? 0;

  const pri = document.getElementById("alert-Priority");
  if (pri) pri.value = rule.Priority ?? 50;

  const minRow = document.getElementById("alert-row-MinAmountCents");
  const mac    = document.getElementById("alert-MinAmountCents");
  const isRant = rule.EventType === "RantReceived";
  if (minRow) minRow.hidden = !isRant;
  if (mac)    mac.value = rule.MinAmountCents !== null && rule.MinAmountCents !== undefined
                            ? rule.MinAmountCents
                            : "";

  renderObsActionsList(rule.ObsActions || []);
}

function showAlertsEmptyState() {
  const emptyState = document.getElementById("alerts-empty-state");
  const editor     = document.getElementById("alerts-editor");
  if (emptyState) { emptyState.hidden = false; emptyState.style.display = ""; }
  if (editor)     editor.hidden = true;
}

function renderObsActionsList(actions) {
  const list = document.getElementById("obs-actions-list");
  if (!list) return;
  list.innerHTML = "";

  actions.forEach((action, actionIdx) => {
    list.appendChild(createObsActionRow(action, actionIdx));
  });
}

function createObsActionRow(value, idx) {
  const li = document.createElement("li");
  li.className = "obs-action-row";

  const input = document.createElement("input");
  input.type        = "text";
  input.value       = value || "";
  input.placeholder = "SwitchScene:BRB";
  input.setAttribute("aria-label", "OBS action " + (idx + 1));
  input.addEventListener("input", onAlertEditorChange);

  const removeBtn = document.createElement("button");
  removeBtn.type      = "button";
  removeBtn.className = "obs-action-row__remove";
  removeBtn.textContent = "Remove";
  removeBtn.setAttribute("aria-label", "Remove OBS action");
  removeBtn.addEventListener("click", () => {
    syncEditorToSelectedRule();
    const rule = state.alerts.rules[state.alerts.selectedIndex];
    if (!rule) return;
    rule.ObsActions.splice(idx, 1);
    renderObsActionsList(rule.ObsActions);
  });

  li.appendChild(input);
  li.appendChild(removeBtn);
  return li;
}

function onObsActionAdd() {
  syncEditorToSelectedRule();
  const rule = state.alerts.rules[state.alerts.selectedIndex];
  if (!rule) return;
  rule.ObsActions = rule.ObsActions || [];
  rule.ObsActions.push("");
  renderObsActionsList(rule.ObsActions);
}

// ── Overlay chip-list ─────────────────────────────────────────────

function attachOverlayChipHandlers() {
  document.getElementById("btn-overlay-origin-add")
    ?.addEventListener("click", onOriginAdd);

  document.getElementById("overlay-AllowedOrigins-input")
    ?.addEventListener("keydown", (e) => {
      if (e.key === "Enter") {
        e.preventDefault();
        onOriginAdd();
      }
    });
}

function onOriginAdd() {
  const input = document.getElementById("overlay-AllowedOrigins-input");
  if (!input) return;
  const value = input.value.trim();
  if (!value) return;
  if (!state.overlayOrigins.includes(value)) {
    state.overlayOrigins.push(value);
    renderOriginChips();
  }
  input.value = "";
}

function renderOriginChips() {
  const container = document.getElementById("chip-list-AllowedOrigins");
  if (!container) return;
  container.innerHTML = "";

  state.overlayOrigins.forEach((origin, idx) => {
    const chip = document.createElement("div");
    chip.className = "chip";
    chip.setAttribute("role", "listitem");

    const text = document.createElement("span");
    text.textContent = escapeHtml(origin);

    const removeBtn = document.createElement("button");
    removeBtn.type       = "button";
    removeBtn.className  = "chip__remove";
    removeBtn.textContent = "\u00D7";
    removeBtn.setAttribute("aria-label", "Remove " + escapeHtml(origin));
    removeBtn.addEventListener("click", () => {
      state.overlayOrigins.splice(idx, 1);
      renderOriginChips();
    });

    chip.appendChild(text);
    chip.appendChild(removeBtn);
    container.appendChild(chip);
  });
}

// ── Chat Commands chip-lists (ModeratorBadges / DisabledCommands) ──

function chatChipStateArray(kind) {
  return kind === "ModeratorBadges" ? state.chatModeratorBadges : state.chatDisabledCommands;
}

function attachChatChipHandlers() {
  ["ModeratorBadges", "DisabledCommands"].forEach((kind) => {
    const addBtn = document.getElementById("btn-chatCommands-" + kind + "-add");
    const input  = document.getElementById("chatCommands-" + kind + "-input");
    const add = () => {
      if (!input) return;
      const value = input.value.trim();
      if (value && !chatChipStateArray(kind).includes(value)) {
        chatChipStateArray(kind).push(value);
        renderChatChips(kind, chatChipStateArray(kind));
      }
      input.value = "";
    };
    addBtn?.addEventListener("click", add);
    input?.addEventListener("keydown", (e) => { if (e.key === "Enter") { e.preventDefault(); add(); } });
  });
}

function renderChatChips(kind, values) {
  const container = document.getElementById("chip-list-" + kind);
  if (!container) return;
  container.innerHTML = "";
  values.forEach((value, idx) => {
    const chip = document.createElement("div");
    chip.className = "chip";
    chip.setAttribute("role", "listitem");

    const text = document.createElement("span");
    text.textContent = value;

    const removeBtn = document.createElement("button");
    removeBtn.type = "button";
    removeBtn.className = "chip__remove";
    removeBtn.textContent = "×";
    removeBtn.setAttribute("aria-label", "Remove " + value);
    removeBtn.addEventListener("click", () => {
      values.splice(idx, 1);
      renderChatChips(kind, values);
    });

    chip.appendChild(text);
    chip.appendChild(removeBtn);
    container.appendChild(chip);
  });
}

// ── Secret field show/hide toggles ───────────────────────────────

function attachSecretToggleHandlers() {
  attachToggle("toggle-rumbleApi-ApiKey", "rumbleApi-ApiKey", "API key");
  attachToggle("toggle-obs-Password",     "obs-Password",     "OBS password");
}

function attachToggle(toggleId, inputId, label) {
  const btn   = document.getElementById(toggleId);
  const input = document.getElementById(inputId);
  if (!btn || !input) return;

  btn.addEventListener("click", () => {
    const isPassword = input.type === "password";
    input.type = isPassword ? "text" : "password";
    btn.textContent = isPassword ? "Hide" : "Show";
    btn.setAttribute("aria-label", isPassword ? "Hide " + label : "Show " + label);
  });
}

// ── Last-saved timestamp ──────────────────────────────────────────

function updateLastSaved() {
  const el = document.getElementById("last-saved-time");
  if (!el) return;
  el.textContent = new Date().toLocaleTimeString();
}

// ── Utility ───────────────────────────────────────────────────────

function resetAllDirtyFlags() {
  ALL_SECTIONS.forEach(k => { state.dirty[k] = false; });
  state.secretsDirty.apiKey      = false;
  state.secretsDirty.obsPassword = false;
}

function labelFor(sectionKey) {
  const labels = {
    rumbleApi:     "Rumble API",
    polling:       "Polling",
    obs:           "OBS",
    watchdog:      "Watchdog",
    alerts:        "Alerts",
    session:       "Session",
    overlay:       "Overlay",
    schemaMonitor: "Schema Monitor",
    report:        "Report",
  };
  return labels[sectionKey] || sectionKey;
}

function showToast(message, kind = "info") {
  const toast = document.getElementById("toast");
  if (!toast) return;
  toast.textContent = message;
  toast.className = "toast toast--" + (
    kind === "success" ? "success" : kind === "error" ? "error" : "info"
  );
  toast.hidden = false;
  clearTimeout(showToast._timer);
  showToast._timer = setTimeout(() => { toast.hidden = true; }, 3500);
}

function escapeHtml(str) {
  return String(str)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#39;");
}
