namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>Configuration for the <c>!command</c> subsystem (section <c>ChatCommands</c>).</summary>
public sealed class ChatCommandOptions
{
    public const string SectionName = "ChatCommands";

    /// <summary>Master switch for <c>!commands</c>. Games still see chat when this is false.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Command prefix character(s).</summary>
    public string Prefix { get; set; } = "!";

    /// <summary>Minimum gap between any two firings of the same command (all users).</summary>
    public int GlobalCooldownMs { get; set; } = 2000;

    /// <summary>Minimum gap per (command, user).</summary>
    public int PerUserCooldownMs { get; set; } = 10000;

    /// <summary>Badges allowed to run mod-only (sub)commands.</summary>
    public string[] ModeratorBadges { get; set; } = ["admin", "moderator"];

    /// <summary>Built-in command names to disable, e.g. <c>["hype"]</c>.</summary>
    public string[] DisabledCommands { get; set; } = [];
}
