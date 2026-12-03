using System;
using System.Linq;
using Jellyfin.Plugin.JellyWrapped.Data;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using AudioItem = MediaBrowser.Controller.Entities.Audio.Audio;

namespace Jellyfin.Plugin.JellyWrapped.Tracking;

/// <summary>
/// Builds <see cref="PlayRecord"/>s from library items.
/// </summary>
internal static class PlayRecordFactory
{
    /// <summary>
    /// A play counts for at most this many times the item's runtime (leaves room for seeking back).
    /// </summary>
    public const double MaxRuntimeFactor = 1.25;

    /// <summary>
    /// Limits a play's duration to what the item can actually take. Clients that leave a play paused
    /// or never send "stopped" make Playback Reporting log days of time for a three minute track.
    /// </summary>
    /// <param name="seconds">The duration that was logged.</param>
    /// <param name="kind">The kind of item.</param>
    /// <param name="runtimeSeconds">The item's runtime, when known.</param>
    /// <returns>The duration to count.</returns>
    public static int CapSeconds(long seconds, PlayKind kind, int? runtimeSeconds)
    {
        double max = runtimeSeconds is { } runtime && runtime > 0
            ? runtime * MaxRuntimeFactor
            : kind == PlayKind.Audio ? TimeSpan.FromHours(1).TotalSeconds : TimeSpan.FromHours(6).TotalSeconds;
        return (int)Math.Clamp(seconds, 0, max);
    }

    public static PlayKind? GetKind(BaseItem item) => item switch
    {
        AudioItem => PlayKind.Audio,
        Movie => PlayKind.Movie,
        Episode => PlayKind.Episode,
        _ => null
    };

    public static PlayRecord? Create(BaseItem item, Guid userId, DateTime startedUtc, int seconds, PlaySource source, string id, string? clientName = null)
    {
        if (GetKind(item) is not { } kind)
        {
            return null;
        }

        var record = new PlayRecord
        {
            Id = id,
            UserId = userId,
            ItemId = item.Id,
            Kind = kind,
            Source = source,
            StartedUtc = startedUtc,
            Seconds = seconds,
            Name = item.Name ?? string.Empty,
            Genres = item.Genres ?? [],
            Studios = item.Studios ?? [],
            RuntimeSeconds = item.RunTimeTicks is { } ticks ? (int)TimeSpan.FromTicks(ticks).TotalSeconds : null,
            ProductionYear = item.ProductionYear,
            ClientName = clientName
        };

        switch (item)
        {
            case AudioItem audio:
                record.Artists = (audio.Artists.Count > 0 ? audio.Artists : audio.AlbumArtists).ToArray();
                record.AlbumArtists = audio.AlbumArtists.ToArray();
                record.ParentName = audio.Album;
                record.ParentId = audio.AlbumEntity?.Id;
                break;
            case Episode episode:
                record.ParentId = episode.SeriesId == Guid.Empty ? null : episode.SeriesId;
                record.ParentName = episode.SeriesName;
                if (record.Genres.Length == 0 && episode.Series is { } series)
                {
                    record.Genres = series.Genres ?? [];
                }

                if (record.Studios.Length == 0 && episode.Series is { } show)
                {
                    record.Studios = show.Studios ?? [];
                }

                break;
        }

        return record;
    }
}
