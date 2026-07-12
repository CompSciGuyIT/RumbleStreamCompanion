namespace RumbleStreamCompanion.Services.UserSettings;

/// <summary>
/// Single source-of-truth for field paths that contain sensitive credentials.
/// Referenced by both <see cref="SettingsExportService"/> (to strip secrets on export)
/// and <c>SettingsEndpoints</c> (to mask secrets in GET responses).
///
/// Each entry is a "Section.Field" path using the same key casing as the JSON
/// payload produced by <see cref="IDefaultSettingsProvider.GetDefaults"/>.
/// </summary>
public static class SettingsSecrets
{
    /// <summary>
    /// Dot-separated "Section.Field" paths whose values must be omitted from
    /// export payloads and masked (•••••••• + last-4) in GET responses.
    /// </summary>
    public static readonly IReadOnlyList<string> MaskedPaths =
    [
        "RumbleApi.ApiKey",
        "RumbleApi.StreamKey",
        "Obs.Password",
        "Overlay.ExternalApiToken",
        "Overlay.WebSocketToken",
        "Forwarder.SentinelBearerToken",
    ];
}
