namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for the local overlay HTTP/WebSocket host.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class OverlayOptions
{
    public const string SectionName = "Overlay";

    /// <summary>TCP port the overlay host listens on.</summary>
    public int Port { get; set; } = 19850;

    /// <summary>
    /// Origins that are permitted to connect to the overlay WebSocket endpoint.
    /// </summary>
    public string[] AllowedOrigins { get; set; } = ["http://localhost:19850"];

    /// <summary>
    /// When <c>true</c>, bind Kestrel on the Tailscale interface in addition to loopback.
    /// Requires <see cref="ExternalApiToken"/> to be set (contracts §7.2).
    /// </summary>
    public bool BindTailnet { get; set; }

    /// <summary>
    /// Tailscale IP address to bind on (e.g. <c>"100.x.x.x"</c>).
    /// Only used when <see cref="BindTailnet"/> is <c>true</c>.
    /// </summary>
    public string? TailnetAddress { get; set; }

    /// <summary>
    /// Bearer token required for <c>/api/external/*</c> endpoints.
    /// Mandatory when <see cref="BindTailnet"/> is <c>true</c> (contracts §7.2).
    /// </summary>
    public string? ExternalApiToken { get; set; }

    /// <summary>
    /// Token required as <c>?token=</c> query parameter on <c>/ws</c> for non-loopback connections.
    /// Mandatory when <see cref="BindTailnet"/> is <c>true</c> (contracts §7.2).
    /// </summary>
    public string? WebSocketToken { get; set; }
}
