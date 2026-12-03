namespace Jellyfin.Plugin.JellyWrapped.Configuration;

/// <summary>
/// Where the plays used to build the recaps come from.
/// </summary>
public enum HistorySource
{
    /// <summary>The Playback Reporting plugin's database, read directly.</summary>
    PlaybackReporting,

    /// <summary>The plugin's own playback tracker.</summary>
    BuiltIn
}
