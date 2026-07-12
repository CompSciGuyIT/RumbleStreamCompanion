using System.Runtime.InteropServices;
using System.Threading.Channels;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Obs;
using RumbleStreamCompanion.Overlay;
using RumbleStreamCompanion.Services;
using RumbleStreamCompanion.Services.Chat;
using RumbleStreamCompanion.Services.Chat.Commands;
using RumbleStreamCompanion.Services.Chat.Games;
using RumbleStreamCompanion.Services.EventBus;
using RumbleStreamCompanion.Services.Polling;
using RumbleStreamCompanion.Api;
using RumbleStreamCompanion.Services.UserSettings;


// ── Builder ─────────────────────────────────────────────────────────────

var builder = WebApplication.CreateBuilder(args);

// Layer user-settings.json on top of appsettings.json so user overrides win.
var userSettingsDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
    "RumbleStreamCompanion");
Directory.CreateDirectory(userSettingsDir);
var userSettingsPath = Path.Combine(userSettingsDir, "user-settings.json");

builder.Configuration.AddJsonFile(
    userSettingsPath,
    optional: true,
    reloadOnChange: true);

// ── Configuration binding ───────────────────────────────────────────────

builder.Services.Configure<RumbleApiOptions>(
    builder.Configuration.GetSection(RumbleApiOptions.SectionName));

builder.Services.Configure<PollingOptions>(
    builder.Configuration.GetSection(PollingOptions.SectionName));

builder.Services.Configure<OverlayOptions>(
    builder.Configuration.GetSection(OverlayOptions.SectionName));

builder.Services.Configure<ObsOptions>(
    builder.Configuration.GetSection(ObsOptions.SectionName));

builder.Services.Configure<AlertRuleOptions>(
    builder.Configuration.GetSection(AlertRuleOptions.SectionName));

builder.Services.Configure<ReportOptions>(
    builder.Configuration.GetSection(ReportOptions.SectionName));

builder.Services.Configure<RumbleStreamCompanion.Core.Configuration.SessionOptions>(
builder.Configuration.GetSection(RumbleStreamCompanion.Core.Configuration.SessionOptions.SectionName));

builder.Services.Configure<SchemaMonitorOptions>(
    builder.Configuration.GetSection(SchemaMonitorOptions.SectionName));

builder.Services.Configure<WatchdogOptions>(
    builder.Configuration.GetSection(WatchdogOptions.SectionName));

builder.Services.Configure<ForwarderOptions>(
    builder.Configuration.GetSection(ForwarderOptions.SectionName));

builder.Services.Configure<ChatCommandOptions>(
    builder.Configuration.GetSection(ChatCommandOptions.SectionName));

builder.Services.Configure<ChatGameOptions>(
    builder.Configuration.GetSection(ChatGameOptions.SectionName));

// ── DPAPI decryption hooks (contracts §6) ──────────────────────────────
// PostConfigure runs after config binding. If a secret value is DPAPI-encrypted
// (prefixed "dpapi:"), decrypt it transparently so consuming code reads plaintext.
// Env-var overrides arrive as plaintext and pass through unchanged.
#pragma warning disable CA1416 // Validate platform compatibility — guarded by RuntimeInformation check
if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
{
    builder.Services.PostConfigure<RumbleApiOptions>(o =>
    {
        o.ApiKey = DpapiSecretStore.DecryptOrPassthrough(o.ApiKey);
    });
    builder.Services.PostConfigure<ObsOptions>(o =>
    {
        o.Password = DpapiSecretStore.DecryptOrPassthrough(o.Password);
    });
    builder.Services.PostConfigure<OverlayOptions>(o =>
    {
        o.ExternalApiToken = DpapiSecretStore.DecryptOrPassthrough(o.ExternalApiToken);
        o.WebSocketToken = DpapiSecretStore.DecryptOrPassthrough(o.WebSocketToken);
    });
    builder.Services.PostConfigure<ForwarderOptions>(o =>
    {
        o.SentinelBearerToken = DpapiSecretStore.DecryptOrPassthrough(o.SentinelBearerToken);
    });
}
#pragma warning restore CA1416

// ── Event bus (Channel<StreamEvent>) ────────────────────────────────────

var eventChannel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
{
    SingleWriter = false,
    SingleReader = true
});

builder.Services.AddSingleton(eventChannel);
builder.Services.AddSingleton(eventChannel.Reader);
builder.Services.AddSingleton(eventChannel.Writer);
builder.Services.AddSingleton<IUserSettingsStore, UserSettingsStore>();
builder.Services.AddSingleton<IDefaultSettingsProvider, DefaultSettingsProvider>();
builder.Services.AddSingleton<ISettingsValidator, SettingsValidator>();
builder.Services.AddSingleton<IObsValidator, ObsValidator>();
builder.Services.AddSingleton<ISettingsExportService, SettingsExportService>();
builder.Services.AddSingleton<ISettingsImportService, SettingsImportService>();

// rumble.com sits behind Cloudflare bot management (verified 2026-07-08): requests
// with no User-Agent are 403'd outright, and non-Mozilla-shaped UAs get periodically
// served the "Just a moment..." JS challenge. A Mozilla-prefixed UA from this same
// machine passes (empirically: PowerShell's Invoke-WebRequest), so identify as one
// while keeping our product token for Rumble's logs. HTTP/2 to match a normal client.
const string RumbleUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) RumbleStreamCompanion/0.5";

builder.Services.AddHttpClient("SettingsValidator", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd(RumbleUserAgent);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
});

// ── Core services (all singletons — in-memory state) ────────────────────

// Rumble API client. Demo mode (RumbleApi.UseSampleData, B.8.2) swaps in a synthetic
// client that drives all overlays/alerts/commands/games without a live stream.
if (builder.Configuration.GetSection(RumbleApiOptions.SectionName).GetValue<bool>("UseSampleData"))
{
    builder.Services.AddSingleton<IRumbleApiClient, SampleDataApiClient>();
}
else
{
    // AddHttpClient gives proper lifecycle management.
    builder.Services.AddHttpClient<IRumbleApiClient, RumbleApiClient>((sp, client) =>
    {
        var options = sp.GetRequiredService<IOptions<RumbleApiOptions>>().Value;
        client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(RumbleUserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
        client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    });
}

builder.Services.AddSingleton<IEventDiffService, EventDiffService>();

// SessionStore: registered as both interface and concrete type so services
// that need the concrete type (e.g. SchemaMonitorService, StreamHealthWatchdog)
// can resolve it directly.
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<ISessionStore>(sp => sp.GetRequiredService<SessionStore>());

builder.Services.AddSingleton<ISchemaMonitorService, SchemaMonitorService>();
builder.Services.AddSingleton<IReportService, ReportService>();

// TimeProvider for testable time across all services.
builder.Services.AddSingleton(TimeProvider.System);

// ── Overlay services ────────────────────────────────────────────────────

builder.Services.AddSingleton<WebSocketHandler>();
builder.Services.AddSingleton<OverlayHost>();
builder.Services.AddSingleton<IOverlayHost>(sp => sp.GetRequiredService<OverlayHost>());

// ── OBS bridge (conditional) ────────────────────────────────────────────

var obsEnabled = builder.Configuration
    .GetSection(ObsOptions.SectionName)
    .GetValue<bool>("Enabled");

if (obsEnabled)
{
    builder.Services.AddSingleton<ObsBridge>();
    builder.Services.AddSingleton<IObsBridge>(sp => sp.GetRequiredService<ObsBridge>());
    builder.Services.AddSingleton(sp =>
    {
        var bridge = sp.GetRequiredService<ObsBridge>();
        return new ObsBridgeAccessor(() => bridge.IsConnected, () => bridge.LastPingTime);
    });
}
else
{
    builder.Services.AddSingleton<IObsBridge, NullObsBridge>();
    builder.Services.AddSingleton(new ObsBridgeAccessor());
}

// ── Alert engine ────────────────────────────────────────────────────────

builder.Services.AddSingleton<IAlertEngine, AlertEngine>();

// ── Chat subsystem (commands + games) ────────────────────────────────────

builder.Services.AddSingleton<ITriviaQuestionProvider, TriviaQuestionProvider>();
builder.Services.AddSingleton<IScrambleWordProvider, ScrambleWordProvider>();

builder.Services.AddSingleton<ChatGameManager>();
builder.Services.AddSingleton<IChatGameManager>(sp => sp.GetRequiredService<ChatGameManager>());

builder.Services.AddSingleton<PollService>();

builder.Services.AddSingleton<IChatCommand, UptimeCommand>();
builder.Services.AddSingleton<IChatCommand, ViewersCommand>();
builder.Services.AddSingleton<IChatCommand, HypeCommand>();
builder.Services.AddSingleton<IChatCommand, PollCommand>();
builder.Services.AddSingleton<IChatCommand, PredictCommand>();
builder.Services.AddSingleton<IChatCommand, GameCommand>();

// ── Poll health tracker ─────────────────────────────────────────────────

builder.Services.AddSingleton<PollHealthTracker>();

// ── Background services ─────────────────────────────────────────────────

// Event-bus consumers subscribe to EventBroadcaster in their CONSTRUCTORS, and hosted
// services are constructed + started in registration order. Registering the consumers
// BEFORE EventBroadcaster therefore guarantees every consumer is attached before the
// broadcaster's drain loop reads its first event. Any events the poller writes before
// the broadcaster starts simply buffer in the unbounded main channel — no loss.
// (The poller also has a 1s startup delay.) This is the fix for the severed pipeline.
builder.Services.AddSingleton<OverlayFanoutService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OverlayFanoutService>());

builder.Services.AddSingleton<AlertEvaluationService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AlertEvaluationService>());

// ChatCommandEngine is also a broadcaster consumer (subscribes in its constructor), so it
// obeys the same "registered before EventBroadcaster" ordering rule.
builder.Services.AddSingleton<ChatCommandEngine>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ChatCommandEngine>());

// Outbound event forwarder (contracts §8.1) — disabled by default; also a broadcaster
// consumer, so it obeys the same "registered before the broadcaster" ordering rule and
// subscribes in its constructor.
if (builder.Configuration.GetSection(ForwarderOptions.SectionName).GetValue<bool>("Enabled"))
{
    builder.Services.AddHttpClient("EventForwarder");
    builder.Services.AddSingleton<EventForwarder>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<EventForwarder>());
}

// The broadcaster is registered AFTER all its consumers (ordering rule above).
builder.Services.AddSingleton<EventBroadcaster>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<EventBroadcaster>());

builder.Services.AddHostedService<RumblePollingService>();
builder.Services.AddHostedService<StreamHealthWatchdog>();

// ── Build ───────────────────────────────────────────────────────────────

var app = builder.Build();

// ── DPAPI secret migration (contracts §6 — one-time, silent) ────────────
// Migrates any plaintext secrets in user-settings.json to DPAPI ciphertext.
// Must run before the config system reads the file values via IOptions<T>,
// but AFTER PostConfigure hooks are registered above. The PostConfigure hooks
// will decrypt when IOptions<T> is first resolved.
if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
{
    var settingsStore = app.Services.GetRequiredService<IUserSettingsStore>();
    await settingsStore.MigrateSecretsAsync();
}

// ── Middleware pipeline ─────────────────────────────────────────────────

// Static files live in the Overlay project's wwwroot, which is copied to the
// build output via its csproj (Content Include="wwwroot\**" with Link). When
// the host runs, those files land in the host bin folder under wwwroot\, so we
// point UseStaticFiles at AppContext.BaseDirectory\wwwroot. The host project
// has no wwwroot of its own, which is why the default UseStaticFiles() logs
// "The WebRootPath was not found" and serves no files.
// A.7: the README/OBS instructions use extensionless URLs (/overlay/alert, /dashboard),
// but the static-file middleware only serves the .html files. Rewrite the extensionless
// forms to their .html targets so both work.
app.UseRewriter(new Microsoft.AspNetCore.Rewrite.RewriteOptions()
    .AddRewrite(@"^overlay/([a-z]+)$", "overlay/$1.html", skipRemainingRules: true)
    .AddRewrite(@"^dashboard/?$", "dashboard/index.html", skipRemainingRules: true)
    .AddRewrite(@"^dashboard/settings/?$", "dashboard/settings.html", skipRemainingRules: true));

var wwwrootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (Directory.Exists(wwwrootPath))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(wwwrootPath)
    });
    app.Logger.LogInformation("Static files served from: {Path}", wwwrootPath);
}
else
{
    app.Logger.LogWarning(
        "wwwroot not found at {Path} — dashboard, settings, and overlay pages will return 404. "
        + "Verify RumbleStreamCompanion.Overlay.csproj copies wwwroot to output.",
        wwwrootPath);
}

app.UseWebSockets();
app.UseMiddleware<ExternalApiAuthMiddleware>();

// ── Endpoint mapping ────────────────────────────────────────────────────

app.MapOverlayEndpoints();
app.MapDashboardEndpoints();
app.MapChatEndpoints();
app.MapSettingsEndpoints();
app.MapExternalOverlayEndpoints();
app.MapGoLiveEndpoints();

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    uptime = (DateTimeOffset.UtcNow - System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime()).ToString()
}));

// ── Graceful shutdown ───────────────────────────────────────────────────

app.Lifetime.ApplicationStopping.Register(() =>
{
    var logger = app.Services.GetRequiredService<ILogger<Program>>();
    var sessionStore = app.Services.GetRequiredService<ISessionStore>();
    var reportService = app.Services.GetRequiredService<IReportService>();

    if (sessionStore.HasActiveSession && sessionStore.CurrentSession is not null)
    {
        logger.LogInformation("Application stopping — flushing partial report for active session");
        try
        {
            reportService.FlushPartialReportAsync(
                sessionStore.CurrentSession, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to flush partial report on shutdown");
        }
    }
});

// ── Start ───────────────────────────────────────────────────────────────

var overlayOptions = app.Services.GetRequiredService<IOptions<OverlayOptions>>().Value;
var port = overlayOptions.Port;

// Validate: tailnet binding requires auth tokens (contracts §7.2).
if (overlayOptions.BindTailnet)
{
    if (string.IsNullOrWhiteSpace(overlayOptions.TailnetAddress))
        throw new InvalidOperationException(
            "Overlay.BindTailnet is true but Overlay.TailnetAddress is not set. " +
            "Provide the Tailscale IP address to bind on.");

    if (string.IsNullOrWhiteSpace(overlayOptions.ExternalApiToken))
        throw new InvalidOperationException(
            "Overlay.BindTailnet is true but Overlay.ExternalApiToken is not set. " +
            "Nothing may bind beyond loopback without auth (contracts §7.2).");

    if (string.IsNullOrWhiteSpace(overlayOptions.WebSocketToken))
        throw new InvalidOperationException(
            "Overlay.BindTailnet is true but Overlay.WebSocketToken is not set. " +
            "Nothing may bind beyond loopback without auth (contracts §7.2).");
}

// Loopback bind is explicit 127.0.0.1 (hard constraint / A.6.1). The optional tailnet
// address is the only non-loopback bind and only when BindTailnet is set (contracts §7.2,
// D3); 0.0.0.0 is never bound.
var urls = new List<string> { $"http://127.0.0.1:{port}" };
if (overlayOptions.BindTailnet)
{
    urls.Add($"http://{overlayOptions.TailnetAddress}:{port}");
}

var listenUrl = string.Join(";", urls);

app.Logger.LogInformation("Rumble Stream Companion starting on {Url}", listenUrl);
app.Logger.LogInformation("Dashboard: http://localhost:{Port}/dashboard/index.html", port);
app.Logger.LogInformation("Settings:  http://localhost:{Port}/dashboard/settings.html", port);
app.Logger.LogInformation("Health check: http://localhost:{Port}/health", port);
app.Logger.LogInformation("User settings: {Path}", userSettingsPath);

if (overlayOptions.BindTailnet)
{
    app.Logger.LogInformation(
        "Tailnet binding active on {Address}:{Port} — external API auth required",
        overlayOptions.TailnetAddress, port);
}

// app.Run(string) treats its argument as a single address — the ASPNETCORE_URLS
// semicolon convention does not apply here, so multi-bind must go through app.Urls.
foreach (var url in urls)
{
    app.Urls.Add(url);
}

app.Run();
