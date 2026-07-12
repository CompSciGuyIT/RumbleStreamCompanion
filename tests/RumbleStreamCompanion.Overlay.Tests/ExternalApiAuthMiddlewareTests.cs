using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Overlay;

namespace RumbleStreamCompanion.Overlay.Tests;

public class ExternalApiAuthMiddlewareTests
{
    private const string ValidToken = "test-secret-token";

    private static ExternalApiAuthMiddleware CreateMiddleware(RequestDelegate next)
    {
        var logger = Substitute.For<ILogger<ExternalApiAuthMiddleware>>();
        return new ExternalApiAuthMiddleware(next, logger);
    }

    private static IOptions<OverlayOptions> CreateOptions(string? token = ValidToken)
    {
        return Options.Create(new OverlayOptions { ExternalApiToken = token });
    }

    private static DefaultHttpContext CreateContext(string path, string? bearerToken = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        if (bearerToken is not null)
            context.Request.Headers.Authorization = $"Bearer {bearerToken}";
        return context;
    }

    [Fact]
    public async Task NonExternalPath_PassesThrough()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/api/settings");

        await middleware.InvokeAsync(context, CreateOptions());

        called.Should().BeTrue();
    }

    [Fact]
    public async Task ExternalPath_ValidToken_PassesThrough()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/api/external/overlay", ValidToken);

        await middleware.InvokeAsync(context, CreateOptions());

        called.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task ExternalPath_NoAuthHeader_Returns401()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/api/external/overlay");

        await middleware.InvokeAsync(context, CreateOptions());

        called.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task ExternalPath_WrongToken_Returns401()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/api/external/overlay", "wrong-token");

        await middleware.InvokeAsync(context, CreateOptions());

        called.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task ExternalPath_NoTokenConfigured_Returns403()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/api/external/overlay", ValidToken);

        await middleware.InvokeAsync(context, CreateOptions(token: null));

        called.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task ExternalPath_EmptyTokenConfigured_Returns403()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/api/external/overlay", ValidToken);

        await middleware.InvokeAsync(context, CreateOptions(token: ""));

        called.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task ExternalPath_CaseInsensitivePath_StillChecksAuth()
    {
        var called = false;
        var middleware = CreateMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = CreateContext("/API/EXTERNAL/overlay");

        await middleware.InvokeAsync(context, CreateOptions());

        called.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }
}
