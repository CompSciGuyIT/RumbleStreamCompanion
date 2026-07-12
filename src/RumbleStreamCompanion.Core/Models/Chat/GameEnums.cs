namespace RumbleStreamCompanion.Core.Models.Chat;

/// <summary>The kind of chat game currently running (or <see cref="None"/>).</summary>
public enum GameType
{
    None,
    WordScramble,
    Trivia,
    Prediction
}

/// <summary>The lifecycle phase of a chat game.</summary>
public enum GamePhase
{
    Idle,
    Running,

    /// <summary>
    /// Reserved for V1.5 "lock votes" support on predictions. NOT used in V1 — prediction
    /// voting stays open (<see cref="Running"/>) until the streamer resolves it.
    /// </summary>
    AwaitingResolution,

    Ended
}
