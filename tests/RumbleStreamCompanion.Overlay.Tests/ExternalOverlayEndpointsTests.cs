using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RumbleStreamCompanion.Api;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Overlay;

namespace RumbleStreamCompanion.Overlay.Tests;

public class ExternalOverlayEndpointsTests : IAsyncLifetime
{
    private readonly IOverlayHost _overlayHost;
    private HttpClient _client = null!;
    private WebApplication _app = null!;

    public ExternalOverlayEndpointsTests()
    {
        _overlayHost = Substitute.For<IOverlayHost>();
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_overlayHost);
        builder.Services.Configure<OverlayOptions>(o => o.ExternalApiToken = "test-token");

        _app = builder.Build();
        _app.UseMiddleware<ExternalApiAuthMiddleware>();
        _app.MapExternalOverlayEndpoints();
        await _app.StartAsync();

        _client = _app.GetTestClient();
        _client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "test-token");
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task ValidInfoTemplate_Returns202()
    {
        var content = JsonContent.Create(new { template = "info", payload = new { title = "Test", body = "Hello" }, durationMs = 5000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await _overlayHost.Received(1).BroadcastRawAsync(
            "ExternalOverlay", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ValidAlertTemplate_Returns202()
    {
        var content = JsonContent.Create(new { template = "alert", payload = new { icon = "!", title = "Warning", body = "Something happened" }, durationMs = 3000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task ValidImageTemplate_Returns202()
    {
        var content = JsonContent.Create(new { template = "image", payload = new { imageUrl = "https://example.com/img.png", caption = "Test" }, durationMs = 4000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task UnknownTemplate_Returns400()
    {
        var content = JsonContent.Create(new { template = "unknown", payload = new { }, durationMs = 5000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("Unknown template");
    }

    [Fact]
    public async Task EmptyTemplate_Returns400()
    {
        var content = JsonContent.Create(new { template = "", payload = new { }, durationMs = 5000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body_Should_Contain(response, "Template is required");
    }

    [Fact]
    public async Task ZeroDurationMs_Returns400()
    {
        var content = JsonContent.Create(new { template = "info", payload = new { title = "Test" }, durationMs = 0 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body_Should_Contain(response, "DurationMs must be greater than zero");
    }

    [Fact]
    public async Task NegativeDurationMs_Returns400()
    {
        var content = JsonContent.Create(new { template = "info", payload = new { title = "Test" }, durationMs = -1 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task OversizedPayload_Returns400()
    {
        var largeValue = new string('x', 5000);
        var content = JsonContent.Create(new { template = "info", payload = new { body = largeValue }, durationMs = 5000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body_Should_Contain(response, "exceeds maximum size");
    }

    [Fact]
    public async Task NoAuthHeader_Returns401()
    {
        _client.DefaultRequestHeaders.Authorization = null;
        var content = JsonContent.Create(new { template = "info", payload = new { title = "Test" }, durationMs = 5000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WrongToken_Returns401()
    {
        _client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "wrong");
        var content = JsonContent.Create(new { template = "info", payload = new { title = "Test" }, durationMs = 5000 });

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task InvalidJson_Returns400()
    {
        var content = new StringContent("not json", Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/external/overlay", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async void body_Should_Contain(HttpResponseMessage response, string expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain(expected);
    }
}
