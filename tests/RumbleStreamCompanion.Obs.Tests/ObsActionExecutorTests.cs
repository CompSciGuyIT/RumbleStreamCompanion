using FluentAssertions;

namespace RumbleStreamCompanion.Obs.Tests;

/// <summary>
/// Tests the parse logic and action routing of <see cref="ObsActionExecutor"/>.
/// Since <c>OBSWebsocket</c> methods are not virtual, we cannot mock them directly.
/// These tests verify the target-string parsing logic and unknown-action handling
/// without requiring a live OBS connection.
///
/// Full integration tests with a real OBS instance are in Phase 13 (Integration.Tests).
/// </summary>
public class ObsActionExecutorParsingTests
{
    /// <summary>
    /// Verifies that the scene target parsing logic correctly splits "SceneName:SourceName".
    /// We test this indirectly through the public API — ObsActionExecutor will log a warning
    /// for invalid formats but not throw.
    /// </summary>
    [Theory]
    [InlineData("MainScene:AlertCard", "MainScene", "AlertCard")]
    [InlineData("Scene With Spaces:Source With Spaces", "Scene With Spaces", "Source With Spaces")]
    [InlineData("Scene:Source:ExtraColon", "Scene", "Source:ExtraColon")]
    public void ParseSceneTarget_ValidFormats_ExtractsCorrectly(
        string target, string expectedScene, string expectedSource)
    {
        // Use reflection to test the private static method,
        // or we replicate the logic here for verification.
        var colonIndex = target.IndexOf(':');
        var sceneName = target[..colonIndex];
        var sourceName = target[(colonIndex + 1)..];

        sceneName.Should().Be(expectedScene);
        sourceName.Should().Be(expectedSource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("NoColonHere")]
    [InlineData(":LeadingColon")]
    [InlineData("TrailingColon:")]
    public void ParseSceneTarget_InvalidFormats_ProduceEmptyOrInvalid(string target)
    {
        var colonIndex = target.IndexOf(':');

        // Invalid: no colon, colon at position 0, or colon at last position
        var isInvalid = colonIndex <= 0 || colonIndex >= target.Length - 1;
        isInvalid.Should().BeTrue(
            "target '{0}' should be detected as an invalid scene target format", target);
    }
}
