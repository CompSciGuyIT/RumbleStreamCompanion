# ECOSYSTEM CONTRACTS — v1.0

**Scope:** every project in the TastySnak / Hermes ecosystem.
**Authored by:** Fable 5 (Chief Architect) — 2026-07-07, from a verified audit of the four
on-disk specs (HermesSentinel, CollabStudio, PitCrew, Caissa) and the **actual v0.4
RumbleStreamCompanion codebase** (not its README, which overstates the surface).

> **PRECEDENCE RULE:** where any project's MASTER-BUILD-SPEC conflicts with this document,
> **this document wins.** Opus must read this file before opening any project spec.
> (This avoids patching seven specs and letting copies drift.)

---

## 1. Fleet map — what runs where

| Machine | Runs |
|---|---|
| **N100 (WSL2)** | Hermes agent + webui, freellmapi proxy (:3001), Ollama, HermesSentinel `sentineld`, CaissaMcpServer, ThumbnailMcpServer, PresentationMcpServer, VideoStudioMcpServer |
| **Workstation (Windows 11)** | OBS (+obs-websocket :4455), RumbleStreamCompanion, PitCrew, CollabStudio, `sentinel-probe` |
| Network fabric | Tailscale tailnet between the two. `/mnt/workstation` CIFS mount on the N100. |

**Canonical spec locations (on the N100):** greenfield projects at
`~/Projects/<Project>/MASTER-BUILD-SPEC.md`; Hermes-fleet MCP servers at their repo root
under `~/.hermes/mcp-servers/<Project>/MASTER-BUILD-SPEC.md` (Thumbnail, Presentation,
VideoStudio live there). Any copy elsewhere (e.g.
`/mnt/workstation/Projects/CollabStudioMcpServer/`) is a deploy artifact — never edit it.

## 2. Port & endpoint registry (AUTHORITATIVE — specs may not self-assign)

| Port | Service | Machine | Status |
|---|---|---|---|
| 3001 | freellmapi model proxy | N100 | existing |
| 11434 | Ollama | N100 | existing (default) |
| 4455 | obs-websocket 5.x | Workstation | existing (OBS default) |
| **19850** | RumbleStreamCompanion Kestrel | Workstation | **existing — verified in code** |
| **19860** | CollabStudio Kestrel | Workstation | assigned here (spec left it open) |
| **19870** | PitCrew dashboard | Workstation | assigned here (spec left it open) |
| **7710** | Sentinel ingest HTTP | N100 | assigned in Sentinel spec §2.6 |
| **7720** | Caissa Kestrel (MCP HTTP + /events + /overlay + /board) | N100 | assigned here (spec left it open) |
| 7860 | SD WebUI Forge (FLUX) | Windows side, reachable from WSL | existing — shared by Thumbnail + VideoStudio, see §9 |
| 7730–7750 | reserved for Presentation / VideoStudio / Thumbnail | N100 | unused — all three are stdio-only by spec; claim only if one ever grows an HTTP surface |

Convention going forward: N100 services take `77x0`, workstation services take `198x0`.
Every port lives in the service's config file with these values as defaults.

## 3. Naming conventions

- **MCP tools:** every tool name is prefixed `<project>_` — `caissa_*` (already compliant),
  `pitcrew_scan_machine`, `collab_session_create`, `collab_tts_speak`, etc. PitCrew's and
  CollabStudio's bare names (`generate_plan`, `tts_speak`, `session_status`) are hereby
  amended; multi-server MCP clients (Hermes, Claude) will otherwise collide.
  **Grandfather clause:** the three already-specced Hermes-fleet servers (Thumbnail,
  Presentation, VideoStudio) keep their bare snake_case names — Thumbnail's spec pins the
  existing six for client compatibility, and rewriting two finished specs isn't worth the
  churn. Exception that IS amended: exact duplicates are forbidden, so **VideoStudio tool
  20 `generate_thumbnail` is renamed `generate_video_thumbnail`** (Thumbnail owns the
  original name). All *future* servers and *new* tools use the prefix rule.
- **MCP resource schemes:** project-unique — `caissa://` (fine), CollabStudio's `session://`
  is amended to `collab://` (`collab://captions/live`, `collab://session/current`).
- **OBS scene/source names created by our software:** prefixed with the project short name —
  `Collab.Main`, `Collab.ViewerCaptions` (amends CollabStudio's generic `Collab` scene /
  `ViewerCaptions` source). No project may rename or delete a scene it did not create.
- **Env vars:** `<PROJECT>__*` double-underscore .NET convention (`PITCREW__*`,
  `COLLABSTUDIO__*`, `CAISSA__*`, `SENTINEL__*`).
- **Config/data dirs:** Windows `%APPDATA%\<Project>\`; Linux `~/.local/share/<project>/`
  (Caissa compliant) or `~/.hermes/sentinel/` (Sentinel, grandfathered as a Hermes organ).

## 4. Event interchange — EcosystemEvent v1

The Sentinel journal schema (Sentinel spec §2.2) is the **canonical cross-process event
format**: `{id ULID, ts ISO8601, source, kind dotted.lowercase, severity, dedupe_key,
payload ≤4KB, mode}`.

Rules:
1. Internal buses stay as-designed (RSC's in-process `Channel`, Caissa's domain events).
   The contract governs **cross-process seams only**.
2. Anything that wants ecosystem visibility POSTs an EcosystemEvent to Sentinel ingest
   (`http://n100:7710/ingest`, bearer token) or shells `sentinel emit`.
3. **The Caissa↔RSC contract (Caissa spec §11) is grandfathered unchanged** — it is
  well-specified (`{v, type, ts, sessionId, payload}` over `ws://n100:7720/events`).
  Sentinel, if it wants Caissa events, subscribes to `/events` like any consumer and
  adapts (`source: "caissa", kind: "caissa.<type>"`).
4. Reserved `kind` namespaces: `obs.*`, `rsc.*`, `gitlab.*`, `presence.*`, `heartbeat.*`,
   `fswatch.*`, `sentinel.*`, `caissa.*`, `collab.*`, `pitcrew.*`, `thumb.*`, `pres.*`, `video.*`.

## 5. Health convention

Every long-running HTTP service exposes `GET /health` → `200 {"status":"healthy","uptime":…}`
(RSC already does; Caissa, CollabStudio, PitCrew dashboard are amended to add it).
Sentinel's heartbeat monitor is the consumer. stdio-only MCP servers are exempt (process
liveness is the health check).

## 6. Secrets convention

- **Windows services:** DPAPI (`ProtectedData`) ciphertext in config; env-var override for dev.
  (PitCrew open question Q2 is hereby resolved: DPAPI, not prompt-per-session.)
- **Linux/N100 services:** chmod-600 YAML/env files, `${VAR}` expansion (Hermes pattern).
- **No plaintext secrets on disk, ever.** RSC v0.4 currently stores its Rumble API key and
  OBS password in plaintext `user-settings.json` — remediation is in the RSC Integration
  Pack (§8 below).

## 7. Cross-machine transport rules

1. **stdio MCP works same-machine only** (parent spawns child). Any MCP server that must be
   reachable cross-machine ships Streamable HTTP (Caissa pattern) — bound loopback +
   tailnet, bearer/token auth.
2. Cross-machine HTTP/WS goes over the tailnet with a shared-secret token. Nothing binds
   `0.0.0.0` without auth.
3. Where a spec says "RSC (or any MCP client) drives X": until RSC gains an MCP client
   (its V2 roadmap — **not** part of the current build), the acceptance gate is satisfied
   by **Hermes or Claude Code as the MCP client**. This amends PitCrew §10.4 expectations
   and CollabStudio Gate 4 (its own §1.5 already permits "any MCP client").

## 8. RSC v0.5 Integration Pack (NEW mini-spec — the keystone build)

The audit found RSC v0.4 has **no inbound trigger API, no outbound events, no MCP, no TTS,
localhost-only binding**. Three sibling specs assume otherwise. Rather than three projects
each inventing a workaround, RSC gets one small upgrade (est. 2–4 Opus sessions):

1. **Outbound event forwarder.** New optional `EventForwarder` hosted service: subscribes to
   the existing in-process `Channel<StreamEvent>` fan-out (alongside AlertEngine) and POSTs
   EcosystemEvents to Sentinel ingest (`rsc.stream.started`, `rsc.stream.ended`,
   `rsc.follower.added`, `rsc.rant`, `rsc.chat.rate` sampled, `rsc.golive.intent` — see 4).
   Fire-and-forget with a bounded retry queue; RSC must never block on Sentinel.
2. **Inbound external-overlay API.** `POST /api/external/overlay` (bearer token): accepts
   `{template, payload, durationMs}` and broadcasts it over the existing `/ws` using the
   existing envelope, plus a generic `external.html` overlay page that renders templated
   cards. This is the endpoint Sentinel's `obs_overlay` sink and the Stream Director
   preflight checklist call.
3. **Tailnet binding option.** Config flag to bind Kestrel on the tailscale interface with
   mandatory bearer auth on `/api/external/*` and `?token=` on `/ws` for non-loopback —
   without it, nothing on the N100 can reach RSC at all.
4. **Go-live intent signal.** A dashboard button (and hotkey) that emits `rsc.golive.intent`
   *before* streaming starts — this is what triggers Sentinel's preflight. (Stream *start*
   detection already exists via polling diff.)
5. **Secrets remediation.** Move Rumble API key + OBS password to DPAPI per §6.
6. **Explicitly deferred:** MCP client/server in RSC, TTS in RSC.

## 9. OBS & GPU coexistence rules

**SD WebUI Forge (:7860) — single GPU, two consumers.** Thumbnail and VideoStudio both
drive Forge, and Thumbnail's `/sdapi/v1/options` checkpoint switching can swap the model
out from under a VideoStudio batch (and vice versa). Rules:
1. **Single-flight:** only one server runs a Forge batch at a time. v1 enforcement is at
   the orchestration layer — Hermes must not invoke Thumbnail and VideoStudio image jobs
   concurrently (add this to both servers' tool descriptions so the model knows).
2. **No checkpoint assumptions:** every batch sets its required checkpoint explicitly at
   batch start; never assume the previously-loaded model is still loaded.
3. **Tolerate contention:** both servers already retry/timeout — treat a busy Forge as a
   retryable condition, never a fatal error.



Multiple obs-websocket clients are fine (OBS supports concurrent sessions), but:
- Writers stay in their lane: PitCrew writes **settings/encoder** config (guided-apply only),
  CollabStudio manages **only `Collab.*` scenes/sources**, RSC fires **only its configured
  alert actions**. No project touches another's scenes.
- **No OBS writes while a stream is live** except by the project that owns the live surface
  (RSC alert actions, CollabStudio during a collab session). PitCrew guided-apply refuses
  when streaming/recording is active (checked via obs-websocket).
- Overlay browser sources point at owning services directly: RSC pages at
  `localhost:19850/overlay/*.html` (note: **`.html` required** — extensionless URLs in
  RSC's README don't exist), Caissa at `http://n100-tailnet:7720/overlay`.

## 10. Contradictions found in the audit — resolutions

| # | Contradiction | Resolution |
|---|---|---|
| 1 | No spec assigned concrete ports; RSC de-facto owns 19850 | Registry in §2 |
| 2 | MCP tool naming: `caissa_*` vs bare verbs | All prefixed, §3 |
| 3 | PitCrew/CollabStudio gates assume RSC is an MCP client; RSC has none | §7.3 — Hermes/Claude as client; RSC MCP deferred |
| 4 | Sentinel `obs_overlay` sink + Stream Director assume an RSC inbound API; none exists | Integration Pack §8.2 |
| 5 | Sentinel expects RSC webhooks (`rsc.golive.intent`); RSC emits nothing | Integration Pack §8.1/§8.4 |
| 6 | RSC localhost-only; N100 consumers can't reach it | Integration Pack §8.3 |
| 7 | Secrets: DPAPI mandated in new specs, plaintext in shipped RSC | §6 + Integration Pack §8.5 |
| 8 | Event envelopes differ (Sentinel vs Caissa §11 vs RSC `/ws`) | §4 — Sentinel schema canonical at seams; Caissa §11 grandfathered |
| 9 | CollabStudio `session://` scheme and `Collab` OBS names too generic | §3 |
| 10 | Two copies of CollabStudio spec (N100 + workstation) | §1 — N100 canonical |
| 11 | CollabStudio assumes RSC spawns it over stdio cross-machine | Impossible; §7.1+§7.3 — same-machine client or HTTP later |
| 12 | `generate_thumbnail` defined by BOTH Thumbnail and VideoStudio | §3 — VideoStudio's renamed `generate_video_thumbnail` |
| 13 | Thumbnail + VideoStudio share Forge :7860 uncoordinated; checkpoint thrash | §9 GPU rules — single-flight + explicit checkpoint per batch |
| 14 | Spec locations split across `~/Projects` and `~/.hermes/mcp-servers` | §1 — both canonical, per-project table in BUILD-ORDER §0 |

## 11. Amendment procedure

This file is versioned in place (bump the header version, append to a CHANGELOG section
below). A project spec change that touches a seam (port, event kind, tool name, OBS asset)
must be reflected here in the same session — this file is the single source of truth for
everything between processes.
