using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services.EventBus;

namespace RumbleStreamCompanion.Services.Tests;

public class EventBroadcasterTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 4, 19, 12, 0, 0, TimeSpan.Zero);

    private static (EventBroadcaster Broadcaster, ChannelWriter<StreamEvent> Writer) CreateBroadcaster()
    {
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });
        var broadcaster = new EventBroadcaster(
            channel.Reader,
            NullLogger<EventBroadcaster>.Instance);
        return (broadcaster, channel.Writer);
    }

    private static FollowerAdded MakeEvent(string username = "alice")
    {
        return new FollowerAdded
        {
            Username = username,
            FollowedOn = BaseTime
        };
    }

    [Fact]
    public async Task Subscribe_ReturnsReader_ThatReceivesEvents()
    {
        var (broadcaster, writer) = CreateBroadcaster();
        var consumerReader = broadcaster.Subscribe();

        // Start the broadcaster in the background.
        using var cts = new CancellationTokenSource();
        var broadcastTask = broadcaster.StartAsync(cts.Token);

        // Write an event to the main channel.
        var ev = MakeEvent();
        await writer.WriteAsync(ev);

        // Consumer should receive it.
        var received = await consumerReader.ReadAsync(cts.Token);
        Assert.IsType<FollowerAdded>(received);
        Assert.Equal("alice", ((FollowerAdded)received).Username);

        // Shutdown.
        cts.Cancel();
        writer.TryComplete();
        try { await broadcastTask; } catch (OperationCanceledException) { }
        await broadcaster.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task MultipleConsumers_AllReceiveEachEvent()
    {
        var (broadcaster, writer) = CreateBroadcaster();
        var reader1 = broadcaster.Subscribe();
        var reader2 = broadcaster.Subscribe();
        var reader3 = broadcaster.Subscribe();

        using var cts = new CancellationTokenSource();
        var broadcastTask = broadcaster.StartAsync(cts.Token);

        var ev = MakeEvent("bob");
        await writer.WriteAsync(ev);

        // All three consumers should get the event.
        var r1 = await reader1.ReadAsync(cts.Token);
        var r2 = await reader2.ReadAsync(cts.Token);
        var r3 = await reader3.ReadAsync(cts.Token);

        Assert.Equal("bob", ((FollowerAdded)r1).Username);
        Assert.Equal("bob", ((FollowerAdded)r2).Username);
        Assert.Equal("bob", ((FollowerAdded)r3).Username);

        cts.Cancel();
        writer.TryComplete();
        try { await broadcastTask; } catch (OperationCanceledException) { }
        await broadcaster.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task MultipleEvents_DeliveredInOrder()
    {
        var (broadcaster, writer) = CreateBroadcaster();
        var reader = broadcaster.Subscribe();

        using var cts = new CancellationTokenSource();
        var broadcastTask = broadcaster.StartAsync(cts.Token);

        await writer.WriteAsync(MakeEvent("first"));
        await writer.WriteAsync(MakeEvent("second"));
        await writer.WriteAsync(MakeEvent("third"));

        var e1 = await reader.ReadAsync(cts.Token);
        var e2 = await reader.ReadAsync(cts.Token);
        var e3 = await reader.ReadAsync(cts.Token);

        Assert.Equal("first", ((FollowerAdded)e1).Username);
        Assert.Equal("second", ((FollowerAdded)e2).Username);
        Assert.Equal("third", ((FollowerAdded)e3).Username);

        cts.Cancel();
        writer.TryComplete();
        try { await broadcastTask; } catch (OperationCanceledException) { }
        await broadcaster.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task MainChannelCompleted_ConsumerChannelsComplete()
    {
        var (broadcaster, writer) = CreateBroadcaster();
        var reader = broadcaster.Subscribe();

        using var cts = new CancellationTokenSource();
        var broadcastTask = broadcaster.StartAsync(cts.Token);

        // Complete the main channel — broadcaster should complete consumer channels.
        writer.TryComplete();

        // Wait for the broadcaster to finish processing.
        await Task.Delay(200);

        // Consumer channel should be completed — TryRead returns false.
        Assert.False(reader.TryRead(out _));

        cts.Cancel();
        try { await broadcastTask; } catch (OperationCanceledException) { }
        await broadcaster.StopAsync(CancellationToken.None);
    }
}
