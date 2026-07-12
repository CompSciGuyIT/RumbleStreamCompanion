using System.Net;
using Microsoft.AspNetCore.Http;

namespace RumbleStreamCompanion.Api;

/// <summary>
/// Access control for the <c>/api/settings</c> surface (contracts B3). State-changing methods
/// (anything that is not a read) arriving from a NON-loopback remote must carry the existing
/// <c>Overlay.ExternalApiToken</c> bearer — the same token the <c>/api/external/*</c> middleware
/// enforces. Loopback callers (the dashboard runs loopback on the workstation) and all reads are
/// unchanged, so Sentinel's read-only state polling and the local dashboard are unaffected.
///
/// <para>The decision is split into two pure functions so the policy is unit-testable without a
/// live host; the endpoint filter in <see cref="SettingsEndpoints"/> wires them to the request.</para>
/// </summary>
public static class SettingsWriteGuard
{
    /// <summary>
    /// True iff this request must present the external bearer: a state-changing method
    /// (not GET/HEAD/OPTIONS) from a non-loopback remote. A null remote (in-process/tests) is
    /// treated as local, not remote — it is never forced to authenticate.
    /// </summary>
    public static bool RequiresExternalAuth(string method, IPAddress? remoteIp)
    {
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
            return false;
        return remoteIp is not null && !IPAddress.IsLoopback(remoteIp);
    }

    /// <summary>
    /// Validate the <c>Authorization</c> header against the configured token, mirroring
    /// <c>ExternalApiAuthMiddleware</c> exactly (403 when no token is configured — the surface is
    /// then unreachable by design; 401 for a missing/malformed/incorrect bearer). Returns
    /// <c>null</c> when the request is authorized.
    /// </summary>
    public static (int Status, string Message)? CheckBearer(string? authorizationHeader, string? expectedToken)
    {
        if (string.IsNullOrWhiteSpace(expectedToken))
            return (StatusCodes.Status403Forbidden, "External API token is not configured.");

        var authorization = authorizationHeader ?? string.Empty;
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return (StatusCodes.Status401Unauthorized, "Bearer token required.");

        var provided = authorization["Bearer ".Length..].Trim();
        if (!string.Equals(provided, expectedToken, StringComparison.Ordinal))
            return (StatusCodes.Status401Unauthorized, "Invalid token.");

        return null;
    }
}
