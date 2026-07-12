namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for the OBS Studio WebSocket bridge.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class ObsOptions
{
    public const string SectionName = "Obs";

    /// <summary>
    /// When <see langword="false"/> the OBS bridge is entirely disabled and no
    /// WebSocket connection is attempted.
    /// </summary>
    public bool Enabled { get; set; } = false;

    /// <summary>Hostname or IP address of the OBS WebSocket server.</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>Port the OBS WebSocket server listens on (default: 4455).</summary>
    public int Port { get; set; } = 4455;

    /// <summary>
    /// Password for the OBS WebSocket server. Leave empty if authentication is disabled.
    /// </summary>
    public string Password { get; set; } = string.Empty;
}
