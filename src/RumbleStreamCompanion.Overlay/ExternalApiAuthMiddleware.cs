using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;

namespace RumbleStreamCompanion.Overlay;

/// <summary>
/// Middleware that enforces bearer-token authentication on <c>/api/external/*</c> endpoints.
/// When <see cref="OverlayOptions.BindTailnet"/> is <c>true</c>, all requests to the
/// external API surface must carry a valid <c>Authorization: Bearer {token}</c> header.
/// When tailnet binding is off (loopback-only), auth is still enforced if a token is
/// configured — this allows local testing of the auth flow.
/// </summary>
public sealed class ExternalApiAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExternalApiAuthMiddleware> _logger;

    public ExternalApiAuthMiddleware(RequestDelegate next, ILogger<ExternalApiAuthMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IOptions<OverlayOptions> options)
    {
        var path = context.Request.Path;

        if (!path.StartsWithSegments("/api/external", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var overlayOpts = options.Value;
        var expectedToken = overlayOpts.ExternalApiToken;

        // If no token is configured, external API endpoints are unreachable by design.
        // This prevents accidental exposure when BindTailnet is off and no token is set.
        if (string.IsNullOrWhiteSpace(expectedToken))
        {
            _logger.LogWarning(
                "Request to {Path} rejected — Overlay.ExternalApiToken is not configured", path);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("External API is not configured.");
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Bearer token required.");
            return;
        }

        var providedToken = authorization["Bearer ".Length..].Trim();
        if (!string.Equals(providedToken, expectedToken, StringComparison.Ordinal))
        {
            _logger.LogWarning("Invalid bearer token on request to {Path}", path);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Invalid token.");
            return;
        }

        await _next(context);
    }
}
