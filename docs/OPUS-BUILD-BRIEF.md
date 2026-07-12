# Rumble Stream Companion — V1 Completion Build Brief

**Addressed to:** Opus 4.8 (executing engineer)
**Authored by:** Fable 5 (chief architect), 2026-07-06
**Repo:** `/mnt/workstation/Projects/RumbleStreamCompanion` · https://gitlab.com/TastySnak/RumbleStreamCompanion
**Stack:** .NET 10 / C# 13, ASP.NET Core minimal API, Windows-first, no database (in-memory only)

This document is ground truth. Execute it top to bottom following the phase order in Section H. Do not begin any implementation before Phase 1 is confirmed complete. Where this brief and existing code disagree, this brief wins. Where this brief is silent, match the existing codebase's conventions exactly (see "House conventions" below).

---

## 0. Current state (verified by audit, 2026-07-06)

You are NOT building from scratch. This codebase is mature:

- `dotnet build RumbleStreamCompanion.slnx` → **0 errors, 0 warnings** (TreatWarningsAsErrors is on).
- `dotnet test` → **295 tests, all passing** (Core 23, Services 209, Obs 24, Overlay 18, Watchdog 20, Integration 1).
- Already implemented and working: `RumbleApiClient`, `EventDiffService` (+`SeenKeysWindow`/`CompositeKeyBuilder`), `SessionStore`, `AlertEngine`, `OverlayHost`/`WebSocketHandler`/`DashboardEndpoints`, `ObsBridge`/`NullObsBridge`/`ObsActionExecutor`/`SceneItemIdCache`, `SchemaMonitorService`, `StreamHealthWatchdog`, `ReportService`, `RumblePollingService`, `EventBroadcaster`, a full user-settings subsystem (`%APPDATA%\RumbleStreamCompanion\user-settings.json`, REST API, settings UI, import/export), 6 overlay pages, an operator dashboard, a WiX installer, and a 482-line README.
- The uncommitted working-tree diff (25 files, ±400 lines) is **100% line-ending churn** (`git diff -w HEAD` is empty). Phase 1 resolves it.

**What is genuinely missing from the V1 scope:** `ChatCommandEngine`, `ChatGameManager` (Word Scramble / Trivia / Prediction), their overlay + dashboard surfaces, their tests, and their README documentation (including the trivia question guide).

**What is broken at runtime despite the green build:** the event pipeline is severed end-to-end (Section A.1) plus a set of verified correctness defects (A.2–A.13).

### House conventions (match these everywhere)

- Domain/value types: `public sealed record` with `init` props; base types `public abstract record`. Mutable state classes: `public sealed class`.
- Collection initializers: `= []`. File-scoped namespaces. XML doc comments on all public types/members.
- JSON: System.Text.Json, `[JsonPropertyName("snake_case")]` on wire models, `[JsonExtensionData] Dictionary<string, JsonElement>? ExtensionData` on every Rumble wire model.
- Logging: `ILogger<T>` only. **No `Console.WriteLine` in any service class.**
- All async methods accept and propagate `CancellationToken`.
- Namespaces: `RumbleStreamCompanion.Core.*`, `RumbleStreamCompanion.Services.*`, `RumbleStreamCompanion.Obs`, `RumbleStreamCompanion.Overlay`.
- Tests: xUnit, `Assert.*`, fakes/hand-rolled stubs (no mocking library is referenced — keep it that way).

### Hard constraints (NEVER violate)

1. API key NEVER in logs, HTML, WebSocket payloads, or report output. (`SettingsSecrets.MaskedPaths` is the single source of truth for secret masking; `RumbleApiClient.RedactStreamKeys` already strips `stream_key` — preserve both.)
2. HTTP server binds to loopback only — `127.0.0.1`, never `0.0.0.0` (A.7 makes this explicit).
3. No database, no cloud, no remote access. In-memory session state only.
4. App must be fully functional with OBS WebSocket disabled/unreachable (`NullObsBridge` + silent-skip already implement this — preserve).
5. Overlays must update without page reloads (WebSocket push only).
6. All async methods accept and propagate `CancellationToken`.
7. No AI/LLM features, no SQLite, no multi-channel (V2).
8. **A Rumble-specific constraint that shapes the chat design:** the Rumble Live Stream API is read-only polling. There is NO endpoint to post a chat message. Therefore chat-command responses and game announcements are rendered on the local overlays and dashboard via WebSocket push — the app never "speaks" in Rumble chat. Never attempt to send chat to Rumble.

---

## Section A — Build & Runtime Defect Fixes

There are **zero compile errors** and **zero NuGet changes required** for the fixes below (new work in Section B also needs no new packages). These are runtime/correctness defects, each verified against the code. Fix them in the phase order given in Section H.

### A.1 — P0: The event pipeline is severed (nothing consumes events)

**Verified facts:**
- `RumblePollingService.HandleSuccessAsync` (src/RumbleStreamCompanion.Services/Polling/RumblePollingService.cs:154-166) writes every diffed event to the main `Channel<StreamEvent>` after `SessionStore.ProcessEvent`.
- `EventBroadcaster` (src/RumbleStreamCompanion.Services/EventBus/EventBroadcaster.cs) drains that channel and fans out to per-consumer channels created by `Subscribe()` — but **`Subscribe()` has zero call sites in `src/`**.
- `IAlertEngine.Evaluate`/`EvaluateBatch` have **zero runtime call sites** (only tests).
- The only call site of `IOverlayHost.BroadcastAsync` is `AlertEngine.DispatchAsync` (AlertEngine.cs:251) — inside the never-invoked engine.

**Net effect:** no overlay ever receives a stream event, no alert ever fires, no OBS action ever executes. The dashboard only shows data because `/api/diagnostics` polls `SessionStore` directly.

**Fix — two new consumer services + AlertEngine rework:**

1. **`src/RumbleStreamCompanion.Services/EventBus/OverlayFanoutService.cs`** — `public sealed class OverlayFanoutService : BackgroundService`. Ctor `(EventBroadcaster broadcaster, IOverlayHost overlayHost, ILogger<OverlayFanoutService> logger)`. **Call `broadcaster.Subscribe()` in the constructor** and store the returned `ChannelReader<StreamEvent>` in a field (constructor-time subscription is what guarantees no event loss — see registration-order note below). `ExecuteAsync`: `await foreach (var evt in _reader.ReadAllAsync(stoppingToken))` → `await _overlayHost.BroadcastAsync(evt, stoppingToken)` wrapped in try/catch: rethrow `OperationCanceledException` when `stoppingToken.IsCancellationRequested`; log-and-continue on any other exception (one bad event must not kill the fan-out loop). This service broadcasts **every** event type — overlay pages filter client-side.

2. **`src/RumbleStreamCompanion.Services/EventBus/AlertEvaluationService.cs`** — identical shape; ctor `(EventBroadcaster broadcaster, IAlertEngine alertEngine, ILogger<AlertEvaluationService> logger)`; loop body `await _alertEngine.EvaluateAsync(evt, stoppingToken)` with the same error contract.

3. **`IAlertEngine` becomes async.** Replace the interface (src/RumbleStreamCompanion.Core/Interfaces/IAlertEngine.cs) with a single member:
   ```csharp
   Task EvaluateAsync(StreamEvent streamEvent, CancellationToken cancellationToken);
   ```
   In `AlertEngine`: delete `Evaluate`, `EvaluateBatch`, `_pendingActions`, `_batchLock`, and both `.GetAwaiter().GetResult()` calls (sync-over-async). `EvaluateAsync` = match rules (existing logic: `EventType` name match case-insensitive, `Enabled`, `PassesFilter` MinAmountCents, `PassesCooldown` per-rule-index via `TimeProvider`) → for each matching rule, build the existing `AlertAction` and dispatch: `await _overlayHost.BroadcastAlertAsync(action, cancellationToken)` (new method, A.1.4) then each ObsAction via `await _obsBridge.ExecuteAsync(name, target, cancellationToken)` — **pass the real token, not `CancellationToken.None`** (fixes AlertEngine.cs:251). Keep the never-throw contract: each dispatch step try/caught + logged. Priority ordering across a batch is no longer done server-side; `alert.html` already maintains a client-side priority queue, and A.1.5 feeds it the server-configured priority.

4. **`IOverlayHost` gains** (src/RumbleStreamCompanion.Core/Interfaces/IOverlayHost.cs):
   ```csharp
   Task BroadcastAlertAsync(AlertAction action, CancellationToken cancellationToken);
   ```
   Implement in `OverlayHost`/`WebSocketHandler`: push envelope `{ "type": "AlertTriggered", "payload": { "eventType": action.RuleEventType, "priority": action.Priority, "overlayDurationMs": action.OverlayDurationMs, "event": <camelCased TriggerEvent object> } }`.

5. **`alert.html` switches to `AlertTriggered`.** Delete its hardcoded `DURATIONS`/`PRIORITIES` maps; queue on `payload.priority`, display for `payload.overlayDurationMs`, read event fields from `payload.event`. Rationale: the `AlertRules` config (durations, priorities, cooldowns, MinAmountCents) finally becomes the single source of truth; today it is dead config duplicated client-side. All other overlay pages keep listening to raw event types (they still arrive via `OverlayFanoutService`); `alert.html` listening only to `AlertTriggered` avoids double-fires.

6. **DI/hosted-service registration order (Program.cs).** Register `OverlayFanoutService` and `AlertEvaluationService` as singletons + `AddHostedService(sp => sp.GetRequiredService<...>())` **before** the existing `EventBroadcaster` hosted-service registration. Hosted services start sequentially in registration order; because both consumers subscribe in their constructors, they are guaranteed to be attached before the broadcaster's `ExecuteAsync` drains its first event. Events written by the poller before the broadcaster starts simply buffer in the unbounded main channel — no loss. Also note the poller has a 1s startup delay (RumblePollingService.cs:66).

7. **Fix `EventBroadcaster.Unsubscribe`** (currently a logged no-op, EventBroadcaster.cs:53-65): change `_consumers` to `List<(ChannelReader<StreamEvent> Reader, ChannelWriter<StreamEvent> Writer)>`; `Subscribe()` stores the pair; `Unsubscribe(reader)` finds the pair by reference equality, `TryComplete()`s the writer, removes it. `BroadcastToConsumers`/`CompleteAllConsumers` iterate `.Writer`. Also correct the ctor XML doc claiming a "single-writer main channel" — Program.cs creates it `SingleWriter = false`, which is correct (poller writes today; keep `false`).

### A.2 — Unix-timestamp deserialization gap on non-nullable `DateTimeOffset`

`UnixTimestampDateTimeOffsetConverter` is declared `JsonConverter<DateTimeOffset?>` (src/RumbleStreamCompanion.Core/Converters/UnixTimestampDateTimeOffsetConverter.cs:25) and registered globally in `RumbleApiClient.CreateJsonOptions` (RumbleApiClient.cs:32). STJ applies a `T?` converter only to `Nullable<T>` properties. Four wire fields are **non-nullable** `DateTimeOffset` and therefore fall back to the default parser, which throws on numeric Unix timestamps: `ChatMessage.CreatedOn`, `Follower.FollowedOn`, `Subscriber.SubscribedOn`, `Rant.CreatedOn`. A numeric-timestamp payload → `ParseError` on every poll containing chat/follower/sub/rant data — precisely the payloads that matter.

**Fix:** retarget the converter to `JsonConverter<DateTimeOffset>` (STJ auto-wraps registered `T` converters for `T?`, so nullable fields keep working; `null` tokens for nullable props are handled by the wrapper without entering the converter). `Read` keeps all current branches (unix seconds, unix ms with the 10^11 threshold, numeric string, ISO-8601) but the `Null` token branch now throws `JsonException` ("null timestamp for non-nullable field"). `Write` unchanged (unix seconds). Update `UnixTimestampDateTimeOffsetConverterTests` to the new signature and **add a regression test** deserializing a `ChatMessage` whose `created_on` is a bare number (see Section F).

### A.3 — `AmountDollars` loses cents (`int` on wire models)

`Rant.AmountDollars` and `Subscriber.AmountDollars` are `int` with `IntOrDecimalConverter : JsonConverter<int>` (which rounds fractional dollars), while the corresponding events (`RantReceived`, `SubscriberAdded`) carry `decimal`. A $4.99 rant deserializes as 5.

**Fix:** add `src/RumbleStreamCompanion.Core/Converters/FlexibleDecimalConverter.cs` — `public sealed class FlexibleDecimalConverter : JsonConverter<decimal>`, mirroring `IntOrDecimalConverter`'s tolerance (Number int → decimal, Number double → decimal, numeric String → decimal, Null → 0m; Write emits number). Change both `AmountDollars` properties to `decimal` with `[JsonConverter(typeof(FlexibleDecimalConverter))]`. `EventDiffService` already maps to `decimal` events, so its code compiles unchanged. Keep `AmountCents` as the authoritative `int`. Update any test fixtures asserting `int` dollars.

### A.4 — `SessionStore` is not thread-safe but is called cross-thread

`SessionStore` has zero locking, yet: the poll loop mutates it; `StreamHealthWatchdog` (separate timer loop) calls `AddHealthEntry`/`CurrentSession`/`HasActiveSession`; `SchemaMonitorService` calls `AddHealthEntry`; `DashboardEndpoints` reads `session.EventTimeline`/`ChatMessages` on request threads while the poller appends (`/api/dashboard/events` iterates the live `List`). This is latent `List` corruption.

**Fix:**
1. Add `private readonly Lock _lock = new();` (C# 13 `System.Threading.Lock`) to `SessionStore`; take `lock (_lock)` in every public member (`ProcessEvent`, `GetCurrentStats`, `AddHealthEntry`, `AddViewerSample`, `FlushPendingMilestones`, the `CurrentSession`/`HasActiveSession` getters, and new members added later in this brief).
2. Add snapshot accessors to `ISessionStore` so request threads never touch live lists:
   ```csharp
   IReadOnlyList<StreamEvent> GetTimelineSnapshot(int maxCount);
   IReadOnlyList<ChatMessageReceived> GetChatSnapshot(int maxCount);
   IReadOnlyList<ApiHealthEntry> GetErrorLogSnapshot(int maxCount);
   ```
   Each returns a new array of the most recent `maxCount` items (newest last), built under the lock. Rewrite `DashboardEndpoints` (`/api/dashboard/events`, `/api/diagnostics` error-history assembly) and `ReportService` callers to use snapshots wherever they currently enumerate `SessionState` lists from a non-poll thread. `ReportService.GenerateReportAsync` is called from the poll path and shutdown hook; have it take snapshots too — cheap insurance, no measurable cost at these sizes.
3. Do NOT expose the mutable `SessionState` lists in any new code.

### A.5 — WebSocket sends are not serialized per socket

`WebSocketHandler` stores clients in `ConcurrentDictionary<string, WebSocket>` and multiple broadcast paths (`BroadcastEventAsync`, `BroadcastToastAsync`, plus the new alert/command/game broadcasts) can call `SendAsync` on the same socket concurrently — a protocol violation that aborts the connection. Today it's masked by the single broadcast source; A.1 adds several.

**Fix:** change the dictionary value to `private sealed record ClientConnection(WebSocket Socket, SemaphoreSlim SendGate)` (gate = `new SemaphoreSlim(1, 1)`). Every send: `await conn.SendGate.WaitAsync(ct); try { await conn.Socket.SendAsync(...); } finally { conn.SendGate.Release(); }`. Dispose the gate when removing a dead client. Keep the existing dead-socket collection/removal behavior.

### A.6 — Loopback binding is implicit and `AllowedOrigins` is dead config

Program.cs ends with `app.Run($"http://localhost:{overlayOptions.Port}")` — loopback in practice, but the hard constraint says `127.0.0.1` explicitly, the README documents a nonexistent `Overlay.BindAddress` setting, and `OverlayOptions.AllowedOrigins` is persisted/edited in the settings UI but never enforced anywhere (no CORS, no `/ws` Origin check).

**Fix:**
1. Bind explicitly: `app.Run($"http://127.0.0.1:{overlayOptions.Port}");` (keep reading the port from options). Do not add a `BindAddress` option — loopback-only is a hard constraint, not a preference. Remove the README's `BindAddress` row (Section G).
2. Enforce `AllowedOrigins` on the WebSocket upgrade in `OverlayHost.MapOverlayEndpoints` (/ws): read the `Origin` request header. If the header is **absent, accept** (OBS browser sources and non-browser clients often send none). If present, accept only when it case-insensitively equals one of `OverlayOptions.AllowedOrigins` **or** its host is `127.0.0.1`/`localhost` (any port) — loopback pages must always work even if the user edits the port and forgets the origin list. Otherwise respond 403 without upgrading, log a warning. Use `IOptionsMonitor<OverlayOptions>` so settings edits apply without restart.

### A.7 — Extensionless overlay/dashboard URLs 404 (README tells users to use them)

Static files serve `/overlay/alert.html` and `/dashboard/index.html`, but the README (and OBS setup instructions) use `/overlay/alert` and `/dashboard`.

**Fix:** in Program.cs, before `UseStaticFiles`, add URL rewrites (Microsoft.AspNetCore.Rewrite, in-box — no package):
```csharp
app.UseRewriter(new RewriteOptions()
    .AddRewrite(@"^overlay/([a-z]+)$", "overlay/$1.html", skipRemainingRules: true)
    .AddRewrite(@"^dashboard/?$", "dashboard/index.html", skipRemainingRules: true)
    .AddRewrite(@"^dashboard/settings/?$", "dashboard/settings.html", skipRemainingRules: true));
```
Both URL forms now work; the README standardizes on the extensionless form.

### A.8 — Delete dead template stubs

Delete `Class1.cs` from all four src projects: `RumbleStreamCompanion.Core`, `RumbleStreamCompanion.Services`, `RumbleStreamCompanion.Overlay`, `RumbleStreamCompanion.Obs` (the Obs one is handled by A.9). Delete placeholder `UnitTest1.cs` files ONLY where the project has real test files alongside (Core.Tests, Obs.Tests, Services.Tests, Watchdog.Tests); keep `Integration.Tests/UnitTest1.cs` until Phase 2 replaces it with the pipeline integration test.

### A.9 — The `.Obs` project is an empty husk; the real OBS code lives in `.Services`

`src/RumbleStreamCompanion.Obs/` contains only `Class1.cs`. The actual OBS integration (`ObsBridge`, `NullObsBridge`, `ObsActionExecutor`, `SceneItemIdCache`) sits in `src/RumbleStreamCompanion.Services/Obs/` — already declared under namespace `RumbleStreamCompanion.Obs`, so relocation requires **no `using` changes anywhere**.

**Fix:**
1. Move the four files from `src/RumbleStreamCompanion.Services/Obs/` into `src/RumbleStreamCompanion.Obs/`.
2. Move the `obs-websocket-dotnet` (5.0.1) PackageReference from `RumbleStreamCompanion.Services.csproj` to `RumbleStreamCompanion.Obs.csproj`. Give `.Obs` the same `Microsoft.Extensions.Options` + `Logging.Abstractions` references it needs to compile standalone. `.Obs` keeps its existing ProjectReference to Core.
3. Extract `ObsBridgeAccessor` out of `StreamHealthWatchdog.cs` (it's buried at the bottom, ~line 266) into its own file `src/RumbleStreamCompanion.Services/ObsBridgeAccessor.cs`. It stays in `.Services` (it's a plain `Func` wrapper with no OBS dependency), so `.Services` does NOT need to reference `.Obs`.
4. `RumbleStreamCompanion.csproj` (main exe) already references both `.Services` and `.Obs` — no change. Update `RumbleStreamCompanion.Obs.Tests.csproj` to reference the `.Obs` project (it currently reaches these types via `.Services`); add `InternalsVisibleTo` to `.Obs` if any test touches internals (check `ObsActionExecutorTests`/`SceneItemIdCacheTests` after the move).
5. Gate: full solution builds 0/0 and all existing tests pass unmodified (the move is namespace-transparent).

### A.10 — Line-ending normalization (resolves the entire current working-tree diff)

The repo has no `.gitattributes`; 25 files currently show a whole-file CRLF/LF diff with zero content change.

**Fix:** create `/mnt/workstation/Projects/RumbleStreamCompanion/.gitattributes`:
```
* text=auto
*.cs text
*.csproj text
*.slnx text
*.props text
*.json text
*.md text
*.html text
*.css text
*.js text
*.ps1 text eol=crlf
*.sh text eol=lf
*.png binary
*.ico binary
```
Then `git add --renormalize .` and commit. This is the very first commit (Phase 1) so every later diff is content-only.

### A.11 — Minor verified cleanups (batch into Phase 3)

1. **`dashboard.js` dead branch:** `checkApiKeyStatus` checks both `data.Rumble` and `data.RumbleApi`; the settings API emits PascalCase `RumbleApi` only. Delete the `data.Rumble` branch and its hedging comment.
2. **`alert.html` missing border color:** it handles `StreamStarted` but has no `[data-type="StreamStarted"]` CSS rule (falls back to the follower teal). Add one using the success green `#6DAA45`. While in the file you will also be doing A.1.5.
3. **`ReportService` dead computation:** `totalPolls` is computed and never used — delete it and its "rough approximation" comment.
4. **`SessionStats` gains `CurrentViewers`** (needed by `!viewers`, Section B.4): add `int CurrentViewers` to the `SessionStats` record, add `int CurrentViewers` to `SessionState`, update it in `SessionStore`'s `ViewerCountChanged` handler (alongside the existing peak tracking), include it in `GetCurrentStats()`. Also surface it in the `/api/dashboard/stats` payload.
5. **Do NOT touch:** the two-toast-system duplication and the light-theme settings page. They are cosmetic, work correctly, and are explicitly out of scope for this pass (noted for a future polish pass).

### A.12 — Known limitations to leave alone (documented, not fixed)

- `GiftedSub` has no wire timestamp; dedup is field-composite only. Two identical gift purchases within one 100-key window could theoretically dedup wrongly. Accepted V1 limitation — do not change the dedup design.
- `ChatMessage` has no message/user ID; chat dedup key is `username + unix-second + xxhash32(text)`. Accepted.
- The API key is stored plaintext in `%APPDATA%\RumbleStreamCompanion\user-settings.json` (masked in all API responses and stripped from exports). DPAPI at-rest encryption is a V2 item — do not add it now.
---

## Section B — Complete Implementation Specification (new components)

Everything in this section is NEW code. The chat subsystem lives in `src/RumbleStreamCompanion.Services/Chat/` (namespace `RumbleStreamCompanion.Services.Chat`) with games under `Chat/Games/` (namespace `RumbleStreamCompanion.Services.Chat.Games`). New shared models/interfaces go in Core (Section C).

**Design principle (why it's shaped this way):** the Rumble API is read-only, so the "bot" cannot talk in Rumble chat. All command/game output is pushed over the existing WebSocket to overlays + dashboard. The chat subsystem is one more consumer of `EventBroadcaster` — the same seam A.1 establishes — so it is fully decoupled from polling, alerts, and overlays, and trivially testable.

### B.1 — `ChatCommandEngine`

**File:** `src/RumbleStreamCompanion.Services/Chat/ChatCommandEngine.cs`
**Class:** `public sealed class ChatCommandEngine : BackgroundService`

Ctor: `(EventBroadcaster broadcaster, IEnumerable<IChatCommand> commands, IChatGameManager gameManager, IOverlayHost overlayHost, IOptionsMonitor<ChatCommandOptions> options, TimeProvider timeProvider, ILogger<ChatCommandEngine> logger)`.
Subscribe to the broadcaster **in the constructor** (same rule as A.1). Build a `Dictionary<string, IChatCommand>` from `commands` keyed by `Name` (OrdinalIgnoreCase) — throw `InvalidOperationException` on duplicate names at construction (fail fast).

`ExecuteAsync` logic, per event from the reader:
1. `StreamEnded` → `await _gameManager.OnStreamEndedAsync(stoppingToken)` (ends active game, clears leaderboard/hype for next session), continue.
2. Not `ChatMessageReceived` → ignore, continue.
3. Always forward the chat message to the game manager first: `await _gameManager.HandleChatAsync(msg, stoppingToken)` — games consume plain-text answers (scramble/trivia), not just commands. Do this even when commands are disabled.
4. If `options.CurrentValue.Enabled` is false, or `msg.Text` doesn't start with `Prefix` (default `"!"`), continue.
5. Parse: strip prefix, split on first whitespace → `commandName` (lowercased) + `args` (remainder, trimmed, may be empty). Unknown command → ignore silently (Debug log only — chat is full of `!` noise; never respond to unknowns).
6. Skip if `commandName` is in `options.DisabledCommands` (OrdinalIgnoreCase).
7. Mod gate: if `command.ModOnly` and `msg.Badges` has no case-insensitive intersection with `options.ModeratorBadges` → Debug log, continue (no public rejection message — avoids spam-bait).
8. Cooldowns (use `TimeProvider.GetUtcNow()`):
   - Global per-command: `ConcurrentDictionary<string, DateTimeOffset> _lastGlobalFire`; block if `now - last < GlobalCooldownMs`.
   - Per-user per-command: `ConcurrentDictionary<(string Command, string User), DateTimeOffset> _lastUserFire`; block if `now - last < PerUserCooldownMs`. Blocked = Debug log, continue.
   - Pruning: when `_lastUserFire.Count > 2000`, remove entries older than 10 minutes (do it inline; it's a local app, simplicity beats elegance).
9. Execute: `var responseText = await command.ExecuteAsync(msg, args, stoppingToken);` inside try/catch (log error, continue — a throwing command must not kill the engine). On non-null/non-empty response: record both cooldown timestamps, then
   `await _overlayHost.BroadcastCommandResponseAsync(new CommandResponse { Command = commandName, RequestedBy = msg.Username, Text = responseText, OccurredAt = now }, stoppingToken);`
   Only successful executions arm cooldowns — a null response (e.g. `!poll` with no active poll) should not lock the command.

Wrap the whole per-event body in the same cancellation-aware try/catch contract as A.1.

**DI:** singleton + hosted service, registered with the other broadcaster consumers before `EventBroadcaster` (A.1.6 ordering rule).

### B.2 — `IChatCommand` and the six built-in commands

**Interface:** `src/RumbleStreamCompanion.Core/Interfaces/IChatCommand.cs` (see Section C.2 for the exact definition). Implementations in `src/RumbleStreamCompanion.Services/Chat/Commands/`, one file each, all `public sealed class`, all registered as `Singleton<IChatCommand, T>`:

| Class | Name | ModOnly | Behavior (ExecuteAsync returns the response text, or null for "no response") |
|---|---|---|---|
| `UptimeCommand` | `uptime` | no | Ctor `(ISessionStore)`. Active session with `StartedAt` → `"Stream has been live for {d}d {h}h {m}m"` (omit zero-leading units, minimum `"0m"`). No active session → `"Stream is offline."` |
| `ViewersCommand` | `viewers` | no | Ctor `(ISessionStore)`. Active session → `"{CurrentViewers} watching now (peak {PeakViewers})"` from `GetCurrentStats()`. Offline → `"Stream is offline."` (Requires A.11.4.) |
| `HypeCommand` | `hype` | no | Ctor `(ISessionStore, IOverlayHost)`. Calls new `ISessionStore.IncrementHype()` (B.2.1). Returns `"🔥 Hype level: {count}!"`. Additionally broadcasts `HypeChanged` (B.6) with the new count — the game overlay renders a live hype counter. |
| `PollCommand` | `poll` | no | Ctor `(PollService)`. Args empty → current standings (`"POLL: {question} — 1) opt (n) …"`) or null if no active poll. Args = integer → `PollService.Vote(username, n)`; success → null (votes are silent — a busy chat would flood the overlay), invalid option → null. Non-integer args → null. |
| `PredictCommand` | `predict` | no | Ctor `(IChatGameManager)`. Args = integer → `await gameManager.SubmitPredictionAsync(username, n, ct)`; always returns null (silent voting, same rationale). |
| `GameCommand` | `game` | **mixed** — see below | Ctor `(IChatGameManager)`. Routing on first arg token (case-insensitive): |

`GameCommand` routing (`ModOnly = false` on the class; it enforces per-subcommand internally by receiving the full `ChatMessageReceived` and re-checking badges against `ChatCommandOptions.ModeratorBadges` — inject `IOptionsMonitor<ChatCommandOptions>` too):
- (no args) → status text from `gameManager.CurrentState` (`"No game running. Mods: !game scramble | trivia | predict <question> | <opt1> | <opt2>"` or a one-line description of the active game).
- `scramble` [mod] → `await gameManager.StartGameAsync(GameType.WordScramble, msg.Username, null, ct)`; returns null (the manager broadcasts the announcement itself — single announcement path, no dupes).
- `trivia` [mod] → same with `GameType.Trivia`.
- `predict <rest>` [mod] → `StartGameAsync(GameType.Prediction, msg.Username, rest, ct)` where rest = `"Question | opt1 | opt2 [| opt3 …]"`.
- `resolve <n>` [mod] → `await gameManager.ResolvePredictionAsync(n, ct)`; null.
- `end` [mod] → `await gameManager.EndCurrentGameAsync("ended by " + msg.Username, ct)`; null.
- Non-mod attempting a mod subcommand → null (silent).

**B.2.1 — `ISessionStore` additions for hype:** add to the interface: `int IncrementHype();` and `int HypeCount { get; }`. `SessionState` gains `int HypeCount`. `IncrementHype` (under the A.4 lock): no active session → return 0 without incrementing; else `++`. Hype resets naturally with each new `SessionState` on `StreamStarted`. Include `HypeCount` in `SessionStats` and the report's engagement section (`ReportService`).

### B.3 — `PollService` (lightweight, separate from games by design)

**File:** `src/RumbleStreamCompanion.Services/Chat/PollService.cs` — `public sealed class PollService` (singleton). A poll is streamer-driven Q&A voting; a Prediction is a game with winners and points. They coexist (a poll can run during a scramble round).

State (all guarded by one `Lock`): `PollState? _active` where `PollState` holds `Question`, `IReadOnlyList<string> Options`, `Dictionary<string,int> VotesByUser` (username → option index; re-vote replaces), `StartedAt`. Ctor `(IOverlayHost overlayHost, TimeProvider timeProvider, ILogger<PollService> logger)`.

API (all synchronous state ops + async broadcast):
- `Task<bool> StartAsync(string question, IReadOnlyList<string> options, CancellationToken ct)` — reject (return false) if question blank, fewer than 2 or more than 6 options, or a poll is already active. On success broadcast `PollStateChanged` (B.6) with zeroed tallies.
- `Task<bool> VoteAsync(string username, int optionNumber, CancellationToken ct)` — 1-based; invalid/inactive → false. On accepted vote broadcast `PollStateChanged` with new tallies. (Broadcast per vote is fine at local scale; the overlay animates bars.)
- `Task<PollResult?> EndAsync(CancellationToken ct)` — null if none active; else compute final tallies, clear `_active`, broadcast `PollStateChanged` with `Phase = "Ended"` + final tallies, return the result.
- `PollSnapshot? GetSnapshot()` — for REST/state hydration and `PollCommand` standings.

### B.4 — `ChatGameManager` and the three games

**Manager file:** `src/RumbleStreamCompanion.Services/Chat/Games/ChatGameManager.cs` — `public sealed class ChatGameManager : IChatGameManager, IDisposable` (singleton). Interface in Core (C.2).

Ctor: `(ITriviaQuestionProvider triviaProvider, IScrambleWordProvider wordProvider, IOverlayHost overlayHost, IOptionsMonitor<ChatGameOptions> options, TimeProvider timeProvider, ILogger<ChatGameManager> logger)`.

State under one `Lock`: `IChatGame? _active`, `Dictionary<string,int> _leaderboard` (OrdinalIgnoreCase), `CancellationTokenSource? _roundTimeoutCts`.

- `StartGameAsync(GameType type, string initiator, string? args, ct)`:
  1. If a game is active → `EndCurrentGameAsync("replaced by new game", ct)` first (**clean transition** — always announce the old game's end before the new game's start; two ordered broadcasts).
  2. Construct the game: `WordScrambleGame(wordProvider, options)`, `TriviaGame(triviaProvider, options)`, or `PredictionGame(args, options)` — `PredictionGame` parses `"Question | opt1 | opt2 …"`; on parse failure (fewer than 2 options) return false and broadcast nothing.
  3. `await game.StartAsync(ct)` → game returns its opening `GameStateSnapshot`; broadcast it via `BroadcastGameStateAsync`.
  4. Timed rounds (scramble + trivia): start a timeout task — `Task.Delay(RoundSeconds, timeProvider, ctsToken)` linked to a fresh `_roundTimeoutCts`; on natural expiry call `EndCurrentGameAsync("time's up", ct)` (which reveals the answer — the snapshot's `Message` includes it). Cancel the CTS whenever the game ends early. Prediction has no timeout (streamer resolves manually).
  5. Return true.
- `HandleChatAsync(ChatMessageReceived msg, ct)`: no active game → no-op. Delegate to `_active.HandleChatAsync(msg)`; if the game reports a winner (see `GameChatResult`, C.3): award `PointsPerWin` to the winner in `_leaderboard`, cancel the round timeout, broadcast the winning snapshot (game phase `Ended`, `Winners = [username]`, `Message` includes the answer + points), set `_active = null`.
- `SubmitPredictionAsync(username, optionNumber, ct)`: only when active game is `PredictionGame` in `Running` phase → record vote (re-vote replaces), broadcast updated snapshot (tallies only, no voter names in the payload). Else no-op.
- `ResolvePredictionAsync(winningOption, ct)`: only for an active `PredictionGame`; game computes winners (all users who voted `winningOption`); award `PointsPerWin` each; broadcast final snapshot (`Winners` capped at 10 names + `"+N more"` in `Message`); clear active.
- `EndCurrentGameAsync(reason, ct)`: cancel timeout, `_active.End(reason)` → final snapshot (reveal answer for scramble/trivia; `"cancelled"` phase message for prediction), broadcast, clear.
- `OnStreamEndedAsync(ct)`: `EndCurrentGameAsync("stream ended", ct)` + clear `_leaderboard` + broadcast an `Idle` snapshot with empty leaderboard.
- `CurrentState` property: current snapshot (or an `Idle` snapshot) — always includes the top `MaxLeaderboardEntries` of `_leaderboard` sorted by points desc then name.
- `Dispose()`: cancel/dispose `_roundTimeoutCts`.

**Async-under-lock rule:** never `await` while holding the `Lock`. Pattern: mutate state and capture the snapshot/broadcast payload inside the lock, broadcast after releasing it.

**Game files** in `Chat/Games/`, all `internal sealed class ... : IChatGame` (`IChatGame` is internal to Services — see C.2; only the manager touches games):

- **`WordScrambleGame`**: on `Start`, pick a random word from `IScrambleWordProvider.GetRandomWord()`; scramble by Fisher-Yates shuffling its letters, re-shuffling up to 10 times if the result equals the original (then accept — e.g. `"aaa"`); prompt = `"Unscramble: {SCRAMBLED}"` (uppercase). `HandleChat`: winner iff `string.Equals(msg.Text.Trim(), word, OrdinalIgnoreCase)`.
- **`TriviaGame`**: on `Start`, `ITriviaQuestionProvider.GetRandomQuestion()`; prompt = the question text. `HandleChat`: winner iff trimmed text case-insensitively equals the primary `Answer` or any entry in `AcceptableAnswers`. End-of-round reveal message includes the primary answer.
- **`PredictionGame`**: ctor parses `args` on `'|'` (trim segments; segment 0 = question, rest = options; require 2–6 options). Tracks `Dictionary<string,int>` votes. `HandleChat` never wins (prediction resolves manually). Exposes `RecordVote`, `Resolve(winningOption) → IReadOnlyList<string> winners`.

Randomness: `Random.Shared` is fine for gameplay (inject nothing); providers expose deterministic overloads for tests (below).

### B.5 — Content providers

- **`ITriviaQuestionProvider`** / **`ScrambleWordProvider`** files: `src/RumbleStreamCompanion.Services/Chat/Games/TriviaQuestionProvider.cs`, `ScrambleWordProvider.cs`; interfaces alongside in the same namespace (these are Services-internal seams, not Core contracts): `public interface ITriviaQuestionProvider { TriviaQuestion GetRandomQuestion(); int QuestionCount { get; } }`, `public interface IScrambleWordProvider { string GetRandomWord(); int WordCount { get; } }`.
- Both singletons load their JSON file lazily on first use from `ChatGameOptions.TriviaQuestionsPath` / `ScrambleWordsPath` (resolve relative paths against `AppContext.BaseDirectory`), cache in memory, and **fail soft**: missing/malformed file → log one warning, fall back to a small built-in embedded set (5 trivia questions, 15 words, hardcoded) so games always work out of the box. File schemas in Section E.3. `GetRandom*` uses `Random.Shared`; also provide `internal` ctor overloads taking an explicit item list (tests).
- Ship starter content: `src/RumbleStreamCompanion/content/trivia-questions.json` (20 general-knowledge questions across easy/medium/hard) and `content/scramble-words.json` (50 streaming/gaming-themed words, 5–12 letters). Add to `RumbleStreamCompanion.csproj`: `<Content Include="content\**" CopyToOutputDirectory="PreserveNewest" />`. The WiX installer harvests the publish output, so verify `installer/` file lists include the `content/` directory if components are enumerated explicitly (check `Directories.wxs`/`Package.wxs`; add a component group if needed).

### B.6 — `IOverlayHost` additions (chat/game push)

Extend `IOverlayHost` (Core) with:
```csharp
Task BroadcastCommandResponseAsync(CommandResponse response, CancellationToken cancellationToken);
Task BroadcastGameStateAsync(GameStateSnapshot state, CancellationToken cancellationToken);
Task BroadcastPollStateAsync(PollSnapshot poll, CancellationToken cancellationToken);
Task BroadcastHypeAsync(int hypeCount, CancellationToken cancellationToken);
```
Implement in `OverlayHost` by delegating to `WebSocketHandler` with envelope types `"CommandResponse"`, `"GameStateChanged"`, `"PollStateChanged"`, `"HypeChanged"` (exact payload schemas in Section D.2). Reuse the single serialize-once broadcast path from A.5.

### B.7 — Chat/game REST endpoints (dashboard controls + hydration)

**File:** `src/RumbleStreamCompanion.Overlay/ChatEndpoints.cs` — `public static class ChatEndpointExtensions` with `MapChatEndpoints(this IEndpointRouteBuilder)`, called from Program.cs after `MapDashboardEndpoints()`. camelCase JSON like the other dashboard endpoints. These are loopback-only by virtue of the binding; no auth (consistent with the rest of the local API).

| Route | Method | Body | Action / Response |
|---|---|---|---|
| `/api/chat/state` | GET | — | `{ game: <GameStateSnapshot>, poll: <PollSnapshot or null>, hype: <int>, leaderboard: [...] }` — from `IChatGameManager.CurrentState`, `PollService.GetSnapshot()`, `ISessionStore.HypeCount`. Used by dashboard + game overlay on load (hydration). |
| `/api/chat/poll/start` | POST | `{ "question": "...", "options": ["...","..."] }` | `PollService.StartAsync`; 200 `{ok:true}` / 400 `{ok:false, message}` |
| `/api/chat/poll/end` | POST | — | `PollService.EndAsync`; 200 with final `PollResult` or 404 if none |
| `/api/chat/game/start` | POST | `{ "gameType": "WordScramble"\|"Trivia"\|"Prediction", "args": "Question \| a \| b" }` | `IChatGameManager.StartGameAsync` (initiator `"dashboard"`); 200/400 |
| `/api/chat/game/end` | POST | — | `EndCurrentGameAsync("ended from dashboard")`; 200 |
| `/api/chat/game/resolve` | POST | `{ "option": 2 }` | `ResolvePredictionAsync`; 200/400 if no active prediction |

### B.8 — V1.5 bonus items (build these; each is marked `// V1.5 bonus:` at the top of its file)

1. **Overlay state hydration — `GET /api/overlay/state`** (add to `ChatEndpoints.cs` or `DashboardEndpoints.cs`): returns `{ isLive, title, currentViewers, peakViewers, likes, followersGained, subscribersGained, giftedSubsCount, totalRantDollars, startedAt, hypeCount }` from `ISessionStore` snapshots (nulls/zeros when no session). Then update `goals.html`, `stats.html`, `latest.html`, and `dashboard.js` to fetch it once on load/WS-reconnect and seed their counters. This fixes the audited defect where refreshing a browser source mid-stream zeroes all counters. Likes: add `int CurrentLikes` to `SessionState`/`SessionStats` updated from the snapshot in `RumblePollingService.HandleSuccessAsync` (pass `livestreams[0].Likes` into a new `ISessionStore.UpdateStreamMeta(int likes, int viewers)` call, or fold into existing viewer handling — implementer's choice, keep it under the A.4 lock).
2. **Demo mode — `RumbleApi.UseSampleData` (bool, default false):** when true, `Program.cs` registers `SampleDataApiClient` as `IRumbleApiClient` instead of the HTTP client. **File:** `src/RumbleStreamCompanion.Services/SampleDataApiClient.cs`. It loads `samples/api-response-live.json` (path option `RumbleApi.SampleDataPath`, default `"./samples/api-response-live.json"` resolved against `AppContext.BaseDirectory`; copy the `samples/` folder to output like `content/`), and on each `PollAsync` mutates the deserialized snapshot to simulate a live stream: viewer count random-walks ±10%, and every Nth poll it appends a synthetic chat message / follower with `DateTimeOffset.UtcNow` timestamps (so `EventDiffService` emits fresh events). Return `RumbleApiResult.Success`. This makes every overlay, alert, command, and game testable without being live — use it yourself for Section I verification.
3. **Ticker shows milestones+hype:** `ticker.html` additionally listens to `HypeChanged` (show `"🔥 Hype x{n}"` entries at multiples of 10) and `CommandResponse` is NOT shown on the ticker (chat overlay only). One-line change; keep it minimal.
---

## Section C — Data Models (new types; existing hierarchy unchanged except where Section A says so)

Existing model inventory (do not modify beyond A.2/A.3/A.11.4/B.2.1): `StreamEvent` abstract record base with 11 sealed derived records; `RumbleApiResult` abstract record with nested `Success`/`NetworkError`/`ParseError`/`RateLimited`/`HttpError`; wire models under `Core/Models/RumbleApi`; session models under `Core/Models/Session`; `DiagnosticToast`/`AlertAction` under `Core/Models/Diagnostics|Alerts`.

### C.1 — New Core models — `src/RumbleStreamCompanion.Core/Models/Chat/`

Namespace `RumbleStreamCompanion.Core.Models.Chat`. All `public sealed record` with `init` props and XML docs. These are WS/REST payload shapes — no JSON attributes needed (serialized camelCase by the existing WS/API serializer options).

```csharp
public sealed record CommandResponse
{
    public required string Command { get; init; }        // canonical lowercase name, no prefix
    public required string RequestedBy { get; init; }
    public required string Text { get; init; }            // response line rendered on overlays
    public required DateTimeOffset OccurredAt { get; init; }
}

public enum GameType { None, WordScramble, Trivia, Prediction }
public enum GamePhase { Idle, Running, AwaitingResolution, Ended }
// Prediction lifecycle: Running (voting open) → AwaitingResolution is NOT used in V1 —
// voting stays open until resolve; keep the enum member for V1.5 "lock votes" support.

public sealed record LeaderboardEntry
{
    public required string Username { get; init; }
    public required int Points { get; init; }
}

public sealed record GameStateSnapshot
{
    public required GameType GameType { get; init; }
    public required GamePhase Phase { get; init; }
    public string? Prompt { get; init; }                   // scrambled word / trivia question / prediction question
    public IReadOnlyList<string> Options { get; init; } = [];      // prediction options ("" for others)
    public IReadOnlyList<int> Tallies { get; init; } = [];         // prediction vote counts, parallel to Options
    public IReadOnlyList<string> Winners { get; init; } = [];
    public string? Message { get; init; }                  // human line: "GamerTag wins! The word was NEON (+10 pts)" / "Time's up! Answer: ..."
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? EndsAt { get; init; }            // StartedAt + RoundSeconds for timed games; null for prediction
    public IReadOnlyList<LeaderboardEntry> Leaderboard { get; init; } = [];
}

public sealed record PollSnapshot
{
    public required string Question { get; init; }
    public required IReadOnlyList<string> Options { get; init; }
    public required IReadOnlyList<int> Tallies { get; init; }
    public required int TotalVotes { get; init; }
    public required bool IsActive { get; init; }            // false in the final "Ended" broadcast
    public DateTimeOffset? StartedAt { get; init; }
}

public sealed record PollResult
{
    public required string Question { get; init; }
    public required IReadOnlyList<string> Options { get; init; }
    public required IReadOnlyList<int> Tallies { get; init; }
    public required int TotalVotes { get; init; }
    public required int WinningOption { get; init; }         // 1-based; ties → lowest index, note tie in dashboards if you like
}

public sealed record TriviaQuestion
{
    public required string Question { get; init; }
    public required string Answer { get; init; }
    public IReadOnlyList<string> AcceptableAnswers { get; init; } = [];
    public string? Category { get; init; }
    public string? Difficulty { get; init; }                  // "easy" | "medium" | "hard" (informational only in V1)
}
```

### C.2 — New Core interfaces — `src/RumbleStreamCompanion.Core/Interfaces/`

```csharp
public interface IChatCommand
{
    /// <summary>Canonical command name without prefix, lowercase (e.g. "uptime").</summary>
    string Name { get; }
    /// <summary>One-line help text (used by README and future !help).</summary>
    string Description { get; }
    /// <summary>When true the engine only executes for users whose badges intersect ChatCommands:ModeratorBadges.</summary>
    bool ModOnly { get; }
    /// <summary>Execute; return response text for overlay display, or null/empty for no response.</summary>
    Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken);
}

public interface IChatGameManager
{
    GameStateSnapshot CurrentState { get; }
    Task<bool> StartGameAsync(GameType gameType, string initiator, string? args, CancellationToken cancellationToken);
    Task EndCurrentGameAsync(string reason, CancellationToken cancellationToken);
    Task HandleChatAsync(ChatMessageReceived message, CancellationToken cancellationToken);
    Task SubmitPredictionAsync(string username, int optionNumber, CancellationToken cancellationToken);
    Task<bool> ResolvePredictionAsync(int winningOption, CancellationToken cancellationToken);
    Task OnStreamEndedAsync(CancellationToken cancellationToken);
}
```

`IChatGame` + `GameChatResult` are **Services-internal** (file `src/RumbleStreamCompanion.Services/Chat/Games/IChatGame.cs`, `internal interface`): `GameType Type { get; }`, `GameStateSnapshot GetSnapshot(GamePhase phase, string? message, IReadOnlyList<string>? winners)` helper or equivalent, `GameChatResult HandleChat(ChatMessageReceived message)` where `internal readonly record struct GameChatResult(bool IsWinner, string? Winner)`. Games are synchronous state machines; all async I/O (broadcasting, timers) lives in the manager. Design once, and the manager stays the only component with concurrency concerns.

### C.3 — Interface changes summary (from Sections A & B)

- `IAlertEngine`: `void Evaluate(...)` → `Task EvaluateAsync(StreamEvent, CancellationToken)` (A.1.3).
- `IOverlayHost`: + `BroadcastAlertAsync(AlertAction, ct)` (A.1.4), + `BroadcastCommandResponseAsync`, `BroadcastGameStateAsync`, `BroadcastPollStateAsync`, `BroadcastHypeAsync` (B.6).
- `ISessionStore`: + `GetTimelineSnapshot(int)`, `GetChatSnapshot(int)`, `GetErrorLogSnapshot(int)` (A.4), + `IncrementHype()`, `HypeCount` (B.2.1).
- `SessionStats`: + `CurrentViewers` (A.11.4), + `HypeCount`; `SessionState`: + `CurrentViewers`, + `HypeCount` (+ `CurrentLikes` if B.8.1).

---

## Section D — Overlay & Dashboard Specifications

### D.1 — Existing WS envelope (unchanged)

`{"type": "<string>", "payload": {...}}`, camelCase payloads. Existing types: each `StreamEvent` subclass name (`FollowerAdded`, `ChatMessageReceived`, …) and `DiagnosticToast`. All continue to flow (via `OverlayFanoutService` after A.1).

### D.2 — New WS message schemas (exact)

```jsonc
// AlertTriggered — replaces raw-event listening in alert.html only
{ "type": "AlertTriggered",
  "payload": { "eventType": "RantReceived", "priority": 4, "overlayDurationMs": 8000,
               "event": { /* full camelCased StreamEvent, same shape as raw broadcasts */ } } }

// CommandResponse
{ "type": "CommandResponse",
  "payload": { "command": "uptime", "requestedBy": "Viewer42",
               "text": "Stream has been live for 1h 23m", "occurredAt": "2026-07-06T20:15:00Z" } }

// GameStateChanged — full GameStateSnapshot (C.1), e.g.:
{ "type": "GameStateChanged",
  "payload": { "gameType": "WordScramble", "phase": "Running", "prompt": "Unscramble: MSTRAE",
               "options": [], "tallies": [], "winners": [], "message": null,
               "startedAt": "…", "endsAt": "…",
               "leaderboard": [ { "username": "GamerTag", "points": 30 } ] } }

// PollStateChanged — full PollSnapshot (C.1)
{ "type": "PollStateChanged",
  "payload": { "question": "Next game?", "options": ["Elden Ring","Factorio"],
               "tallies": [12, 7], "totalVotes": 19, "isActive": true, "startedAt": "…" } }

// HypeChanged
{ "type": "HypeChanged", "payload": { "count": 42 } }
```
Enums (`gameType`, `phase`) serialize as strings — the WS serializer must add `JsonStringEnumConverter` (WebSocketHandler's static `JsonSerializerOptions`), matching the REST endpoints' existing behavior.

### D.3 — New overlay page: `wwwroot/overlay/game.html` (7th browser source)

Follow the existing overlay pattern exactly: transparent body, includes `/css/overlay-base.css`, `/js/ws-client.js`, `/js/overlay-base.js`, per-page inline `<style>`, HTML-escape all user strings via the existing throwaway-div helper pattern. Dark-theme accents from the established overlay palette (panel bg `rgba(23,22,20,0.85)`, text `#CDCCCA`, accent teal `#4F98A3`, success `#6DAA45`, gold `#D19900`).

Layout (bottom-center card, hidden when idle):
- **Game card** (`GameStateChanged`): game-type badge (colored: scramble teal, trivia gold, prediction purple `#7A39BB`), prompt text large, countdown bar animating `width` from 100%→0% over `endsAt - now` (CSS transition; recompute on each snapshot; hidden when `endsAt` null), prediction option rows with animated tally bars + counts, winner banner on `phase === "Ended"` (`message` text, `slideInUp` keyframe reused from chat.html), then auto-hide after 8s.
- **Poll card** (`PollStateChanged`): question + option bars with counts and percentages; on `isActive === false` flash the winning bar (gold) and auto-hide after 8s. Poll card stacks above the game card when both are active.
- **Hype chip** (`HypeChanged`): small pill top-right of the card area, `🔥 {count}`, pulse animation (scale keyframe) on each change; hidden until first hype.
- **Mini leaderboard**: top-3 from the latest snapshot's `leaderboard`, small rows under the game card while a game runs.
- **Hydration:** on load and on `_connected`, `fetch('/api/chat/state')` and render current game/poll/hype so a mid-game browser-source refresh recovers instantly.

### D.4 — `chat.html` addition

Render `CommandResponse` as a styled bot line: prefix a `⚡` badge, username = `Companion`, text = `payload.text`, distinct left-border color (accent teal), same cap-30/scroll behavior. One new `WsClient.on("CommandResponse", …)` handler + one CSS class. Do not render Poll/Game messages here (game.html owns those).

### D.5 — Dashboard: new "Chat & Games" panel (`dashboard/index.html` + `dashboard.js`)

Add a collapsible panel (same header/collapse pattern as existing panels) between Goals & Stats and API Health:
- **Status row:** active game type/phase/prompt, poll question, hype count — hydrated from `/api/chat/state`, live-updated from `GameStateChanged`/`PollStateChanged`/`HypeChanged`.
- **Controls:** buttons `Start Scramble`, `Start Trivia`; a small form (question + 2–6 option inputs, add/remove option) with `Start Prediction` and `Start Poll` buttons; `End Game`, `End Poll` buttons; a `Resolve` numeric select + button shown only while a prediction runs. Each posts to the B.7 endpoints; surface errors via the existing `ToastManager`.
- **Leaderboard list:** top `MaxLeaderboardEntries` with points.
- **Recent command responses:** last 10 `CommandResponse` lines (small, muted).

### D.6 — Settings page: two new sections

Add `ChatCommands` and `ChatGames` tabs to `dashboard/settings.html` + `settings.js`, following the existing section pattern (per-section Save/Cancel/status dot, PUT partial patch). Fields per Section E. **Every one of these registration points must be updated — this is where past regressions happened** (the "Alerts"→"AlertRules" bug):
1. `DefaultSettingsProvider` — add `ChatCommands`, `ChatGames` to its section list (names must equal `*Options.SectionName`).
2. `DefaultSettingsProvider.KnownListPaths` — add `ChatCommands:ModeratorBadges`, `ChatCommands:DisabledCommands` (array-typed keys need the empty-array coercion).
3. `SettingsImportService.KnownSectionNames` — add both.
4. `settings.js` — new tab markup + field bindings; `ModeratorBadges`/`DisabledCommands` reuse the existing chip-list control from `Overlay.AllowedOrigins`.
5. No new secrets → `SettingsSecrets.MaskedPaths` unchanged.
---

## Section E — Configuration Reference

### E.1 — New options classes (`src/RumbleStreamCompanion.Core/Configuration/`, matching the existing pattern: `public sealed class`, `public const string SectionName`, get/set props with defaults)

```csharp
public sealed class ChatCommandOptions
{
    public const string SectionName = "ChatCommands";
    public bool Enabled { get; set; } = true;
    public string Prefix { get; set; } = "!";
    public int GlobalCooldownMs { get; set; } = 2000;      // per-command, across all users
    public int PerUserCooldownMs { get; set; } = 10000;    // per (command, user)
    public string[] ModeratorBadges { get; set; } = ["admin", "moderator"];
    public string[] DisabledCommands { get; set; } = [];
}

public sealed class ChatGameOptions
{
    public const string SectionName = "ChatGames";
    public bool Enabled { get; set; } = true;              // gate StartGameAsync + HandleChat when false
    public int RoundSeconds { get; set; } = 60;            // scramble/trivia round length
    public int PointsPerWin { get; set; } = 10;
    public int MaxLeaderboardEntries { get; set; } = 10;
    public string TriviaQuestionsPath { get; set; } = "./content/trivia-questions.json";
    public string ScrambleWordsPath { get; set; } = "./content/scramble-words.json";
}
```
Bind both in Program.cs alongside the existing nine `Configure<T>` calls. If B.8.2 is built, `RumbleApiOptions` gains `bool UseSampleData = false` and `string SampleDataPath = "./samples/api-response-live.json"` (and D.6 checklist applies to nothing — RumbleApi is already a settings section; add the two fields to its settings tab as a "Developer" subgroup).

### E.2 — `appsettings.json` additions (append after "Watchdog"; existing sections unchanged)

```jsonc
"ChatCommands": {
  "Enabled": true,            // master switch for !commands (games still see chat)
  "Prefix": "!",              // command prefix character(s)
  "GlobalCooldownMs": 2000,   // min gap between any two firings of the same command
  "PerUserCooldownMs": 10000, // min gap per user per command
  "ModeratorBadges": [ "admin", "moderator" ],   // badges allowed to run mod-only (sub)commands
  "DisabledCommands": []      // e.g. [ "hype" ] to turn a built-in off
},
"ChatGames": {
  "Enabled": true,
  "RoundSeconds": 60,             // scramble/trivia answer window
  "PointsPerWin": 10,
  "MaxLeaderboardEntries": 10,
  "TriviaQuestionsPath": "./content/trivia-questions.json",
  "ScrambleWordsPath": "./content/scramble-words.json"
}
```

### E.3 — Content file schemas (shipped in `src/RumbleStreamCompanion/content/`)

```jsonc
// trivia-questions.json
{ "questions": [
    { "question": "What year was Rumble founded?", "answer": "2013",
      "acceptableAnswers": [], "category": "Rumble", "difficulty": "medium" }
] }
// scramble-words.json
{ "words": [ "stream", "overlay", "companion" ] }
```
Provider parsing: case-insensitive property names, skip entries with blank question/answer/word (log a count of skipped entries once), min 1 valid entry else fall back to the embedded set (B.5).

---

## Section F — Test Specifications

All in xUnit, no mocking library (hand-rolled fakes, matching existing test style). New fake: `FakeOverlayHost : IOverlayHost` recording all broadcast calls in public lists — put it in `tests/RumbleStreamCompanion.Services.Tests/TestDoubles/` and reuse across suites (check whether an equivalent fake already exists in AlertEngineTests and consolidate).

**tests/RumbleStreamCompanion.Core.Tests/Converters/UnixTimestampDateTimeOffsetConverterTests.cs** (update, A.2): existing scenarios retargeted to `DateTimeOffset`; NEW `Read_NonNullableProperty_NumericTimestamp_Deserializes` — deserialize `{"username":"a","badges":[],"text":"hi","created_on":1714992000}` into `ChatMessage` using `RumbleApiClient`-equivalent options; assert `CreatedOn == FromUnixTimeSeconds(1714992000)`. NEW `FlexibleDecimalConverterTests`: int→decimal, double 4.99→4.99m, string "4.99"→4.99m, null→0m.

**tests/RumbleStreamCompanion.Services.Tests/Chat/ChatCommandEngineTests.cs** — class under test `ChatCommandEngine` (drive it via the broadcaster: construct with a real `EventBroadcaster` fed by a test channel, start, write events, assert on `FakeOverlayHost`; or extract the per-message handler as `internal` `HandleMessageAsync` and test directly — prefer the latter, add `InternalsVisibleTo` already present):
- `Command_WithPrefix_Executes_AndBroadcastsResponse` — `!uptime` with active session → one `CommandResponse` with expected text.
- `Text_WithoutPrefix_Ignored`; `UnknownCommand_Ignored_NoResponse`.
- `PerUserCooldown_Blocks_SecondInvocation` / `GlobalCooldown_Blocks_DifferentUser` / `CooldownExpired_Allows` — use a fake `TimeProvider` (Microsoft.Extensions.TimeProvider.Testing is NOT referenced; hand-roll `FakeTimeProvider : TimeProvider` overriding `GetUtcNow`).
- `NullResponse_DoesNotArmCooldown`.
- `DisabledCommand_Ignored`; `EngineDisabled_IgnoresCommands_ButStillForwardsChatToGames`.
- `ModOnlySubcommand_NonModBadges_Ignored` / `AdminBadge_Allowed` (via `GameCommand`).
- `ThrowingCommand_LoggedAndLoopContinues` — inject a command whose Execute throws; next message still processes.
- `StreamEnded_CallsGameManagerReset`.
- `DuplicateCommandNames_ThrowOnConstruction`.

**tests/RumbleStreamCompanion.Services.Tests/Chat/CommandTests.cs** — `UptimeCommand_Offline_ReturnsOfflineText`, `UptimeCommand_Live_FormatsDuration` (1d 2h 3m case + sub-minute "0m" case), `ViewersCommand_ReportsCurrentAndPeak`, `HypeCommand_IncrementsAndBroadcasts` (assert `HypeChanged` on FakeOverlayHost and store count), `HypeCommand_NoSession_ReturnsZeroLevel_NoIncrement`.

**tests/RumbleStreamCompanion.Services.Tests/Chat/PollServiceTests.cs** — start rejects <2 options / >6 / blank question / double-start; vote accepts valid, rejects out-of-range and inactive; revote replaces (tally moves); end returns correct `WinningOption` incl. tie→lowest; each accepted vote broadcasts `PollStateChanged`; end broadcasts `isActive:false`.

**tests/RumbleStreamCompanion.Services.Tests/Chat/Games/WordScrambleGameTests.cs** — prompt differs from word (except degenerate same-letter words), correct answer any-case/whitespace wins, wrong answer doesn't; **TriviaGameTests** — primary + acceptable answers win case-insensitively, wrong doesn't, reveal message contains answer; **PredictionGameTests** — parses `"Q | a | b"` (and rejects 1 option), revote replaces, resolve returns exactly the users who picked the winner.

**tests/RumbleStreamCompanion.Services.Tests/Chat/Games/ChatGameManagerTests.cs** — `StartGame_BroadcastsRunningSnapshot`; `StartGame_WhileActive_EndsPreviousFirst` (assert two broadcasts in order: Ended for old, Running for new); `CorrectAnswer_AwardsPoints_UpdatesLeaderboard_EndsGame`; `RoundTimeout_EndsGame_RevealsAnswer` (fake TimeProvider + short delay or expose internal timeout trigger); `Prediction_Vote_Resolve_AwardsAllWinners`; `OnStreamEnded_ClearsLeaderboard_EndsGame`; `GamesDisabled_StartReturnsFalse`.

**tests/RumbleStreamCompanion.Services.Tests/AlertEngineTests.cs** (update, A.1.3): convert to `EvaluateAsync`; alerts now assert `BroadcastAlertAsync` (AlertAction payload: eventType/priority/duration) instead of `BroadcastAsync`; cooldown/MinAmountCents/disabled-rule scenarios preserved; delete `EvaluateBatch` tests.

**tests/RumbleStreamCompanion.Services.Tests/SessionStoreTests.cs** (extend): `IncrementHype_NoSession_ReturnsZero`, `IncrementHype_Accumulates_ResetsOnNewSession`, `GetTimelineSnapshot_ReturnsMostRecent_Copy` (mutating store after snapshot doesn't affect it), `Stats_Include_CurrentViewers_And_Hype`, plus a concurrency smoke test: 4 tasks × 1000 `ProcessEvent`/`AddHealthEntry`/`GetCurrentStats` interleaved, assert no exception and final counts add up.

**tests/RumbleStreamCompanion.Integration.Tests/PipelineIntegrationTests.cs** (replaces UnitTest1.cs): build a real channel + `EventBroadcaster` + `OverlayFanoutService` + `AlertEvaluationService` + real `AlertEngine` with one FollowerAdded rule + `FakeOverlayHost` + `NullObsBridge`; start hosted services manually (`StartAsync`), write `FollowerAdded` to the channel, await with timeout; assert FakeOverlayHost saw BOTH the raw `FollowerAdded` broadcast and one `AlertTriggered`; then `StopAsync` cleanly. This test is the regression lock on A.1 — the pipeline can never silently sever again.

**tests/RumbleStreamCompanion.Overlay.Tests/WebSocketHandlerTests.cs** (extend): serializer emits string enums for `GameStateSnapshot`; concurrent broadcast smoke test through the A.5 send-gate (two parallel 100-broadcast loops against a fake socket recording interleaving — assert no overlapping send on one socket, e.g. gate counter never exceeds 1).

---

## Section G — README Content

The README is 482 lines and mostly accurate — do NOT rewrite it wholesale. Apply these surgical changes:

1. **Version header** → `0.5 (Chat & Games Edition)`; remove the stale "212 tests" claim (state the real count after Section I verification, or drop the number).
2. **Configuration Reference — fix stale fields:** `Polling` section documents `PollIntervalLiveSeconds`/`PollIntervalOfflineSeconds` → actual keys are `LiveIntervalSeconds`, `OfflineIntervalSeconds`, `ViewerSampleEveryNthPoll`. `AlertRules` documents `DefaultDisplaySeconds`/`RantDisplaySeconds`/`SubscriberDisplaySeconds` → actual schema is the per-rule list (`EventType`, `Enabled`, `Priority`, `CooldownMs`, `OverlayDurationMs`, `MinAmountCents`, `ObsActions` as `"Action:Target"`). Remove the `Overlay.BindAddress` row (A.6): the server always binds `127.0.0.1`.
3. **Add Configuration Reference subsections** for `ChatCommands` and `ChatGames` (all keys from E.2 with one-line explanations).
4. **Endpoints table:** add `/api/chat/*` (B.7), `/api/settings/*` (they exist but were never documented), `/api/overlay/state` (if B.8.1), and the new `/overlay/game` browser source. Note both extensionless and `.html` URL forms now work (A.7).
5. **New top-level section "Chat Commands"** (after "OBS WebSocket Integration"): explain the read-only-API constraint in one sentence ("Rumble's API doesn't allow apps to post chat messages, so responses appear on your overlays and dashboard, not in Rumble chat"); table of the six commands (name, who can use it, what it does — from B.2, `!game` subcommands listed); cooldown behavior; how to disable commands.
6. **New top-level section "Chat Games"** with three subsections (Word Scramble, Trivia, Prediction): how each starts (`!game …` by mods or the dashboard panel), how viewers play (`answer in chat` / `!predict N`), scoring/leaderboard (reset each stream), the poll feature (`!poll N`, dashboard start/end).
7. **Trivia question guide** (subsection of Chat Games): where the file lives (`content/trivia-questions.json`, configurable via `ChatGames.TriviaQuestionsPath`), full JSON schema from E.3 with a 3-question worked example, the fields' meanings (`answer` vs `acceptableAnswers` — exact-match case-insensitive, so include common alternate spellings; `category`/`difficulty` informational), fail-soft behavior (bad file → built-in questions + a logged warning), and a tip to keep answers to 1–2 words for chat-typability. Same pattern briefly for `scramble-words.json`.
8. **Features section:** add the chat/games bullets; overlay count 6 → 7.
9. **OBS setup (Step 7):** add the `game` overlay to the URL list.
10. If B.8.2 is built: a short "Demo mode" note in Development (set `RumbleApi.UseSampleData: true` to drive all overlays with synthetic data).

---

## Section H — Execution Order

Work on `master` (per repo convention). One commit per phase minimum, conventional-commit style (`fix:`, `feat:`, `test:`, `docs:`). **Gate at every phase: `dotnet build RumbleStreamCompanion.slnx` → 0 errors / 0 warnings (TreatWarningsAsErrors is on), `dotnet test` → all green.** Do not proceed past a red gate.

- **Phase 1 — Baseline (no implementation until this is confirmed):** run build + full test suite; confirm 0/0 and 295 passing. Add `.gitattributes` (A.10), `git add --renormalize .`, verify `git diff -w HEAD` shows nothing content-level, commit (`chore: normalize line endings via .gitattributes`). This absorbs the current 25-file whitespace churn.
- **Phase 2 — Reconnect the pipeline (A.1) + integration lock:** consumer services, AlertEngine async rework, `BroadcastAlertAsync`, `alert.html` switch, DI ordering, `Unsubscribe` fix, updated AlertEngineTests, new `PipelineIntegrationTests`.
- **Phase 3 — Correctness fixes:** A.2 (converter + regression test), A.3 (decimal), A.4 (SessionStore lock + snapshots + endpoint/report rewrites), A.5 (WS send gate + test), A.6 (127.0.0.1 + `/ws` origin check), A.7 (rewrites), A.8 (dead stubs), A.11 (1–4).
- **Phase 4 — Project hygiene:** A.9 (`.Obs` relocation). Gate: all existing tests pass **unmodified** except csproj references.
- **Phase 5 — Chat commands:** E.1 options + E.2 config + D.6 settings wiring; B.1 engine; B.2 commands (+ hype store support); B.3 PollService; B.6 `IOverlayHost` additions; Section F command/poll/session tests.
- **Phase 6 — Chat games:** B.4 manager + three games; B.5 providers + starter content files (+ installer check); game/manager tests.
- **Phase 7 — Surfaces:** D.3 `game.html`; D.4 chat bot-lines; D.5 dashboard panel; B.7 REST endpoints; Overlay.Tests additions.
- **Phase 8 — Bonuses + docs + done:** B.8.1 hydration, B.8.2 demo mode, B.8.3 ticker hype; Section G README; run the full Section I checklist; final commit.

---

## Section I — Definition of Done

- [ ] `dotnet build RumbleStreamCompanion.slnx`: 0 errors, 0 warnings, .NET 10.
- [ ] `dotnet test`: every test green (expect ~360+ total after additions); no skipped tests.
- [ ] All services (including `OverlayFanoutService`, `AlertEvaluationService`, `ChatCommandEngine`, `ChatGameManager`, `PollService`, providers, all six `IChatCommand`s) registered in `Program.cs` with the lifetimes specified; consumer hosted services registered before `EventBroadcaster`.
- [ ] App starts with no API key configured: logs the single pause warning, serves everything, no crash. With `UseSampleData: true` (if built): overlays visibly receive events.
- [ ] **Pipeline verified end-to-end:** `PipelineIntegrationTests` proves channel → broadcaster → overlay broadcast + alert dispatch. This is the checklist item that was falsely assumed done before — verify it by test, not by reading code.
- [ ] All 7 overlay routes serve HTML at both `/overlay/name` and `/overlay/name.html`; `/dashboard` serves the dashboard; `/ws` accepts connections (and rejects a forged non-loopback `Origin` with 403).
- [ ] Server binds `http://127.0.0.1:<port>` explicitly; `netstat`/log line confirms no `0.0.0.0`.
- [ ] With OBS not running and `Obs.Enabled: true`: app runs, alerts still broadcast, OBS actions silently skip (existing behavior preserved).
- [ ] `!uptime`, `!viewers`, `!hype`, `!poll`, `!predict`, `!game` all function (unit tests + demo-mode/manual check); cooldowns enforced; mod gating enforced; unknown commands silent.
- [ ] Word Scramble, Trivia, and Prediction each playable start-to-finish from both chat and dashboard; starting a new game cleanly ends the old one; leaderboard accumulates and resets on stream end.
- [ ] `appsettings.json` contains `ChatCommands` + `ChatGames` with the E.2 defaults; both editable and persistable via the settings page (verify a save round-trips into `%APPDATA%\RumbleStreamCompanion\user-settings.json`); settings export excludes secrets; import preserves them.
- [ ] `content/trivia-questions.json` (≥20 questions) and `content/scramble-words.json` (≥50 words) ship and copy to output; deleting them still leaves games playable (embedded fallback).
- [ ] README updated per Section G, including the trivia question guide; every documented URL and config key verified against the running app.
- [ ] Grep the repo and a captured log/WS session for the API key value: appears only in `user-settings.json`/`appsettings.json` and outbound request construction — never in logs, HTML, WS payloads, or reports. `stream_key` redaction still active.
- [ ] No `Console.WriteLine` in any service class; every new async method takes a `CancellationToken`.
- [ ] Working tree clean; one descriptive conventional commit per phase.

— End of brief. Build exactly this.
