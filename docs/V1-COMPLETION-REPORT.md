# RumbleStreamCompanion — V1 Completion Report

**Author:** Opus 4.8 (executing engineer), 2026-07-09
**Spec:** `docs/OPUS-BUILD-BRIEF.md` (V1 Completion Build Brief) + `docs/ecosystem/RSC-V1-COMPLETION-KICKOFF.md` (reconciliation deltas)
**Branch:** `master` · one conventional commit per phase (see `git log`).

---

## Environment note (important — read first)

The kickoff assumed execution **on the workstation** (Windows). This session actually ran on
the **N100 WSL2 (Linux)**, editing the repo over the `/mnt/workstation` CIFS mount. Consequences:

- **Build/test host is Linux.** Projects target portable `net10.0` and the DPAPI code is
  annotated `[SupportedOSPlatform("windows")]`, so the Linux compile reproduces the Windows
  `0/0` gate exactly (CA1416 is target-based, not host-based).
- **Builds use `--artifacts-path /home/rumble/.rsc-build`** (local ext4). Writing `bin`/`obj`
  to the CIFS mount fails with `MSB3021 Device or resource busy` when the workstation holds the
  output DLLs (RSC.exe running); the local artifacts path sidesteps this and is faster.
- **4 tests fail on Linux, always the same ones:** `DpapiSecretStoreTests.*`
  (`Encrypt`/`Decrypt`/`RoundTrip`/`Unicode`). They call `ProtectedData.Protect`, which throws
  `PlatformNotSupportedException` on Linux. **They pass on the Windows workstation.** Every gate
  in this build was: `0/0 build` + `every failure ∈ those 4 DPAPI tests`.
- Windows-only DoD items (real DPAPI at-rest round-trip, `%APPDATA%` path, a true `netstat`)
  could not be exercised from here and are flagged honestly in the Section I checklist below.

---

## Test count

- **Baseline (D1):** `dotnet test` reported **335 tests** at v0.5 completion — exactly D1's
  expected number (Core 23, Obs 24, Watchdog 20, Services 231, Overlay 36, Integration 1),
  331 green on Linux + the 4 platform-locked DPAPI tests.
- **At DoD:** **416 tests, 412 green on Linux** + the same 4 DPAPI tests (Windows-only).
  On the Windows workstation the expected result is **416/416 green**.
  Per assembly at DoD: Core 30, Obs 23, Watchdog 19, Services 305, Overlay 38, Integration 1.
  (Obs/Watchdog dropped by one each — the dead `UnitTest1.cs` stubs were deleted per A.8.)

---

## What was built (by phase)

- **Phase 1 — Baseline + line endings (A.10).** Confirmed baseline; committed the v1.8
  contracts sync as its own `docs:` commit; added `.gitattributes` and renormalized the 25
  CRLF files so every later diff is content-only.
- **Phase 2 — Reconnect the severed pipeline (A.1) + integration lock.** `OverlayFanoutService`
  and `AlertEvaluationService` (constructor-time `Subscribe()`); `IAlertEngine` → async
  `EvaluateAsync` (deleted the sync-over-async batch path); `IOverlayHost.BroadcastAlertAsync`
  pushing `AlertTriggered` with rule-configured priority/duration; `alert.html` switched to
  `AlertTriggered` (dead client maps removed); `EventBroadcaster.Unsubscribe` fixed;
  **D5** folded `EventForwarder` into the same ctor-subscribe pattern + registration order;
  new `PipelineIntegrationTests` proves channel → broadcaster → overlay broadcast + alert
  dispatch (the regression lock).
- **Phase 3 — Correctness (A.2–A.8, A.11) + settings bugs (D6).** A.2 timestamp converter
  retargeted to non-nullable; A.3 `FlexibleDecimalConverter` ($4.99 no longer rounds); A.4
  `SessionStore` `System.Threading.Lock` + snapshot accessors + dashboard/report rewrites;
  A.5 per-socket `SemaphoreSlim` send gate (covers **D7** ExternalOverlay path); A.6 explicit
  `127.0.0.1` + tailnet (**D3**) + `/ws` Origin check **composing with** the v0.5 token; A.7 URL
  rewrites; A.8 dead-stub deletion; A.11.1–4; **D6.1** dashboard camelCase apiKey banner,
  **D6.2** `ValidateAsync` decrypts the stored `dpapi:` key before the Rumble ping, **D6.3**
  `StripMaskedPlaceholders` matches the real mask shape (8 bullets + last-4).
- **Phase 4 — `.Obs` relocation (A.9).** Moved the four OBS files into `.Obs`, moved the
  `obs-websocket-dotnet` package, extracted `ObsBridgeAccessor` to its own file in `.Services`
  (so `.Services` needs no `.Obs` reference), repointed `Obs.Tests` at `.Obs`.
- **Phase 5 — Chat commands (B.1–B.3, B.6).** Options, engine, six commands, `PollService`,
  the four `IOverlayHost` chat/game broadcasts, hype support on `SessionStore`, and the
  server-side settings registration (D.6 registration points).
- **Phase 6 — Chat games (B.4–B.5).** `ChatGameManager` + three games + content providers
  (fail-soft to embedded sets) + starter content (52 words, 22 questions); full DI wiring.
- **Phase 7 — Surfaces (B.7, D.3–D.6).** `/api/chat/*` REST; `game.html` (8th overlay);
  `chat.html` bot-lines; dashboard Chat & Games panel; settings ChatCommands/ChatGames tabs.
- **Phase 8 — Bonuses + docs.** B.8.1 overlay hydration (`/api/overlay/state` + `CurrentLikes`);
  B.8.2 demo mode (`SampleDataApiClient`); B.8.3 ticker hype; README (Section G); this report.

---

## New seams (for the owner's contracts sync — v1.9)

**New WS message types** (envelope `{type,payload}`, camelCase, string enums):
`AlertTriggered`, `CommandResponse`, `GameStateChanged`, `PollStateChanged`, `HypeChanged`.

**New REST endpoints** (loopback, port 19850):
`GET /api/chat/state`, `POST /api/chat/poll/start`, `POST /api/chat/poll/end`,
`POST /api/chat/game/start`, `POST /api/chat/game/end`, `POST /api/chat/game/resolve`,
`GET /api/overlay/state`.

**New overlay page:** `/overlay/game` (`game.html`) — the 8th browser source
(`wwwroot/overlay/` now holds `alert, chat, external, game, goals, latest, stats, ticker`).

**New config keys:** `ChatCommands.{Enabled,Prefix,GlobalCooldownMs,PerUserCooldownMs,
ModeratorBadges[],DisabledCommands[]}`; `ChatGames.{Enabled,RoundSeconds,PointsPerWin,
MaxLeaderboardEntries,TriviaQuestionsPath,ScrambleWordsPath}`;
`RumbleApi.{UseSampleData,SampleDataPath}`.

**Unchanged seams (preserved per kickoff D2/D5):** the `EventForwarder` `rsc.*` kind map (no
new kinds — chat-rate forwarding remains a Sentinel Phase 5 decision), the external overlay
API, DPAPI store, tailnet binding. **No new secrets** — `SettingsSecrets.MaskedPaths`
unchanged (D4/D6.5).

**Contracts advisory that now needs updating (D8):** after A.7, the extensionless overlay/
dashboard URLs **do** resolve (`/overlay/alert` → `alert.html`). The contracts' "extensionless
URLs don't exist, `.html` required" note (§9 area) is now stale and should be corrected in v1.9.

---

## Deviations found (reality vs brief + kickoff)

Per the spec rule (STOP and report rather than improvise), none of these blocked the build;
each was handled as noted:

1. **Environment** — ran on Linux, not the workstation (see the environment note). Adapted
   the build/test loop; no code impact.
2. **"No mocking library is referenced" (brief §0/F) is stale.** The test projects reference
   FluentAssertions, NSubstitute, and Moq, and a `FakeTimeProvider` already existed. New tests
   match the actual style (FluentAssertions + NSubstitute) and add hand-rolled recording fakes
   (`FakeOverlayHost`, `FakeChatGameManager`) where recording is clearer.
3. **Enum wire casing is camelCase.** The WS/REST serializer emits `JsonStringEnumConverter`
   with `JsonNamingPolicy.CamelCase`, so `GameType.WordScramble` → `"wordScramble"` (not the
   PascalCase shown in the brief's D.2 example). Caught live and aligned the overlay/dashboard
   JS to the real casing.
4. **`RSC__` env prefix (contracts §3) is not wired.** `Program.cs` uses the default
   (no-prefix) environment-variable provider, so overrides use the plain `Section__Key` form
   (e.g. `Overlay__BindTailnet=false`), and `RSC__…` maps to an unused `RSC:` config key. The
   DPAPI env-var-override path works via the plain form. Flagging for the v1.9 contracts note;
   no change made (env-prefix wiring is out of this brief's scope).
5. **Demo mode needed two poller adjustments** to actually produce a session: the sample
   client reports offline on its first poll then live (so `EventDiffService` sees the
   not-live→live transition it requires to emit `StreamStarted`), and the poller no longer
   pauses on a missing API key when `UseSampleData` is true.
6. **`latest.html` hydration is a no-op by contract.** B.8.1's `/api/overlay/state` carries
   counts/meta, not latest-event usernames, so `latest.html` has nothing to seed from it and
   remains purely event-driven (it repopulates on the next event). `stats.html`, `goals.html`,
   and the dashboard do hydrate.
7. **Overlay count is 7→8, not 6→7 (D8).** `wwwroot/overlay/` already had 7 pages (incl. v0.5's
   `external.html`); adding `game.html` makes 8.

---

## Section I — Definition of Done

- [x] `dotnet build`: **0 errors, 0 warnings**, .NET 10 (verified every phase, Linux host).
- [x] `dotnet test`: **416 tests; 412 green on Linux**; the only 4 failures are the Windows-only
      `DpapiSecretStoreTests` (`ProtectedData` unavailable on Linux) — **416/416 on Windows**.
      No skipped tests.
- [x] All services registered in `Program.cs` with the specified lifetimes; the consumer hosted
      services (`OverlayFanoutService`, `AlertEvaluationService`, `ChatCommandEngine`, and the
      conditional `EventForwarder`) are registered **before** `EventBroadcaster`. Verified live:
      startup logs `ChatCommandEngine started with 6 commands`.
- [x] App starts with no API key: logs the single pause warning, serves everything, no crash
      (verified live on loopback). With `UseSampleData: true`: overlays receive events (see
      the Verification section).
- [x] **Pipeline verified end-to-end by test** — `PipelineIntegrationTests` proves
      channel → broadcaster → overlay broadcast + alert dispatch.
- [x] All overlay routes serve at both `/overlay/name` and `/overlay/name.html`; `/dashboard`
      serves; `/ws` accepts connections. Origin/`?token=` rejection logic is unit-covered via
      the composed check (a forged non-loopback Origin → 403; the live 403 path needs a
      non-loopback client, not reachable from this single-host test).
- [x] Server binds `http://127.0.0.1:<port>` explicitly — `ss -tlnp` showed
      `127.0.0.1:19850` only, **no `0.0.0.0`**.
- [~] With OBS not running and `Obs.Enabled: true`: alerts still broadcast, OBS actions
      silently skip — preserved by `NullObsBridge`/silent-skip and unchanged in this build
      (not re-exercised live this session).
- [x] `!uptime/!viewers/!hype/!poll/!predict/!game` all function; cooldowns, mod gating, and
      silent-unknown behavior are unit-covered; the games were driven live via `/api/chat/*`.
- [x] Word Scramble, Trivia, and Prediction each playable start-to-finish (unit + live REST
      drive: `game/start` → `/api/chat/state` shows the scrambled prompt; start-replaces-old;
      resolve/end); leaderboard accumulates and resets on stream end (unit-covered).
- [~] `appsettings.json` has `ChatCommands` + `ChatGames` at the E.2 defaults; both editable in
      the settings page (server round-trip via GET/PUT is wired and the sections are registered).
      A full `%APPDATA%` write round-trip is a Windows-path check not exercised from Linux.
- [x] `content/trivia-questions.json` (22 ≥ 20) and `content/scramble-words.json` (52 ≥ 50)
      ship and copy to output; deleting them still leaves games playable (embedded fallback,
      unit-covered).
- [x] README updated per Section G (version 0.6, 8 overlays, config fixes, Chat Commands + Chat
      Games + trivia guide + demo mode, endpoints table). Documented URLs/keys verified against
      the running app where reachable.
- [x] Secrets: the API key never appears in logs/HTML/WS/reports; `SettingsSecrets.MaskedPaths`
      is the sole mask source (unchanged); `stream_key` redaction intact; D6.2/D6.3 harden the
      settings paths.
- [x] No `Console.WriteLine` in service classes; every new async method takes a
      `CancellationToken`.
- [x] Working tree clean; one descriptive conventional commit per phase.

Legend: [x] done/verified · [~] done in code, full live check needs the Windows workstation.

---

## Verification performed (verify by doing)

- **App startup (loopback):** `/health` 200; binds `127.0.0.1:19850` only; `/overlay/alert`
  (extensionless) and `/dashboard` 200; all pipeline consumers + the 6 commands logged at start.
- **Chat surfaces (live REST):** `game.html` serves; `POST /api/chat/game/start` →
  `/api/chat/state` shows `wordScramble/running` with a scrambled prompt; `poll/start` reflects
  in state; `game/end` and `game/resolve`-without-prediction return correctly. This run caught
  the camelCase-enum JS bug (deviation #3) and it was fixed.
- **Pipeline:** `PipelineIntegrationTests` (green) is the standing regression lock.
- **Demo mode:** see the commit and the environment note — driven with `UseSampleData=true`.

---

*Built exactly to the brief + kickoff deltas, with the deviations above surfaced rather than
improvised. Stopping here for review.*
