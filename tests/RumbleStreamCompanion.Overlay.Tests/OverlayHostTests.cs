using Microsoft.Extensions.Logging;
using NSubstitute;
using FluentAssertions;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Overlay;

namespace RumbleStreamCompanion.Overlay.Tests;

public class OverlayHostTests
{
    private readonly WebSocketHandler _webSocketHandler;
    private readonly OverlayHost _overlayHost;

    public OverlayHostTests()
    {
        var wsLogger = Substitute.For<ILogger<WebSocketHandler>>();
        var ohLogger = Substitute.For<ILogger<OverlayHost>>();

        _webSocketHandler = new WebSocketHandler(wsLogger);
        _overlayHost = new OverlayHost(_webSocketHandler, ohLogger);
    }

    [Fact]
    public void ActiveClientCount_DelegatesToWebSocketHandler()
    {
        _overlayHost.ActiveClientCount.Should().Be(0);
    }

    [Fact]
    public async Task BroadcastAsync_WithNoClients_CompletesWithoutError()
    {
        var follower = new FollowerAdded
        {
            Username = "alice",
            OccurredAt = DateTimeOffset.UtcNow
        };

        var act = async () => await _overlayHost.BroadcastAsync(follower, CancellationToken.None);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task BroadcastToastAsync_WithNoClients_CompletesWithoutError()
    {
        var toast = new DiagnosticToast
        {
            Severity = DiagnosticSeverity.Error,
            Title = "API Failure",
            Message = "3 consecutive poll failures",
            AutoDismissSeconds = null,
            Id = "toast-abc"
        };

        var act = async () => await _overlayHost.BroadcastToastAsync(toast, CancellationToken.None);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public void ImplementsIOverlayHost()
    {
        _overlayHost.Should().BeAssignableTo<Core.Interfaces.IOverlayHost>();
    }
}
