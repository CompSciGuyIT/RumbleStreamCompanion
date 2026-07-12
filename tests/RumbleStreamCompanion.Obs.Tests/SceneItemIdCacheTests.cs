using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace RumbleStreamCompanion.Obs.Tests;

public class SceneItemIdCacheTests
{
    private readonly SceneItemIdCache _cache;

    public SceneItemIdCacheTests()
    {
        _cache = new SceneItemIdCache(NullLogger<SceneItemIdCache>.Instance);
    }

    [Fact]
    public void Count_InitiallyZero()
    {
        _cache.Count.Should().Be(0);
    }

    [Fact]
    public void Clear_EmptyCache_DoesNotThrow()
    {
        var act = () => _cache.Clear();
        act.Should().NotThrow();
    }

    [Fact]
    public void Clear_ResetsCountToZero()
    {
        // We can't easily populate the cache without a real OBSWebsocket,
        // but we can verify that Clear on an empty cache works correctly.
        _cache.Clear();
        _cache.Count.Should().Be(0);
    }
}
