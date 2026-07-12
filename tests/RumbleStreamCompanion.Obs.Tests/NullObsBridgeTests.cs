using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Core.Interfaces;

namespace RumbleStreamCompanion.Obs.Tests;

public class NullObsBridgeTests
{
    private readonly NullObsBridge _bridge;

    public NullObsBridgeTests()
    {
        _bridge = new NullObsBridge(NullLogger<NullObsBridge>.Instance);
    }

    [Fact]
    public void IsConnected_AlwaysFalse()
    {
        _bridge.IsConnected.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotThrow()
    {
        var act = () => _bridge.ExecuteAsync(
            "RefreshBrowserSourceCache", "AlertOverlay", CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsCompletedTask()
    {
        var task = _bridge.ExecuteAsync(
            "ShowSceneItem", "MainScene:AlertCard", CancellationToken.None);

        task.IsCompleted.Should().BeTrue();
        await task;
    }

    [Theory]
    [InlineData("RefreshBrowserSourceCache", "AlertOverlay")]
    [InlineData("ShowSceneItem", "Scene1:Source1")]
    [InlineData("HideSceneItem", "Scene1:Source1")]
    [InlineData("SetInputMute", "DesktopAudio")]
    [InlineData("UnmuteInput", "DesktopAudio")]
    [InlineData("TriggerHotkeyByName", "OBSBasic.Transition")]
    [InlineData("UnknownAction", "SomeTarget")]
    [InlineData("", "")]
    public async Task ExecuteAsync_AllActionNames_SilentlySwallowed(string actionName, string targetName)
    {
        var act = () => _bridge.ExecuteAsync(actionName, targetName, CancellationToken.None);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public void ImplementsIObsBridge()
    {
        _bridge.Should().BeAssignableTo<IObsBridge>();
    }

    [Fact]
    public async Task ExecuteAsync_WithCancelledToken_DoesNotThrow()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // NullObsBridge should not check the cancellation token — it just returns immediately.
        var act = () => _bridge.ExecuteAsync(
            "RefreshBrowserSourceCache", "AlertOverlay", cts.Token);

        await act.Should().NotThrowAsync();
    }
}
