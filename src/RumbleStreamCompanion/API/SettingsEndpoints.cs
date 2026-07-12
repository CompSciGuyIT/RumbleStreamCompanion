using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Services.UserSettings;

namespace RumbleStreamCompanion.Api;

/// <summary>
/// Phase 15b.2 settings endpoints:
///   GET  /api/settings              — returns merged defaults + user settings with secrets masked
///   PUT  /api/settings              — persists a partial patch (field-by-field merge)
///   POST /api/settings/validate     — validates a candidate Rumble config without saving
///   POST /api/settings/validate/obs — validates OBS reachability via TCP probe
///   POST /api/settings/reset        — reverts the user file to an empty object (uses defaults)
///   GET  /api/settings/export       — returns full settings export envelope (secrets stripped)
///   POST /api/settings/import/preview — parses an export file, returns section list + warnings
///   POST /api/settings/import/apply  — writes selected sections from a previewed payload
///
/// Section names align with the bound options classes:
///   RumbleApi     → RumbleApiOptions     (ApiKey, BaseUrl, StreamKey, TimeoutSeconds, ...)
///   Polling       → PollingOptions       (LiveIntervalSeconds, OfflineIntervalSeconds, ...)
///   Obs           → ObsOptions           (Enabled, Host, Port, Password)
///   Watchdog      → WatchdogOptions      (IntervalSeconds, StalePollThresholdSeconds, ...)
///   AlertRules    → AlertRuleOptions     (Rules[])
///   Session       → SessionOptions       (GapTimeoutMinutes, MaxChatRetained, ...)
///   Overlay       → OverlayOptions       (Port, AllowedOrigins)
///   SchemaMonitor → SchemaMonitorOptions (SnapshotDirectory)
///   Report        → ReportOptions        (OutputDirectory, Format, AutoSaveOnStreamEnd)
/// </summary>
public static class SettingsEndpoints
{
    // Top-level keys whose values should be masked in GET responses.
    // Source of truth lives in SettingsSecrets so export/import can reuse it.
    private static readonly string[] MaskedFields = [.. SettingsSecrets.MaskedPaths];

    /// <summary>
    /// Registers all settings routes under the <c>/api/settings</c> group.
    /// </summary>
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/settings");

        // B3 — tailnet write hardening: a non-loopback state-changing request (PUT/POST) must
        // carry the Overlay.ExternalApiToken bearer. Loopback callers (the local dashboard) and
        // all reads (GET) pass through untouched.
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (SettingsWriteGuard.RequiresExternalAuth(http.Request.Method, http.Connection.RemoteIpAddress))
            {
                var token = http.RequestServices
                    .GetRequiredService<IOptions<OverlayOptions>>().Value.ExternalApiToken;
                if (SettingsWriteGuard.CheckBearer(http.Request.Headers.Authorization.ToString(), token)
                        is { } failure)
                    return Results.Problem(statusCode: failure.Status, detail: failure.Message);
            }
            return await next(ctx);
        });

        group.MapGet("/",                     GetSettingsAsync);
        group.MapPut("/",                     PutSettingsAsync);
        group.MapPost("/validate",            ValidateAsync);
        group.MapPost("/validate/obs",        ValidateObsAsync);
        group.MapPost("/reset",               ResetAsync);
        group.MapGet("/export",               ExportAsync);
        group.MapPost("/import/preview",      ImportPreviewAsync);
        group.MapPost("/import/apply",        ImportApplyAsync);

        return app;
    }

    private static async Task<IResult> GetSettingsAsync(
        HttpContext ctx,
        IUserSettingsStore store,
        IDefaultSettingsProvider defaults,
        CancellationToken ct)
    {
        var user   = await store.LoadAsync(ct);
        var merged = store.MergeWithDefaults(defaults.GetDefaults(), user);
        MaskSecrets(merged);
        return Results.Json(merged);
    }

    private static async Task<IResult> PutSettingsAsync(
        HttpContext ctx,
        IUserSettingsStore store,
        ILogger<UserSettingsStore> logger,
        CancellationToken ct)
    {
        JsonObject? patch;
        try
        {
            var node = await JsonNode.ParseAsync(
                ctx.Request.Body,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                cancellationToken: ct);
            patch = node as JsonObject;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse settings PUT body");
            return Results.BadRequest(new { error = "Request body must be a JSON object." });
        }

        if (patch is null)
        {
            return Results.BadRequest(new { error = "Request body must be a JSON object." });
        }

        // Strip masked placeholders — if the client sent back a masked value unchanged,
        // do NOT overwrite the stored real value with the mask.
        StripMaskedPlaceholders(patch);

        await store.SaveAsync(patch, ct);
        return Results.Ok(new { saved = true });
    }

    internal static async Task<IResult> ValidateAsync(
        HttpContext ctx,
        ISettingsValidator validator,
        IUserSettingsStore store,
        IDefaultSettingsProvider defaults,
        CancellationToken ct)
    {
        JsonObject? body;
        try
        {
            var node = await JsonNode.ParseAsync(
                ctx.Request.Body,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                cancellationToken: ct);
            body = node as JsonObject;
        }
        catch
        {
            body = null;
        }

        // If the client passes an ApiKey we validate that; otherwise fall back to the stored value.
        string? apiKey  = body?["RumbleApi"]?["ApiKey"]?.GetValue<string>();
        string? baseUrl = body?["RumbleApi"]?["BaseUrl"]?.GetValue<string>();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var user   = await store.LoadAsync(ct);
            var merged = store.MergeWithDefaults(defaults.GetDefaults(), user);
            apiKey  = merged["RumbleApi"]?["ApiKey"]?.GetValue<string>();
            baseUrl ??= merged["RumbleApi"]?["BaseUrl"]?.GetValue<string>();

            // D6.2: after any restart the startup migration stores the key as `dpapi:`
            // ciphertext. Sending that ciphertext to Rumble would guarantee a 403 red
            // herring, so decrypt the stored value before validating. (Env-var/dev
            // overrides and pre-migration plaintext pass through unchanged.) The migration
            // only runs on Windows, so guard the DPAPI call — on other platforms the stored
            // value is already plaintext.
            if (!string.IsNullOrWhiteSpace(apiKey) && OperatingSystem.IsWindows())
            {
                apiKey = DpapiSecretStore.DecryptOrPassthrough(apiKey);
            }
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Results.Ok(new ValidationResult(false, "No API key configured."));
        }

        var result = await validator.ValidateRumbleAsync(apiKey!, baseUrl, ct);
        return Results.Ok(result);
    }

    /// <summary>
    /// Validates OBS WebSocket reachability using a TCP probe.
    /// Accepts an optional body <c>{ "Obs": { "Host": "...", "Port": 4455 } }</c>.
    /// If the body is absent or Host is empty, falls back to the merged stored configuration.
    /// </summary>
    private static async Task<IResult> ValidateObsAsync(
        HttpContext ctx,
        IObsValidator obsValidator,
        IUserSettingsStore store,
        IDefaultSettingsProvider defaults,
        CancellationToken ct)
    {
        JsonObject? body;
        try
        {
            var node = await JsonNode.ParseAsync(
                ctx.Request.Body,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                cancellationToken: ct);
            body = node as JsonObject;
        }
        catch
        {
            body = null;
        }

        // Read host and port from the request body if provided.
        string? host = body?["Obs"]?["Host"]?.GetValue<string>();
        int?    port = null;

        var portNode = body?["Obs"]?["Port"];
        if (portNode is not null)
        {
            try { port = portNode.GetValue<int>(); } catch { /* ignore */ }
        }

        // Fall back to stored/merged values when body fields are absent.
        if (string.IsNullOrWhiteSpace(host) || port is null)
        {
            var user   = await store.LoadAsync(ct);
            var merged = store.MergeWithDefaults(defaults.GetDefaults(), user);
            var obs    = merged["Obs"] as JsonObject;

            if (string.IsNullOrWhiteSpace(host))
            {
                host = obs?["Host"]?.GetValue<string>();
            }

            if (port is null)
            {
                var storedPort = obs?["Port"];
                if (storedPort is not null)
                {
                    try { port = storedPort.GetValue<int>(); } catch { /* ignore */ }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            return Results.Ok(new ValidationResult(false, "OBS host not configured."));
        }

        var effectivePort = port ?? 4455;
        var result = await obsValidator.ValidateObsAsync(host, effectivePort, ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ResetAsync(
        IUserSettingsStore store,
        CancellationToken ct)
    {
        await store.ReplaceAsync(new JsonObject(), ct);
        return Results.Ok(new { reset = true });
    }

    // ── Phase 15b.2 routes ────────────────────────────────────────────

    /// <summary>
    /// GET /api/settings/export
    /// Builds the export envelope (secrets stripped), then returns it as a JSON
    /// download via a Content-Disposition: attachment header.
    /// </summary>
    private static async Task<IResult> ExportAsync(
        HttpContext ctx,
        [FromServices] ISettingsExportService exportService,
        CancellationToken ct)
    {
        var payload = await exportService.BuildExportAsync(ct);
        ctx.Response.Headers["Content-Disposition"] =
            "attachment; filename=\"rumble-stream-companion-settings.json\"";
        return Results.Json(payload);
    }

    /// <summary>
    /// POST /api/settings/import/preview
    /// Parses the uploaded JSON body and returns the list of known/unknown sections
    /// plus any warnings, without writing anything to the store.
    /// </summary>
    private static async Task<IResult> ImportPreviewAsync(
        HttpContext ctx,
        [FromServices] ISettingsImportService importService,
        [FromServices] ILogger<UserSettingsStore> logger,
        CancellationToken ct)
    {
        JsonObject? body;
        try
        {
            var node = await JsonNode.ParseAsync(
                ctx.Request.Body,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                cancellationToken: ct);
            body = node as JsonObject;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse import preview body");
            body = null;
        }

        var preview = importService.Preview(body);
        return Results.Json(preview);
    }

    /// <summary>
    /// POST /api/settings/import/apply
    /// Expects body <c>{ "payload": { ... }, "sections": ["RumbleApi", ...] }</c>.
    /// Applies only the caller-selected sections, injecting existing secrets where absent.
    /// Returns 400 if payload or sections are missing.
    /// </summary>
    private static async Task<IResult> ImportApplyAsync(
        HttpContext ctx,
        [FromServices] ISettingsImportService importService,
        [FromServices] ILogger<UserSettingsStore> logger,
        CancellationToken ct)
    {
        JsonObject? body;
        try
        {
            var node = await JsonNode.ParseAsync(
                ctx.Request.Body,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                cancellationToken: ct);
            body = node as JsonObject;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse import apply body");
            return Results.BadRequest(new { error = "Request body must be a JSON object." });
        }

        if (body is null)
        {
            return Results.BadRequest(new { error = "Request body must be a JSON object." });
        }

        // Extract payload (required).
        var payloadNode = body["payload"] as JsonObject;
        if (payloadNode is null)
        {
            return Results.BadRequest(new { error = "Missing required field: payload." });
        }

        // Extract sections array (required).
        var sectionsNode = body["sections"] as JsonArray;
        if (sectionsNode is null)
        {
            return Results.BadRequest(new { error = "Missing required field: sections (must be an array)." });
        }

        var sections = sectionsNode
            .Select(n => n?.GetValue<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList();

        var result = await importService.ApplyAsync(payloadNode, sections, ct);
        return Results.Json(result);
    }

    // ── Helpers ────────────────────────────────────────────────────────

    internal static void MaskSecrets(JsonObject root)
    {
        foreach (var path in MaskedFields)
        {
            var parts = path.Split('.');
            JsonNode? node = root;
            for (int i = 0; i < parts.Length - 1 && node is JsonObject obj; i++)
            {
                node = obj[parts[i]];
            }

            if (node is JsonObject parent)
            {
                var leaf  = parts[^1];
                var value = parent[leaf]?.GetValue<string>();
                if (!string.IsNullOrEmpty(value))
                {
                    parent[leaf] = Mask(value);
                }
            }
        }
    }

    internal static string Mask(string value)
    {
        if (value.Length <= 4) return new string('\u2022', value.Length);
        var tail = value[^4..];
        return new string('\u2022', 8) + tail;
    }

    /// <summary>
    /// If the client echoed back a masked placeholder, remove that field from the patch so
    /// we don't overwrite the real secret with the mask string. D6.3: <see cref="Mask"/>
    /// emits <c>8 bullets + last-4</c> (e.g. <c>\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022abcd</c>), not an all-bullet string,
    /// so match the full mask shape (leading bullets + a short plaintext tail), not just
    /// all-bullet values.
    /// </summary>
    internal static void StripMaskedPlaceholders(JsonObject patch)
    {
        var toRemove = new List<(JsonObject parent, string key)>();
        Walk(patch);

        foreach (var (parent, key) in toRemove)
        {
            parent.Remove(key);
        }

        void Walk(JsonObject obj)
        {
            foreach (var (key, value) in obj)
            {
                if (value is JsonObject child)
                {
                    Walk(child);
                }
                else if (value is JsonValue val && val.TryGetValue(out string? s)
                         && IsMaskShape(s))
                {
                    toRemove.Add((obj, key));
                }
            }
        }
    }

    /// <summary>
    /// True if <paramref name="s"/> has the shape produced by <see cref="Mask"/>: one or
    /// more leading bullet characters followed by a plaintext tail of at most 4 characters
    /// (the last-4 of the original). Covers both mask forms: all-bullet (short secrets) and
    /// <c>\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022</c> + last-4 (long secrets).
    /// </summary>
    internal static bool IsMaskShape(string? s)
    {
        if (string.IsNullOrEmpty(s))
            return false;

        var i = 0;
        while (i < s.Length && s[i] == '\u2022')
            i++;

        if (i == 0)
            return false; // no leading bullets \u2014 a genuine value

        var tailLength = s.Length - i;
        if (tailLength > 4)
            return false; // mask tail is at most the last 4 chars

        for (var j = i; j < s.Length; j++)
        {
            if (s[j] == '\u2022')
                return false; // tail must be plaintext, not more bullets
        }

        return true;
    }
}
