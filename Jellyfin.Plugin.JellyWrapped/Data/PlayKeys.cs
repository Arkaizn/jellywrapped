using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.JellyWrapped.Data;

/// <summary>
/// Identifies tracks and albums by what they are rather than by their library item: the same song
/// present twice (two files, or a file re-imported under a new name) has a different item id per copy.
/// </summary>
internal static class PlayKeys
{
    public static string Track(string? name, string? album, IEnumerable<string> artists)
        => string.Join('|', Normalize(name), Normalize(album), Artists(artists));

    public static string Track(PlayRecord record) => Track(record.Name, record.ParentName, record.Artists);

    /// <summary>
    /// Identifies an album by its name and album artist. Without album artists (plays recorded before they
    /// were kept, deleted items) the album item is used, so that a compilation is not split by track artist.
    /// </summary>
    /// <param name="record">The play.</param>
    /// <returns>The key.</returns>
    public static string Album(PlayRecord record)
        => record.AlbumArtists.Length > 0
            ? Normalize(record.ParentName) + "|" + Artists(record.AlbumArtists)
            : record.ParentId?.ToString("N") ?? Normalize(record.ParentName) + "|" + Artists(record.Artists);

    /// <summary>
    /// Joins the artists in order, as Playback Reporting writes them: "Tyler, The Creator" stays one artist
    /// whether it comes from the library or from a stored "Artist - Track (Album)" name. Taggers that
    /// write one "A; B" or "A,B" artist instead of two are treated the same.
    /// </summary>
    private static string Artists(IEnumerable<string> artists)
        => Normalize(string.Join(", ", artists).Replace(';', ',').Replace(",", ", ", StringComparison.Ordinal));

    private static string Normalize(string? value)
        => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
