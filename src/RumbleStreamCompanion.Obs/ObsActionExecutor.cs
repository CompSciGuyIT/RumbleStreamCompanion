using Microsoft.Extensions.Logging;
using OBSWebsocketDotNet;

namespace RumbleStreamCompanion.Obs;

/// <summary>
/// Maps internal action names (used in <c>AlertRule.ObsActions</c> configuration) to
/// concrete obs-websocket 5.x requests via the <see cref="OBSWebsocket"/> client.
///
/// Supported actions:
///   RefreshBrowserSourceCache — calls <c>PressInputPropertiesButton(inputName, "refreshnocache")</c>
///   ShowSceneItem — calls <c>SetSceneItemEnabled(sceneName, sceneItemId, true)</c>
///   HideSceneItem — calls <c>SetSceneItemEnabled(sceneName, sceneItemId, false)</c>
///   SetInputMute — calls <c>SetInputMute(inputName, true)</c>
///   UnmuteInput — calls <c>SetInputMute(inputName, false)</c>
///   TriggerHotkeyByName — calls <c>TriggerHotkeyByName(hotkeyName)</c>
///
/// Target name format varies by action (see <see cref="ExecuteAsync"/> documentation).
/// </summary>
public sealed class ObsActionExecutor
{
    private readonly OBSWebsocket _obs;
    private readonly SceneItemIdCache _sceneItemIdCache;
    private readonly ILogger<ObsActionExecutor> _logger;

    public ObsActionExecutor(
        OBSWebsocket obs,
        SceneItemIdCache sceneItemIdCache,
        ILogger<ObsActionExecutor> logger)
    {
        _obs = obs;
        _sceneItemIdCache = sceneItemIdCache;
        _logger = logger;
    }

    /// <summary>
    /// Executes an OBS action by name.
    ///
    /// Target name format per action:
    ///   RefreshBrowserSourceCache — targetName is the input (source) name, e.g. <c>"AlertOverlay"</c>
    ///   ShowSceneItem / HideSceneItem — targetName is <c>"SceneName:SourceName"</c>
    ///   SetInputMute / UnmuteInput — targetName is the input (source) name
    ///   TriggerHotkeyByName — targetName is the hotkey name, e.g. <c>"OBSBasic.Transition"</c>
    /// </summary>
    public Task ExecuteAsync(string actionName, string targetName, CancellationToken cancellationToken)
    {
        switch (actionName)
        {
            case "RefreshBrowserSourceCache":
                return RefreshBrowserSourceCacheAsync(targetName);

            case "ShowSceneItem":
                return SetSceneItemVisibilityAsync(targetName, enabled: true);

            case "HideSceneItem":
                return SetSceneItemVisibilityAsync(targetName, enabled: false);

            case "SetInputMute":
                return SetInputMuteAsync(targetName, muted: true);

            case "UnmuteInput":
                return SetInputMuteAsync(targetName, muted: false);

            case "TriggerHotkeyByName":
                return TriggerHotkeyAsync(targetName);

            default:
                _logger.LogWarning("Unknown OBS action: {ActionName}. Skipping.", actionName);
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Calls <c>PressInputPropertiesButton</c> to refresh a browser source's cache.
    /// Only works on browser-type inputs.
    /// </summary>
    private Task RefreshBrowserSourceCacheAsync(string inputName)
    {
        _logger.LogDebug("OBS: RefreshBrowserSourceCache for input {InputName}", inputName);
        _obs.PressInputPropertiesButton(inputName, "refreshnocache");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Resolves a scene item ID (cached) and calls <c>SetSceneItemEnabled</c>.
    /// Target format: <c>"SceneName:SourceName"</c>.
    /// </summary>
    private Task SetSceneItemVisibilityAsync(string target, bool enabled)
    {
        var (sceneName, sourceName) = ParseSceneTarget(target);
        if (string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(sourceName))
        {
            _logger.LogWarning(
                "OBS: Invalid ShowSceneItem/HideSceneItem target format: '{Target}'. Expected 'SceneName:SourceName'.",
                target);
            return Task.CompletedTask;
        }

        var sceneItemId = _sceneItemIdCache.GetOrResolve(sceneName, sourceName, _obs);
        if (sceneItemId < 0)
        {
            _logger.LogWarning(
                "OBS: Could not resolve scene item ID for scene '{SceneName}', source '{SourceName}'. Skipping.",
                sceneName, sourceName);
            return Task.CompletedTask;
        }

        _logger.LogDebug(
            "OBS: SetSceneItemEnabled — scene={SceneName}, itemId={ItemId}, enabled={Enabled}",
            sceneName, sceneItemId, enabled);

        _obs.SetSceneItemEnabled(sceneName, sceneItemId, enabled);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Calls <c>SetInputMute</c> on the specified input.
    /// </summary>
    private Task SetInputMuteAsync(string inputName, bool muted)
    {
        _logger.LogDebug("OBS: SetInputMute — input={InputName}, muted={Muted}", inputName, muted);
        _obs.SetInputMute(inputName, muted);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Calls <c>TriggerHotkeyByName</c> with the given hotkey name.
    /// </summary>
    private Task TriggerHotkeyAsync(string hotkeyName)
    {
        _logger.LogDebug("OBS: TriggerHotkeyByName — hotkey={HotkeyName}", hotkeyName);
        _obs.TriggerHotkeyByName(hotkeyName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Parses <c>"SceneName:SourceName"</c> into its two parts.
    /// Returns empty strings if the format is invalid.
    /// </summary>
    private static (string sceneName, string sourceName) ParseSceneTarget(string target)
    {
        var colonIndex = target.IndexOf(':');
        if (colonIndex <= 0 || colonIndex >= target.Length - 1)
            return (string.Empty, string.Empty);

        return (target[..colonIndex], target[(colonIndex + 1)..]);
    }
}
