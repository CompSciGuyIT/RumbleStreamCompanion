using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RumbleStreamCompanion.Api;
using RumbleStreamCompanion.Services.UserSettings;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Settings;

/// <summary>
/// D6.2: an empty-body validate falls back to the stored key, which after the startup
/// migration is `dpapi:` ciphertext. Sending ciphertext to Rumble guarantees a 403 red
/// herring, so <see cref="SettingsEndpoints.ValidateAsync"/> must decrypt the stored value
/// first. Asserted via a recording handler that captures the outgoing request URL — neither
/// the ciphertext nor the plaintext is ever logged.
/// </summary>
public class SettingsValidateDecryptTests
{
    /// <summary>Captures the outgoing request URI and returns 200 without a real network call.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static (SettingsValidator validator, RecordingHandler handler) CreateValidator()
    {
        var handler = new RecordingHandler();
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("SettingsValidator").Returns(_ => new HttpClient(handler));
        var validator = new SettingsValidator(factory, NullLogger<SettingsValidator>.Instance);
        return (validator, handler);
    }

    private static (IUserSettingsStore store, IDefaultSettingsProvider defaults) CreateStoreWith(string storedApiKey)
    {
        var merged = new JsonObject
        {
            ["RumbleApi"] = new JsonObject
            {
                ["ApiKey"] = storedApiKey,
                ["BaseUrl"] = "https://rumble.com"
            }
        };

        var store = Substitute.For<IUserSettingsStore>();
        store.LoadAsync(Arg.Any<CancellationToken>()).Returns(new JsonObject());
        store.MergeWithDefaults(Arg.Any<JsonObject>(), Arg.Any<JsonObject>()).Returns(merged);

        var defaults = Substitute.For<IDefaultSettingsProvider>();
        defaults.GetDefaults().Returns(new JsonObject());
        return (store, defaults);
    }

    private static DefaultHttpContext EmptyBodyContext()
    {
        // No request body → the endpoint falls back to the stored key.
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = Stream.Null;
        return ctx;
    }

    [Fact]
    public async Task StoredPlaintextKey_IsSentVerbatim()
    {
        var (validator, handler) = CreateValidator();
        var (store, defaults) = CreateStoreWith("plainkey123");

        await SettingsEndpoints.ValidateAsync(EmptyBodyContext(), validator, store, defaults, CancellationToken.None);

        handler.LastUri.Should().NotBeNull();
        handler.LastUri!.Query.Should().Contain("plainkey123");
    }

    [Fact]
    public async Task StoredDpapiKey_IsDecryptedBeforeValidation()
    {
        // Real DPAPI is Windows-only; skip the encrypt/decrypt round-trip elsewhere.
        if (!OperatingSystem.IsWindows())
            return;

        const string plaintext = "secret-live-key-9f2";
        var ciphertext = DpapiSecretStore.Encrypt(plaintext);
        ciphertext.Should().StartWith("dpapi:");

        var (validator, handler) = CreateValidator();
        var (store, defaults) = CreateStoreWith(ciphertext);

        await SettingsEndpoints.ValidateAsync(EmptyBodyContext(), validator, store, defaults, CancellationToken.None);

        handler.LastUri.Should().NotBeNull();
        var query = handler.LastUri!.Query;
        query.Should().Contain(Uri.EscapeDataString(plaintext), "the decrypted key must reach Rumble");
        query.Should().NotContain("dpapi", "ciphertext must never be sent");
    }
}
