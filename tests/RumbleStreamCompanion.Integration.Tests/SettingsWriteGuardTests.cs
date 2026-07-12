using System.Net;
using Microsoft.AspNetCore.Http;
using RumbleStreamCompanion.Api;

namespace RumbleStreamCompanion.Integration.Tests;

/// <summary>B3 — the /api/settings tailnet write-hardening policy (pure decision functions).</summary>
public class SettingsWriteGuardTests
{
    private static readonly IPAddress Tailnet = IPAddress.Parse("100.64.0.20");

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public void Reads_NeverRequireAuth_EvenFromNonLoopback(string method)
        => Assert.False(SettingsWriteGuard.RequiresExternalAuth(method, Tailnet));

    [Theory]
    [InlineData("PUT")]
    [InlineData("POST")]
    [InlineData("DELETE")]
    public void Writes_FromLoopback_DoNotRequireAuth(string method)
    {
        Assert.False(SettingsWriteGuard.RequiresExternalAuth(method, IPAddress.Loopback));      // 127.0.0.1
        Assert.False(SettingsWriteGuard.RequiresExternalAuth(method, IPAddress.IPv6Loopback));  // ::1
    }

    [Fact]
    public void Writes_FromNullRemote_TreatedAsLocal_DoNotRequireAuth()
        => Assert.False(SettingsWriteGuard.RequiresExternalAuth("PUT", null));

    [Theory]
    [InlineData("PUT")]
    [InlineData("POST")]
    public void Writes_FromNonLoopback_RequireAuth(string method)
        => Assert.True(SettingsWriteGuard.RequiresExternalAuth(method, Tailnet));

    [Fact]
    public void CheckBearer_NoTokenConfigured_Is403()
    {
        var r = SettingsWriteGuard.CheckBearer("Bearer whatever", null);
        Assert.NotNull(r);
        Assert.Equal(StatusCodes.Status403Forbidden, r!.Value.Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("token-without-scheme")]
    [InlineData("Basic abc")]
    public void CheckBearer_MissingOrMalformedBearer_Is401(string? header)
    {
        var r = SettingsWriteGuard.CheckBearer(header, "secret");
        Assert.NotNull(r);
        Assert.Equal(StatusCodes.Status401Unauthorized, r!.Value.Status);
    }

    [Fact]
    public void CheckBearer_WrongToken_Is401()
    {
        var r = SettingsWriteGuard.CheckBearer("Bearer wrong", "secret");
        Assert.NotNull(r);
        Assert.Equal(StatusCodes.Status401Unauthorized, r!.Value.Status);
    }

    [Fact]
    public void CheckBearer_CorrectToken_IsAuthorized()
        => Assert.Null(SettingsWriteGuard.CheckBearer("Bearer secret", "secret"));
}
