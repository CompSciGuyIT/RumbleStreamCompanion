using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace RumbleStreamCompanion.Services.UserSettings;

/// <summary>
/// Validates OBS WebSocket reachability via a TCP probe.
/// Does NOT perform the full obs-websocket handshake or authentication —
/// the sole contract is: "is the port open?".
/// </summary>
public interface IObsValidator
{
    /// <summary>
    /// Attempts a TCP connection to <paramref name="host"/>:<paramref name="port"/>
    /// with a 3-second timeout.
    /// </summary>
    /// <param name="host">Hostname or IP address of the OBS WebSocket server.</param>
    /// <param name="port">Port the OBS WebSocket server listens on (e.g. 4455).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// A <see cref="ValidationResult"/> with <c>Ok = true</c> if the port is reachable,
    /// or <c>Ok = false</c> with an explanatory message if the probe fails.
    /// </returns>
    Task<ValidationResult> ValidateObsAsync(
        string host,
        int port,
        CancellationToken ct = default);
}

/// <summary>
/// Production implementation of <see cref="IObsValidator"/> that performs a raw TCP
/// connection probe to verify OBS WebSocket server reachability.
///
/// <para>
/// A successful probe means the TCP port is open and accepting connections — it does
/// not guarantee that OBS authentication will succeed. Full auth is verified when the
/// OBS bridge establishes the actual WebSocket session at stream start.
/// </para>
/// </summary>
public sealed class ObsValidator : IObsValidator
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly ILogger<ObsValidator> _logger;

    /// <summary>
    /// Initialises a new <see cref="ObsValidator"/>.
    /// </summary>
    /// <param name="logger">Logger for diagnostic messages.</param>
    public ObsValidator(ILogger<ObsValidator> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ValidationResult> ValidateObsAsync(
        string host,
        int port,
        CancellationToken ct = default)
    {
        // Guard: host must be non-empty and port in valid range.
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535)
        {
            return new ValidationResult(false, "Host and port are required.");
        }

        // Create a linked cancellation source that times out after ProbeTimeout
        // so the TCP attempt does not block longer than 3 seconds regardless of
        // the caller's own token.
        using var timeoutCts = new CancellationTokenSource(ProbeTimeout);
        using var linkedCts  = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        try
        {
            using var tcp = new TcpClient();

            // ConnectAsync(string, int, CancellationToken) is available in .NET 5+.
            await tcp.ConnectAsync(host, port, linkedCts.Token).ConfigureAwait(false);

            _logger.LogDebug(
                "OBS TCP probe succeeded: {Host}:{Port}", host, port);

            return new ValidationResult(
                true,
                $"OBS WebSocket port {port} is reachable on {host}.",
                null);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            _logger.LogDebug(
                "OBS TCP probe timed out after {Timeout}s: {Host}:{Port}",
                ProbeTimeout.TotalSeconds, host, port);

            return new ValidationResult(false, "Timed out connecting to OBS (3s).");
        }
        catch (OperationCanceledException)
        {
            // Caller cancelled — propagate rather than swallow.
            throw;
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(
                ex,
                "OBS TCP probe socket error: {Host}:{Port}", host, port);

            return new ValidationResult(
                false,
                $"Could not connect to OBS at {host}:{port}. Is OBS running with WebSocket Server enabled?");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "OBS TCP probe unexpected error: {Host}:{Port}", host, port);

            return new ValidationResult(
                false,
                $"Could not connect to OBS at {host}:{port}. Is OBS running with WebSocket Server enabled?");
        }
    }
}
