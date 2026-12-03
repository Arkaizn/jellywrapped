using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.JellyWrapped.Configuration;

namespace Jellyfin.Plugin.JellyWrapped.Data;

/// <summary>
/// The play history used to build recaps: Playback Reporting's database or the plugin's own tracker,
/// depending on the configuration.
/// </summary>
internal sealed class PlayHistory
{
    private readonly PlayHistoryStore _store;
    private readonly PlaybackReportingSource _playbackReporting;

    public PlayHistory(PlayHistoryStore store, PlaybackReportingSource playbackReporting)
    {
        _store = store;
        _playbackReporting = playbackReporting;
    }

    /// <summary>
    /// Gets the configured source.
    /// </summary>
    public static HistorySource Source => Plugin.Instance?.Configuration.Source ?? HistorySource.PlaybackReporting;

    private static bool UsePlaybackReporting => Source == HistorySource.PlaybackReporting;

    /// <summary>
    /// Gets a value that changes whenever the history changes, usable as a cache key.
    /// </summary>
    public long Version => UsePlaybackReporting ? _playbackReporting.Version : _store.Version;

    /// <summary>
    /// Gets the date since which plays are known.
    /// </summary>
    public DateTime TrackingSinceUtc => UsePlaybackReporting
        ? _playbackReporting.GetFirstPlayUtc() ?? DateTime.UtcNow
        : _store.TrackingSinceUtc;

    /// <summary>
    /// Gets the last error met while reading Playback Reporting's database, if any.
    /// </summary>
    public string? Error => UsePlaybackReporting
        ? _playbackReporting.Available ? _playbackReporting.LastError : "Playback Reporting database not found"
        : null;

    /// <summary>
    /// Returns the plays whose UTC start falls in one of the given years.
    /// </summary>
    /// <param name="years">The UTC years.</param>
    /// <returns>The plays. Do not modify the list.</returns>
    public List<PlayRecord> GetYears(params int[] years)
        => UsePlaybackReporting ? _playbackReporting.GetYears(years) : _store.GetYears(years);

    /// <summary>
    /// Counts plays by year.
    /// </summary>
    /// <returns>Plays by year.</returns>
    public SortedDictionary<int, int> CountByYear()
        => UsePlaybackReporting ? _playbackReporting.CountByYear() : _store.CountByYear();

    /// <summary>
    /// Lists the years in which a user played something (approximately: around New Year, the time zone matters).
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>The years.</returns>
    public HashSet<int> GetUserYears(Guid userId)
    {
        if (UsePlaybackReporting)
        {
            return _playbackReporting.GetUserYears(userId);
        }

        var years = _store.CountByYear().Keys.ToArray();
        return _store.GetYears(years).Where(r => r.UserId == userId).Select(r => r.StartedUtc.Year).ToHashSet();
    }
}
