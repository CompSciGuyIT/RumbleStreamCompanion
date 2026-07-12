using Microsoft.Extensions.Configuration;
using RumbleStreamCompanion.Core.Configuration;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

/// <summary>
/// Regression tests that bind <see cref="AlertRuleOptions"/> from the on-disk
/// <c>appsettings.json</c> shipped with the host. These tests catch field-name
/// drift between the JSON schema and the C# class — for example, the original
/// 15b release used <c>CooldownSeconds</c> in JSON while the class declared
/// <c>CooldownMs</c>, silently zeroing every cooldown.
///
/// The test asserts that the JSON keys the binder consumes match the C#
/// property names by checking that values declared in JSON actually arrive on
/// the bound POCO.
/// </summary>
public sealed class AlertRuleBindingTests
{
    private static IConfigurationRoot LoadAppSettings()
    {
        // appsettings.json is copied next to the test assembly when the host
        // project references it as Content / CopyToOutputDirectory. Adjust the
        // basePath if the test project loads it from a different location.
        var basePath = AppContext.BaseDirectory;
        return new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();
    }

    [Fact]
    public void AlertRules_BindFromAppSettings_PopulatesAtLeastOneRule()
    {
        var config = LoadAppSettings();
        var options = new AlertRuleOptions();
        config.GetSection(AlertRuleOptions.SectionName).Bind(options);

        Assert.NotEmpty(options.Rules);
    }

    [Fact]
    public void AlertRules_FollowerAddedRule_HasNonZeroCooldownMs()
    {
        // Guards against the schema-drift bug where appsettings.json used the
        // legacy "CooldownSeconds" key. The binder silently ignores unknown
        // keys, so CooldownMs would default to 0 and the field-name mistake
        // would only manifest as missing cooldown behaviour at runtime.
        var config = LoadAppSettings();
        var options = new AlertRuleOptions();
        config.GetSection(AlertRuleOptions.SectionName).Bind(options);

        var followerRule = options.Rules
            .FirstOrDefault(r => r.EventType == "FollowerAdded");

        Assert.NotNull(followerRule);
        Assert.True(
            followerRule!.CooldownMs > 0,
            $"Expected FollowerAdded.CooldownMs > 0 in appsettings.json " +
            $"but bound value was {followerRule.CooldownMs}. " +
            "If you see this after editing appsettings.json, check that the " +
            "JSON key is 'CooldownMs' (not 'CooldownSeconds').");
    }

    [Fact]
    public void AlertRules_SubscriberRules_HaveNonZeroCooldownMs()
    {
        var config = LoadAppSettings();
        var options = new AlertRuleOptions();
        config.GetSection(AlertRuleOptions.SectionName).Bind(options);

        foreach (var eventType in new[] { "SubscriberAdded", "GiftedSubReceived" })
        {
            var rule = options.Rules.FirstOrDefault(r => r.EventType == eventType);
            Assert.NotNull(rule);
            Assert.True(
                rule!.CooldownMs > 0,
                $"Expected {eventType}.CooldownMs > 0, got {rule.CooldownMs}.");
        }
    }

    [Fact]
    public void AlertRules_AllRules_HaveObsActionsAsList()
    {
        // Catches the regression where ObsActions was serialised as the empty
        // string "" (which the binder would coerce to a single-element list
        // containing "" under some configurations) instead of an empty array.
        var config = LoadAppSettings();
        var options = new AlertRuleOptions();
        config.GetSection(AlertRuleOptions.SectionName).Bind(options);

        foreach (var rule in options.Rules)
        {
            Assert.NotNull(rule.ObsActions);
            Assert.DoesNotContain(rule.ObsActions, s => string.IsNullOrEmpty(s));
        }
    }
}
