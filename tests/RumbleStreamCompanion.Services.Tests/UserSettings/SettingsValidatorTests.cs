using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using RumbleStreamCompanion.Services.UserSettings;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

public class SettingsValidatorTests
{
    [Fact]
    public async Task ValidateRumbleAsync_ReturnsFailure_WhenKeyIsEmpty()
    {
        var validator = BuildValidator(HttpStatusCode.OK);
        var result = await validator.ValidateRumbleAsync("", null);

        result.Ok.Should().BeFalse();
        result.Message.Should().Contain("required");
    }

    [Fact]
    public async Task ValidateRumbleAsync_ReturnsOk_For200Response()
    {
        var validator = BuildValidator(HttpStatusCode.OK);
        var result = await validator.ValidateRumbleAsync("valid-key", "https://rumble.com");

        result.Ok.Should().BeTrue();
        result.HttpStatus.Should().Be(200);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ValidateRumbleAsync_FailsOn401And403(HttpStatusCode code)
    {
        var validator = BuildValidator(code);
        var result = await validator.ValidateRumbleAsync("bad-key", null);

        result.Ok.Should().BeFalse();
        result.Message.ToLower().Should().Contain("unauthorized");
    }

    [Fact]
    public async Task ValidateRumbleAsync_FailsOn400WithMalformedMessage()
    {
        var validator = BuildValidator(HttpStatusCode.BadRequest);
        var result = await validator.ValidateRumbleAsync("broken-key", null);

        result.Ok.Should().BeFalse();
        result.HttpStatus.Should().Be(400);
        result.Message.ToLower().Should().Contain("malformed");
    }

    [Fact]
    public async Task ValidateRumbleAsync_FailsOn500()
    {
        var validator = BuildValidator(HttpStatusCode.InternalServerError);
        var result = await validator.ValidateRumbleAsync("any-key", null);

        result.Ok.Should().BeFalse();
        result.HttpStatus.Should().Be(500);
    }

    [Fact]
    public async Task ValidateRumbleAsync_UsesFullUrl_WhenApiKeyLooksLikeUrl()
    {
        var capturedUrls = new List<string>();
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Callback<HttpRequestMessage, CancellationToken>((req, _) =>
                capturedUrls.Add(req.RequestUri!.ToString()))
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK));

        var factory = BuildFactory(handler.Object);
        var validator = new SettingsValidator(factory, NullLogger<SettingsValidator>.Instance);

        await validator.ValidateRumbleAsync(
            "https://rumble.com/-livestream-api/get-data?key=abc",
            "https://example.com");

        capturedUrls.Should().ContainSingle();
        capturedUrls[0].Should().Be("https://rumble.com/-livestream-api/get-data?key=abc");
    }

    // ── Helpers ───────────────────────────────────────────────────

    private static SettingsValidator BuildValidator(HttpStatusCode status)
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(status));

        var factory = BuildFactory(handler.Object);
        return new SettingsValidator(factory, NullLogger<SettingsValidator>.Instance);
    }

    private static IHttpClientFactory BuildFactory(HttpMessageHandler handler)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
               .Returns(() => new HttpClient(handler, disposeHandler: false));
        return factory.Object;
    }
}
