using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.EventBus;

/// <summary>
/// Drains a per-consumer channel from <see cref="EventBroadcaster"/> and evaluates every
/// <see cref="StreamEvent"/> against the configured alert rules via <see cref="IAlertEngine"/>.
///
/// The second of the two consumer services that reconnect the event pipeline: without it
/// <see cref="IAlertEngine.EvaluateAsync"/> is never called and no alert ever fires.
/// The subscription is taken in the <b>constructor</b> so it is attached before the
/// broadcaster's drain loop starts (see the registration-order note in Program.cs).
/// </summary>
public sealed class AlertEvaluationService : BackgroundService
{
    private readonly ChannelReader<StreamEvent> _reader;
    private readonly IAlertEngine _alertEngine;
    private readonly ILogger<AlertEvaluationService> _logger;

    public AlertEvaluationService(
        EventBroadcaster broadcaster,
        IAlertEngine alertEngine,
        ILogger<AlertEvaluationService> logger)
    {
        // Constructor-time subscription — see class remarks.
        _reader = broadcaster.Subscribe();
        _alertEngine = alertEngine;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AlertEvaluationService started");

        try
        {
            await foreach (var streamEvent in _reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await _alertEngine.EvaluateAsync(streamEvent, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // One bad event must not kill the evaluation loop.
                    _logger.LogError(ex, "AlertEvaluationService failed to evaluate {EventType}",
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
            _logger.LogInformation("AlertEvaluationService stopped");
        }
    }
}
