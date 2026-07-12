# Rumble Stream Companion

A standalone local application for Rumble content creators. It polls the Rumble Live Stream API, tracks live events in memory for the duration of a stream session, presents real-time data through OBS-compatible browser-source overlays, and produces structured session reports.

- **Platform:** .NET 10 / C#
- **Target:** Windows
- **Host:** ASP.NET Core minimal API
- **Version:** 0.6 (Chat & Games Edition)

---

## Quick Start Guide

This section walks you through everything you need to install and run the app on a Windows machine — no programming experience required.

### Step 1 — Install .NET 10 SDK

The app is built on Microsoft .NET 10. You need to install the SDK (Software Development Kit) before you can run it.

1. Open your web browser and go to the .NET 10 download page:
   **https://dotnet.microsoft.com/en-us/download/dotnet/10.0**
2. Under the **SDK** column, click the **Windows x64** installer link (the file will be named something like `dotnet-sdk-10.x.xxx-win-x64.exe`).
3. Run the downloaded installer and click **Install**. If Windows asks "Do you want to allow this app to make changes to your device?" click **Yes**.
4. When the installer finishes, click **Close**.
5. To verify it installed correctly, open **Windows Terminal** or **PowerShell** (press the Windows key, type `terminal` or `powershell`, and press Enter), then type:

       dotnet --version

   You should see a version number starting with `10.` — that means it worked.

### Step 2 — Download the App

Download the project from GitLab:

1. Go to the repository page: **https://gitlab.com/TastySnak/RumbleStreamCompanion**
2. Click the blue **Code** button near the top-right.
3. Select **Download ZIP** (under "Download source code").
4. Extract the ZIP file to a folder you'll remember, for example `F:\Projects\RumbleStreamCompanion`.

If you have Git installed, you can alternatively open a terminal and run:

    git clone https://gitlab.com/TastySnak/RumbleStreamCompanion.git

### Step 3 — Get Your Rumble API Key

The app needs your Rumble Live Stream API key to read your stream data.

1. Log in to your Rumble account at **https://rumble.com**.
2. Click your **profile icon** in the top-right corner.
3. Select **Account Options** from the dropdown menu.
4. In the left sidebar, scroll down and find **Live Streaming**. Click the dropdown arrow to expand it.
5. Click **Streaming API**.
6. Click the **Generate** button to create a new API key (or **Reset** if you already have one and need a fresh key).
7. **Copy** the API key that appears — you'll paste it into the app's settings in the next step.

### Step 4 — Configure the App

1. Open the project folder you extracted earlier.
2. Navigate to `src\RumbleStreamCompanion\`.
3. Open `appsettings.json` with any text editor (right-click the file, select **Open with**, choose **Notepad** or any editor you prefer).
4. Find the line that says `"ApiKey": ""` near the top and paste your Rumble API key between the quotes. For example:

       "ApiKey": "your-actual-api-key-goes-here"

5. Save and close the file.

Everything else in `appsettings.json` has sensible defaults and can be left as-is for your first run. See the Configuration Reference section below if you want to customize later.

### Step 5 — Build and Run

1. Open **Windows Terminal** or **PowerShell**.
2. Navigate to your project folder. For example, if you extracted to `F:\Projects\RumbleStreamCompanion`, type:

       cd F:\Projects\RumbleStreamCompanion

3. Build the app (this compiles the code and downloads any required packages):

       dotnet build

   Wait for it to finish. You should see **Build succeeded** with **0 Error(s)** at the end.

4. Start the app:

       dotnet run --project src/RumbleStreamCompanion

5. You should see console output that includes the URL the app is listening on. By default, this is **http://localhost:19850**.

### Step 6 — Open the Dashboard

With the app running, open your web browser and go to:

**http://localhost:19850/dashboard/index.html**

This is your operator dashboard. Before you go live on Rumble, it will show default/empty panels. Once you start streaming on Rumble, the app automatically detects your stream and begins populating data in real time: viewer counts, chat messages, new followers, subscribers, rants, and more.

You can also check these endpoints to verify everything is working:

| URL | What It Shows |
|-----|---------------|
| http://localhost:19850/health | Simple health check — should show `"healthy"` |
| http://localhost:19850/api/diagnostics | Detailed diagnostics snapshot (JSON) |

### Step 7 — Add Overlays to OBS (Optional)

If you use OBS Studio, you can add the app's overlays as browser sources so your viewers see live alerts and stats on screen.

For each overlay you want to use:

1. In OBS, click the **+** button under **Sources**.
2. Select **Browser**.
3. Give it a name (e.g., "Follower Alerts") and click **OK**.
4. In the **URL** field, enter the overlay address from the table below.
5. Set the **Width** and **Height** as recommended.
6. Click **OK**.

| Overlay | URL | Recommended Size | What It Shows |
|---------|-----|-----------------|---------------|
| Alerts | http://localhost:19850/overlay/alert | 800 x 200 | Pop-up alerts for new followers, subs, rants |
| Latest Events | http://localhost:19850/overlay/latest | 400 x 300 | Most recent follower, subscriber, rant |
| Live Stats | http://localhost:19850/overlay/stats | 400 x 200 | Viewer count, likes, stream duration |
| Goals | http://localhost:19850/overlay/goals | 400 x 300 | Progress bars for follower/subscriber goals |
| Chat | http://localhost:19850/overlay/chat | 400 x 600 | Recent chat messages, rants, and command responses |
| Ticker | http://localhost:19850/overlay/ticker | 800 x 50 | Scrolling recent events |
| Games | http://localhost:19850/overlay/game | 480 x 400 | Chat games, polls, hype meter, and leaderboard |

Both the extensionless (`/overlay/alert`) and `.html` (`/overlay/alert.html`) URL forms work.

Position and resize each source on your OBS canvas wherever you'd like them to appear on stream.

**Important:** The app must be running before you go live for the overlays to work. Start the app first, then begin your stream on Rumble.

### Step 8 — Stopping the App

When you're done streaming, press **Ctrl+C** in the terminal window where the app is running. The app will:

- Detect that the stream has ended (if it hasn't already)
- Save a session report to the `./reports/` folder (Markdown + JSON format)
- Shut down gracefully

---

## OBS WebSocket Integration (Optional)

If you want the app to control OBS directly (e.g., switching scenes or toggling sources when alerts fire), you can enable the OBS WebSocket bridge.

### Prerequisites

- OBS Studio 28+ (includes the WebSocket server built-in)
- The OBS WebSocket server must be enabled in OBS

### Enable in OBS

1. Open OBS Studio.
2. Go to **Tools** → **WebSocket Server Settings**.
3. Check **Enable WebSocket server**.
4. Note the **Server Port** (default is 4455).
5. If you set a **Server Password**, you'll need it for the app config.

### Enable in the App

Open `appsettings.json` and update the `Obs` section:

    "Obs": {
      "Enabled": true,
      "Host": "localhost",
      "Port": 4455,
      "Password": "your-obs-password-here"
    }

Set `"Enabled"` to `true` and fill in the password if you set one in OBS. Restart the app for changes to take effect.

---

## Configuration Reference

All settings live in `appsettings.json` in the `src\RumbleStreamCompanion\` folder. Here's what each section controls:

### RumbleApi

| Setting | Default | What It Does |
|---------|---------|-------------|
| ApiKey | (empty) | Your Rumble Live Stream API key. Required for the app to work. |
| BaseUrl | https://rumble.com/-livestream-api/get-data | The Rumble API endpoint. You should not need to change this. |
| TimeoutSeconds | 5 | HTTP request timeout for each poll. |
| UseSampleData | false | Developer/demo mode — drive every overlay, alert, command, and game with synthetic data instead of polling Rumble (see **Demo mode** below). |

### Overlay

The server always binds `127.0.0.1` (loopback). The optional `BindTailnet`/`TailnetAddress`
settings additionally expose the external overlay API on a Tailscale address (with mandatory
`ExternalApiToken` + `WebSocketToken`) — this is for the ecosystem's `obs_overlay` sink and is
off for a normal single-machine setup.

| Setting | Default | What It Does |
|---------|---------|-------------|
| Port | 19850 | The port number the app listens on. Change this only if another application is already using port 19850. |
| AllowedOrigins | ["http://localhost:19850"] | Origins permitted to open the overlay WebSocket. A missing Origin header (OBS browser sources) is always accepted; loopback origins always work. |

### Obs

| Setting | Default | What It Does |
|---------|---------|-------------|
| Enabled | false | Set to `true` to connect to OBS WebSocket for direct scene/source control. |
| Host | localhost | The address of your OBS instance. Leave as `localhost` if OBS is on the same machine. |
| Port | 4455 | The OBS WebSocket server port. Must match what's configured in OBS. |
| Password | (empty) | The OBS WebSocket server password, if you set one. |

### Report

| Setting | Default | What It Does |
|---------|---------|-------------|
| OutputDirectory | ./reports | Where session reports are saved. Relative to the app's working directory. |
| Format | json+markdown | Report output format. Generates both a `.json` and a `.md` file per session. |
| AutoSaveOnStreamEnd | true | Automatically save a report when the app detects your stream has ended. |

### Session

| Setting | Default | What It Does |
|---------|---------|-------------|
| ViewerSampleIntervalSeconds | 30 | How often (in seconds) the app records a viewer count snapshot for charting. |

### SchemaMonitor

| Setting | Default | What It Does |
|---------|---------|-------------|
| SnapshotDirectory | ./api-snapshots | Where API schema snapshots are saved for drift detection. |

### AlertRules

`AlertRules.Rules` is a **list** of rule objects (edit them in the settings page's Alerts tab).
Each rule has: `EventType` (e.g. `RantReceived`), `Enabled`, `Priority`, `CooldownMs`,
`OverlayDurationMs`, `MinAmountCents` (rant threshold, optional), and `ObsActions` — a list of
`"Action:Target"` strings. The alert overlay is driven entirely by these rules (priority and
duration come from here, not the overlay page).

### Watchdog

| Setting | Default | What It Does |
|---------|---------|-------------|
| IntervalSeconds | 10 | How often the watchdog runs its health checks. |
| StalePollThresholdSeconds | 15 | Seconds since the last successful poll before a staleness warning fires. |
| ConsecutiveFailureThreshold | 3 | How many consecutive poll failures before an escalated warning is emitted. |

### Polling

| Setting | Default | What It Does |
|---------|---------|-------------|
| LiveIntervalSeconds | 4 | How often the app polls Rumble while you're live. |
| OfflineIntervalSeconds | 15 | How often the app polls when you're not live. |
| ViewerSampleEveryNthPoll | 8 | Record a viewer-count snapshot every Nth poll (for charting/averages). |

### ChatCommands

| Setting | Default | What It Does |
|---------|---------|-------------|
| Enabled | true | Master switch for `!commands`. Games still see chat when this is off. |
| Prefix | ! | The character(s) that begin a command. |
| GlobalCooldownMs | 2000 | Minimum gap between any two firings of the same command. |
| PerUserCooldownMs | 10000 | Minimum gap per user per command. |
| ModeratorBadges | ["admin","moderator"] | Badges allowed to run mod-only game subcommands. |
| DisabledCommands | [] | Built-in command names to turn off, e.g. `["hype"]`. |

### ChatGames

| Setting | Default | What It Does |
|---------|---------|-------------|
| Enabled | true | Enables the chat games (scramble/trivia/prediction). |
| RoundSeconds | 60 | Scramble/trivia answer window. |
| PointsPerWin | 10 | Points awarded to a winner. |
| MaxLeaderboardEntries | 10 | How many leaderboard rows to keep/show. |
| TriviaQuestionsPath | ./content/trivia-questions.json | Trivia content file (see the Chat Games section). |
| ScrambleWordsPath | ./content/scramble-words.json | Scramble word list. |

---

## Chat Commands

Rumble's API doesn't allow apps to post chat messages, so command responses appear on your
overlays and dashboard (the Chat and Games overlays), **not** in Rumble chat.

| Command | Who | What it does |
|---------|-----|--------------|
| `!uptime` | anyone | Shows how long the stream has been live. |
| `!viewers` | anyone | Shows the current and peak viewer counts. |
| `!hype` | anyone | Adds to the hype meter and shows the new level. |
| `!poll <n>` | anyone | Votes for option *n* in the active poll (`!poll` alone shows standings). |
| `!predict <n>` | anyone | Votes for option *n* in the active prediction. |
| `!game` | anyone / mods | Shows game status. Mods can run: `!game scramble`, `!game trivia`, `!game predict <question> \| <a> \| <b>`, `!game resolve <n>`, `!game end`. |

Commands have a global cooldown (default 2s) and a per-user cooldown (default 10s). Unknown
commands are ignored silently. Mod-only subcommands require a badge listed in
`ChatCommands.ModeratorBadges`. Disable any built-in via `ChatCommands.DisabledCommands`, or
turn the whole system off with `ChatCommands.Enabled: false` (games still see chat).

## Chat Games

Three mini-games with a per-stream leaderboard (points reset when the stream ends). Start them
as a mod with `!game …`, or from the dashboard's **Chat & Games** panel.

- **Word Scramble** — the app scrambles a word; the first viewer to type it (any case) wins.
- **Trivia** — a question is posed; the first correct answer in chat wins.
- **Prediction** — a mod poses a question with 2–6 options; viewers vote with `!predict <n>`;
  the mod resolves it with `!game resolve <n>`, awarding points to everyone who picked the winner.

There's also a lightweight **poll** (streamer-driven Q&A voting, no points): start it from the
dashboard, viewers vote with `!poll <n>`, and it can run alongside a game.

### Trivia question guide

Trivia questions live in `content/trivia-questions.json` (configurable via
`ChatGames.TriviaQuestionsPath`). Schema:

```json
{
  "questions": [
    { "question": "What year was Rumble founded?", "answer": "2013",
      "acceptableAnswers": [], "category": "Rumble", "difficulty": "medium" },
    { "question": "What planet is known as the Red Planet?", "answer": "Mars",
      "acceptableAnswers": [], "category": "Science", "difficulty": "easy" },
    { "question": "What does GG stand for in gaming?", "answer": "Good Game",
      "acceptableAnswers": ["gg"], "category": "Gaming", "difficulty": "easy" }
  ]
}
```

- `answer` is the primary answer; `acceptableAnswers` are alternates. Matching is exact but
  case-insensitive, so include common alternate spellings there.
- `category` and `difficulty` are informational only.
- Keep answers to 1–2 words so they're easy to type in chat.
- Bad or missing file → the app logs one warning and falls back to a small built-in set, so
  games always work. `scramble-words.json` works the same way: `{ "words": ["stream", …] }`.

## Demo mode

Set `RumbleApi.UseSampleData: true` (or run with `RumbleApi__UseSampleData=true`) to drive
every overlay, alert, command, and game with synthetic data from `samples/` — no live stream
required. Useful for laying out your OBS scene. Turn it off for real streams.

---

## Troubleshooting

### "dotnet" is not recognized as a command

The .NET SDK wasn't installed correctly or your terminal was open before installation. Close and reopen your terminal, then try `dotnet --version` again. If it still doesn't work, reinstall the .NET 10 SDK from https://dotnet.microsoft.com/en-us/download/dotnet/10.0.

### Build fails with errors

Make sure you're running `dotnet build` from the root project folder (the one containing `RumbleStreamCompanion.sln`), not from a subfolder.

### "Address already in use" or port conflict

Another application is using port 19850. Either close that application, or change the port in `appsettings.json` under `Overlay` → `Port` to a different number (e.g., 19851). Remember to update your OBS browser source URLs if you change the port.

### Dashboard shows no data when I'm live

- Double-check that your API key in `appsettings.json` is correct — it should be the key from Rumble's Streaming API page, not your stream key.
- Make sure you saved `appsettings.json` after editing.
- Restart the app after making config changes.
- Check the terminal output for error messages — the app logs warnings when the API key is invalid or the API is unreachable.

### Overlays don't appear in OBS

- Make sure the app is running before you open OBS or refresh the browser sources.
- Verify the URL in your OBS browser source matches exactly (including the port number).
- Try opening the overlay URL directly in your web browser first to confirm it loads.
- In OBS, right-click the browser source and select **Refresh cache of current page**.

### OBS WebSocket won't connect

- Verify that OBS WebSocket server is enabled in OBS (Tools → WebSocket Server Settings).
- Make sure the port and password in `appsettings.json` match your OBS settings.
- Check that `"Enabled": true` is set in the `Obs` section.

### Reports aren't being saved

- Ensure the `./reports/` folder exists, or let the app create it automatically.
- Reports are saved when a stream ends or when you press Ctrl+C. If you kill the terminal window directly (clicking the X button), the graceful shutdown may not run.

---

## Features

### Core Functionality
- **Real-time API Polling** — Polls Rumble Live Stream API at configurable intervals (4s live, 15s offline)
- **Event Tracking** — Detects and deduplicates followers, subscribers, gifted subs, rants, and chat messages
- **OBS-Compatible Overlays** — Browser-source ready HTML overlays via WebSocket push
- **Operator Dashboard** — Real-time control panel with stats, goals, and diagnostics
- **Session Reports** — Auto-generated Markdown + JSON reports saved to `./reports/`
- **Schema Drift Detection** — Monitors API changes and alerts on unexpected field changes
- **Stream Health Watchdog** — Monitors polling reliability and alerts on connection issues
- **Chat Commands** — `!uptime`, `!viewers`, `!hype`, `!poll`, `!predict`, `!game` (responses on your overlays, since Rumble's API is read-only)
- **Chat Games** — Word Scramble, Trivia, and Prediction mini-games with a per-stream leaderboard, plus streamer polls
- **Demo Mode** — Drive every overlay/alert/command/game with synthetic data (no live stream needed)

### Overlay Types (8 Built-in)

| Overlay | Description |
|---------|-------------|
| `alert.html` | New follower / sub / rant pop-up alerts |
| `latest.html` | Latest follower, subscriber, rant summary |
| `stats.html` | Live stats panel (viewers, likes, stream duration) |
| `goals.html` | Progress bars for follower/subscriber goals |
| `chat.html` | Recent chat messages, rants, and command responses |
| `ticker.html` | Scrolling recent events (incl. hype milestones) |
| `game.html` | Chat games, polls, hype meter, and leaderboard |
| `external.html` | Templated cards pushed by the ecosystem `obs_overlay` sink (see below) |

### Diagnostics System

Real-time visibility into API health with:
- **Toast Notifications** — Floating alerts for critical issues
- **API Health Panel** — Poll reliability, error breakdown, per-feature availability
- **Schema Drift Log** — Tracks unexpected API changes
- **Notable Incidents** — Automatic detection of connection issues

### Alert Rules (Configurable)

| Event | Default Action |
|-------|----------------|
| New follower | Show follower-alert overlay for 6 seconds |
| New subscriber | Show subscriber-alert overlay for 8 seconds |
| New gifted sub | Show gifted-sub overlay for 8 seconds |
| Rant received | Show rant-alert overlay for 10 seconds |
| Milestone reached | Show milestone overlay for 6 seconds |
| Chat mention | Optional flash/border alert |

---

## Endpoints

| URL | Purpose |
|-----|---------|
| `/overlay/stats` | Live stats panel (viewers, likes, duration) |
| `/overlay/latest` | Latest follower, subscriber, rant summary |
| `/overlay/goals` | Goal progress bars |
| `/overlay/chat` | Recent chat + rants |
| `/overlay/ticker` | Scrolling events |
| `/overlay/alert` | Alert pop-ups |
| `/overlay/game` | Chat games, polls, hype, leaderboard |
| `/dashboard` (or `/dashboard/index.html`) | Operator control dashboard |
| `/dashboard/settings` | Settings editor |
| `/api/diagnostics` | JSON endpoint for current API health |
| `/api/dashboard/stats` · `/api/dashboard/events` | Dashboard statistics / events JSON |
| `/api/chat/state` | Game + poll + hype + leaderboard hydration |
| `/api/chat/poll/{start,end}` · `/api/chat/game/{start,end,resolve}` | Dashboard game/poll controls |
| `/api/overlay/state` | Overlay counter hydration (viewers, followers, rants, …) |
| `/api/settings` (+ `/validate`, `/export`, `/import/*`, `/reset`) | Settings API used by the settings page |
| `/api/golive` | Emits the go-live intent signal (dashboard button / `Ctrl+G`) |
| `/api/external/overlay` | Bearer-authed external overlay push (ecosystem `obs_overlay` sink) |
| `/ws` | WebSocket for real-time event push (non-loopback needs `?token=` when tailnet binding is on) |
| `/health` | Simple health check |

Both extensionless (`/overlay/alert`) and `.html` (`/overlay/alert.html`) overlay URLs work.

---

## Architecture

### Project Structure

    RumbleStreamCompanion.sln
    ├── src/
    │   ├── RumbleStreamCompanion/          — Main executable (ASP.NET Core host)
    │   ├── RumbleStreamCompanion.Core/     — Models, interfaces, configuration
    │   ├── RumbleStreamCompanion.Services/ — Business logic (polling, diffing, alerts)
    │   ├── RumbleStreamCompanion.Overlay/  — HTTP server, WebSocket, dashboard
    │   └── RumbleStreamCompanion.Obs/      — OBS WebSocket bridge (optional)
    ├── test/
    │   ├── Core.Tests/
    │   ├── Services.Tests/
    │   ├── Overlay.Tests/
    │   └── Obs.Tests/
    └── artifacts/                          — Build output

### Key Services

| Service | Purpose |
|---------|---------|
| `RumbleApiClient` | HTTP polling + deserialization + stream_key redaction |
| `EventDiffService` | Snapshot diff + composite-key dedup + event emission |
| `SessionStore` | In-memory session state + viewer sampling + error log |
| `AlertEngine` | Rule evaluation + OBS actions + overlay pushes |
| `OverlayHost` | HTTP endpoints + WebSocket fan-out |
| `SchemaMonitorService` | Fingerprinting + drift detection + snapshots |
| `ObsBridge` | Optional OBS WebSocket integration |
| `StreamHealthWatchdog` | Periodic health checks + failure detection |
| `PollHealthTracker` | Thread-safe poll outcome tracking |

### Event Types and Deduplication

Events use composite keys for deduplication:

| Event Type | Composite Key |
|------------|---------------|
| Followers | `(username, followed_on)` |
| Subscribers | `(username, subscribed_on)` |
| Gifted subs | `(purchased_by, video_id, total_gifts)` |
| Rants | `(user_id, sent_at, amount_dollars)` |
| Chat messages | `(user_id, sent_at, message)` |

### Project Dependencies

    RumbleStreamCompanion (exe)
    ├── Core (lib)
    ├── Services (lib) → Core
    ├── Overlay (lib) → Core, Services
    └── Obs (lib) → Core

---

## Schema Drift Detection

The app monitors the Rumble API for unexpected changes:

1. **Fingerprint Generation** — Maps all JSON paths and value types
2. **Baseline Comparison** — Detects added/removed/changed fields
3. **Silent Capture** — Uses `[JsonExtensionData]` to prevent deserialization failures
4. **Drift Reporting** — Emits `ApiSchemaDriftDetected` events with details

---

## Development

### Requirements
- .NET 10 SDK
- Windows (target platform)
- OBS Studio (optional, for WebSocket integration)

### Build, Test, Run

Restore dependencies and build:

    dotnet restore
    dotnet build

Run the test suite:

    dotnet test

Start the application:

    dotnet run --project src/RumbleStreamCompanion

---

## Roadmap

### V1 — Core (Current)
- Rumble API polling + EventDiffService
- Normalized event model
- In-memory SessionStore
- OverlayHost with 6 browser-source overlays
- ObsBridge (optional)
- AlertEngine with 8 built-in rules
- Session reports (Markdown + JSON)
- Schema drift detection
- Diagnostics dashboard
- Stream health watchdog

### V1.5 — Raid Assist
- Discord bot integration
- Heuristic Rumble live-status checking
- Raid candidate deduplication + expiry
- `/raid` command preparation

### V2 — Scale
- MCP tool layer (`/mcp` endpoint)
- Multi-server Discord support
- Persistent SQLite session history
- Historical analytics across sessions
- Multi-channel support
- AI-assisted session summaries

---

## Documentation

For detailed specifications, see:
- `Documents/rumble_stream_companion_v1_spec.pdf` — Functional specification
- `Documents/rumble_stream_companion_project_structure.pdf` — Project structure

---

## License

[Add license information]

---

## Acknowledgments

Built for Rumble content creators to enhance their streaming experience with real-time insights and professional overlays.
