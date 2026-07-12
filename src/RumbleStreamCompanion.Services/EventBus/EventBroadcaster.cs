using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.EventBus;

/// <summary>
/// A <see cref="BackgroundService"/> that reads <see cref="StreamEvent"/> items from the
/// main channel and copies each event to every registered per-consumer channel.
/// Each consumer reads at its own pace — a slow consumer cannot block others.
///
/// The main channel is created in Program.cs with <c>SingleWriter = false</c> (the poller
/// is the writer today, but the multi-writer configuration is intentional and correct).
/// </summary>
public sealed class EventBroadcaster : BackgroundService
{
    private readonly ChannelReader<StreamEvent> _mainReader;
    private readonly ILogger<EventBroadcaster> _logger;

    // Reader↔Writer pairs so Unsubscribe can map a returned reader back to its writer.
    private readonly List<(ChannelReader<StreamEvent> Reader, ChannelWriter<StreamEvent> Writer)> _consumers = [];
    private readonly object _lock = new();

    public EventBroadcaster(
        ChannelReader<StreamEvent> mainReader,
        ILogger<EventBroadcaster> logger)
    {
        _mainReader = mainReader;
        _logger = logger;
    }

    /// <summary>
    /// Creates a new per-consumer channel and returns the reader.
    /// The consumer reads from this channel to receive a copy of every event.
    /// Channels are unbounded so a slow consumer won't block the broadcaster.
    /// </summary>
    public ChannelReader<StreamEvent> Subscribe()
    {
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });

        int count;
        lock (_lock)
        {
            _consumers.Add((channel.Reader, channel.Writer));
            count = _consumers.Count;
        }

        _logger.LogInformation("Consumer subscribed. Total consumers: {Count}", count);
        return channel.Reader;
    }

    /// <summary>
    /// Removes the consumer channel identified by <paramref name="reader"/> (by reference
    /// equality), completes its writer, and stops copying events to it. Outstanding items
    /// already in the channel remain readable until drained; no new items are written.
    /// </summary>
    public void Unsubscribe(ChannelReader<StreamEvent> reader)
    {
        lock (_lock)
        {
            var index = _consumers.FindIndex(pair => ReferenceEquals(pair.Reader, reader));
            if (index < 0)
            {
                _logger.LogWarning("Unsubscribe called with an unknown reader — ignoring");
                return;
            }

            _consumers[index].Writer.TryComplete();
            _consumers.RemoveAt(index);
            _logger.LogInformation("Consumer unsubscribed. Total consumers: {Count}", _consumers.Count);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("EventBroadcaster started");

        try
        {
            await foreach (var streamEvent in _mainReader.ReadAllAsync(stoppingToken))
            {
                BroadcastToConsumers(streamEvent);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EventBroadcaster encountered an unexpected error");
            throw;
        }
        finally
        {
            CompleteAllConsumers();
            _logger.LogInformation("EventBroadcaster stopped");
        }
    }

    private void BroadcastToConsumers(StreamEvent streamEvent)
    {
        List<ChannelWriter<StreamEvent>> snapshot;
        lock (_lock)
        {
            snapshot = _consumers.ConvertAll(pair => pair.Writer);
        }

        foreach (var writer in snapshot)
        {
            if (!writer.TryWrite(streamEvent))
            {
                _logger.LogWarning("Failed to write event {EventType} to a consumer channel",
                    streamEvent.GetType().Name);
            }
        }
    }

    private void CompleteAllConsumers()
    {
        lock (_lock)
        {
            foreach (var (_, writer) in _consumers)
            {
                writer.TryComplete();
            }
            _consumers.Clear();
        }
    }
}
