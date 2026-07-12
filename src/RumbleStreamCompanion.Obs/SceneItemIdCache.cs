using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using OBSWebsocketDotNet;

namespace RumbleStreamCompanion.Obs;

/// <summary>
/// Caches scene item IDs resolved via <c>GetSceneItemId</c> to avoid repeated lookups.
/// Scene items in obs-websocket 5.x are identified by integer ID (not by name), so the
/// first <c>ShowSceneItem</c> or <c>HideSceneItem</c> call for a given (sceneName, sourceName)
/// pair resolves the ID and caches it.
///
/// The cache is invalidated on OBS reconnection (call <see cref="Clear"/>).
/// </summary>
public sealed class SceneItemIdCache
{
    private readonly ConcurrentDictionary<(string sceneName, string sourceName), int> _cache = new();
    private readonly ILogger<SceneItemIdCache> _logger;

    public SceneItemIdCache(ILogger<SceneItemIdCache> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Returns the cached scene item ID, or resolves it via <paramref name="obs"/> and caches the result.
    /// Returns <c>-1</c> if resolution fails.
    /// </summary>
    public int GetOrResolve(string sceneName, string sourceName, OBSWebsocket obs)
    {
        var key = (sceneName, sourceName);

        if (_cache.TryGetValue(key, out var cachedId))
            return cachedId;

        try
        {
            // searchOffset: 0 means search from the beginning of the scene item list.
            var itemId = obs.GetSceneItemId(sceneName, sourceName, 0);

            _logger.LogDebug(
                "Resolved scene item ID: scene={SceneName}, source={SourceName} → itemId={ItemId}",
                sceneName, sourceName, itemId);

            _cache[key] = itemId;
            return itemId;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to resolve scene item ID for scene={SceneName}, source={SourceName}",
                sceneName, sourceName);
            return -1;
        }
    }

    /// <summary>
    /// Clears all cached scene item IDs. Call this when OBS reconnects, as IDs may change
    /// if the user has modified scenes while disconnected.
    /// </summary>
    public void Clear()
    {
        var count = _cache.Count;
        _cache.Clear();
        _logger.LogInformation("Scene item ID cache cleared ({Count} entries removed)", count);
    }

    /// <summary>The number of cached entries, for diagnostics.</summary>
    public int Count => _cache.Count;
}
