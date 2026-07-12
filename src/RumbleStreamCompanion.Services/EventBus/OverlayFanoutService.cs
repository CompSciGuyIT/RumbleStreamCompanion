using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.EventBus;

/// <summary>
/// Drains a per-consumer channel from <see cref="EventBroadcaster"/> and pushes every
/// <see cref="StreamEvent"/> to the connected overlay clients via <see cref="IOverlayHost"/>.
///
/// This is one of the two consumer services that reconnect the event pipeline: without a
/// subscriber, the broadcaster fans out to nobody and no overlay ever updates.
/// The subscription is taken in the <b>constructor</b> so it is attached before the
/// broadcaster's drain loop starts (see the registration-order note in Program.cs) —
/// guaranteeing no event is lost.
///
/// Every event type is broadcast; overlay pages filter client-side.
/// </summary>
public sealed class OverlayFanoutService : BackgroundService
{
    private readonly ChannelReader<StreamEvent> _reader;
    private readonly IOverlayHost _overlayHost;
    private readonly ILogger<OverlayFanoutService> _logger;

    public OverlayFanoutService(
        EventBroadcaster broadcaster,
        IOverlayHost overlayHost,
        ILogger<OverlayFanoutService> logger)
    {
        // Constructor-time subscription — see class remarks.
        _reader = broadcaster.Subscribe();
        _overlayHost = overlayHost;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("OverlayFanoutService started");

        try
        {
            await foreach (var streamEvent in _reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await _overlayHost.BroadcastAsync(streamEvent, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // One bad event must not kill the fan-out loop.
                    _logger.LogError(ex, "OverlayFanoutService failed to broadcast {EventType}",
                        streamEvent.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            _logger.LogInformation("OverlayFanoutService stopped");
        }
    }
}
