using System.Text.Json.Nodes;
using FluentAssertions;
using RumbleStreamCompanion.Api;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Settings;

/// <summary>
/// D6.3: <see cref="SettingsEndpoints.Mask"/> emits "8 bullets + last-4" for long secrets,
/// so <see cref="SettingsEndpoints.StripMaskedPlaceholders"/> must recognise that shape (not
/// only all-bullet strings) or an echoed mask gets persisted as the literal key.
/// </summary>
public class SettingsMaskingTests
{
    [Theory]
    [InlineData("••••••••abcd", true)]  // long mask: 8 bullets + last-4
    [InlineData("••••", true)]                              // short mask: all bullets
    [InlineData("•", true)]
    [InlineData("••••••••a", true)]     // 1-char tail
    [InlineData("realapikey123", false)]                                        // genuine value
    [InlineData("", false)]
    [InlineData("••••••••abcdef", false)] // tail too long (>4)
    [InlineData("abcd••••", false)]                          // bullets not leading
    public void IsMaskShape_MatchesMaskFormsOnly(string value, bool expected)
    {
        SettingsEndpoints.IsMaskShape(value).Should().Be(expected);
    }

    [Fact]
    public void Mask_Output_IsAlwaysRecognisedAsMaskShape()
    {
        SettingsEndpoints.IsMaskShape(SettingsEndpoints.Mask("supersecretkey")).Should().BeTrue();
        SettingsEndpoints.IsMaskShape(SettingsEndpoints.Mask("ab")).Should().BeTrue();
        SettingsEndpoints.IsMaskShape(SettingsEndpoints.Mask("abcd")).Should().BeTrue();
    }

    [Fact]
    public void StripMaskedPlaceholders_RemovesEchoedMask_KeepsRealValue()
    {
        var patch = new JsonObject
        {
            ["RumbleApi"] = new JsonObject
            {
                ["ApiKey"] = SettingsEndpoints.Mask("supersecretkey"), // echoed mask ••••••••tkey
                ["BaseUrl"] = "https://rumble.com"
            }
        };

        SettingsEndpoints.StripMaskedPlaceholders(patch);

        var rumble = patch["RumbleApi"]!.AsObject();
        rumble.ContainsKey("ApiKey").Should().BeFalse("an echoed mask must be stripped, not persisted");
        rumble["BaseUrl"]!.GetValue<string>().Should().Be("https://rumble.com");
    }
}
