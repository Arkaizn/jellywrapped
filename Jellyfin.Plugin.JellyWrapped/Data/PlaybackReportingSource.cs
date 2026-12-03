using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.JellyWrapped.Tracking;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using AudioItem = MediaBrowser.Controller.Entities.Audio.Audio;

namespace Jellyfin.Plugin.JellyWrapped.Data;

/// <summary>
/// Reads plays straight from the Playback Reporting plugin's database (<c>playback_reporting.db</c>), read-only.
/// Playback Reporting keeps updating a play's duration while it is in progress, so rows are read
/// again whenever the database changes instead of being copied once.
/// </summary>
internal sealed partial class PlaybackReportingSource
{
    private static readonly TimeSpan _cacheDuration = TimeSpan.FromMinutes(2);

    private readonly string _dbPath;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<PlaybackReportingSource> _logger;
    private readonly ConcurrentDictionary<string, (long Version, DateTime At, List<PlayRecord> Records)> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, BaseItem?> _items = new();
    private readonly ConcurrentDictionary<string, BaseItem?> _liveCopies = new(StringComparer.Ordinal);
    private long _itemsVersion;

    public PlaybackReportingSource(IApplicationPaths applicationPaths, ILibraryManager libraryManager, ILogger<PlaybackReportingSource> logger)
    {
        _dbPath = Path.Combine(applicationPaths.DataPath, "playback_reporting.db");
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets a value indicating whether the Playback Reporting database exists.
    /// </summary>
    public bool Available => File.Exists(_dbPath);

    /// <summary>
    /// Gets the last error met while reading the database, if any.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Gets a value that changes whenever the database is written to.
    /// </summary>
    public long Version
    {
        get
        {
            long Ticks(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
            return Ticks(_dbPath) ^ Ticks(_dbPath + "-wal");
        }
    }

    /// <summary>
    /// Gets the date of the first play recorded by Playback Reporting, or null when there is none.
    /// </summary>
    /// <returns>The date, in UTC.</returns>
    public DateTime? GetFirstPlayUtc()
    {
        var first = Query("SELECT MIN(DateCreated) FROM PlaybackActivity", null, r => r.IsDBNull(0) ? null : r.GetString(0)).FirstOrDefault();
        return first is not null && TryParseDate(first, out var utc) ? utc : null;
    }

    /// <summary>
    /// Counts the plays of each (server local) year.
    /// </summary>
    /// <returns>Plays by year.</returns>
    public SortedDictionary<int, int> CountByYear()
    {
        var result = new SortedDictionary<int, int>();
        foreach (var (year, count) in Query(
            "SELECT substr(DateCreated, 1, 4), COUNT(1) FROM PlaybackActivity GROUP BY 1",
            null,
            r => (r.GetString(0), r.GetInt32(1))))
        {
            if (int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var y))
            {
                result[y] = count;
            }
        }

        return result;
    }

    /// <summary>
    /// Lists the (server local) years in which a user played something.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>The years.</returns>
    public HashSet<int> GetUserYears(Guid userId)
    {
        var years = Query(
            "SELECT DISTINCT substr(DateCreated, 1, 4) FROM PlaybackActivity WHERE UserId = $user",
            cmd => cmd.Parameters.AddWithValue("$user", userId.ToString("N")),
            r => r.GetString(0));
        return years
            .Select(y => int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0)
            .Where(y => y > 0)
            .ToHashSet();
    }

    /// <summary>
    /// Returns the plays whose UTC start falls in one of the given years.
    /// </summary>
    /// <param name="years">The UTC years.</param>
    /// <returns>The plays.</returns>
    public List<PlayRecord> GetYears(params int[] years)
    {
        if (years.Length == 0)
        {
            return [];
        }

        var version = Version;
        if (Interlocked.Exchange(ref _itemsVersion, version) != version)
        {
            // Items may have been renamed or retagged since: look them up again.
            _items.Clear();
            _liveCopies.Clear();
        }

        var config = Plugin.Instance?.Configuration;
        var minAudio = config?.MinAudioSeconds ?? 30;
        var minVideo = config?.MinVideoSeconds ?? 120;
        var key = string.Create(CultureInfo.InvariantCulture, $"{string.Join(',', years.Order())}|{minAudio}|{minVideo}");
        if (_cache.TryGetValue(key, out var cached) && cached.Version == version && DateTime.UtcNow - cached.At < _cacheDuration)
        {
            return cached.Records;
        }

        // DateCreated is the server's local time: take a day of margin on each side, then filter on UTC.
        var from = new DateTime(years.Min(), 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = new DateTime(years.Max(), 12, 31, 0, 0, 0, DateTimeKind.Unspecified).AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var wanted = years.ToHashSet();
        var records = new List<PlayRecord>();
        var rows = Query(
            "SELECT rowid, DateCreated, UserId, ItemId, ItemType, ItemName, ClientName, PlayDuration FROM PlaybackActivity "
                + "WHERE DateCreated >= $from AND DateCreated < $to",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$from", from);
                cmd.Parameters.AddWithValue("$to", to);
            },
            r => new Row(
                r.GetInt64(0),
                r.IsDBNull(1) ? string.Empty : r.GetString(1),
                r.IsDBNull(2) ? string.Empty : r.GetString(2),
                r.IsDBNull(3) ? string.Empty : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? 0 : r.GetInt64(7)));

        foreach (var row in rows)
        {
            if (!TryParseDate(row.DateCreated, out var startedUtc)
                || !wanted.Contains(startedUtc.Year)
                || !Guid.TryParse(row.UserId, out var userId))
            {
                continue;
            }

            // Negative durations (int overflow in Playback Reporting) become 0 and are dropped as too short.
            var seconds = (int)Math.Clamp(row.PlayDuration, 0, int.MaxValue);
            var id = "pr:" + row.RowId.ToString(CultureInfo.InvariantCulture);
            var record = Guid.TryParse(row.ItemId, out var itemId) && (GetItem(itemId) ?? FindLiveCopy(row)) is { } item
                ? PlayRecordFactory.Create(item, userId, startedUtc, seconds, PlaySource.PlaybackReporting, id, row.ClientName)
                : FromDeletedItem(row, itemId, userId, startedUtc, seconds, id);
            if (record is null || seconds < (record.Kind == PlayKind.Audio ? minAudio : minVideo))
            {
                continue;
            }

            record.Seconds = PlayRecordFactory.CapSeconds(seconds, record.Kind, record.RuntimeSeconds);

            records.Add(record);
        }

        _cache[key] = (version, DateTime.UtcNow, records);
        return records;
    }

    private static bool TryParseDate(string value, out DateTime utc)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out utc);

    /// <summary>
    /// The item is gone from the library: rebuild what we can from the name Playback Reporting stored
    /// ("Series - s01e02 - Episode" for episodes, "Artist - Track (Album)" for tracks).
    /// </summary>
    private static PlayRecord? FromDeletedItem(Row row, Guid itemId, Guid userId, DateTime startedUtc, int seconds, string id)
    {
        var name = row.ItemName ?? string.Empty;
        if (name.Length == 0 || itemId == Guid.Empty)
        {
            return null;
        }

        var record = new PlayRecord
        {
            Id = id,
            UserId = userId,
            ItemId = itemId,
            Source = PlaySource.PlaybackReporting,
            StartedUtc = startedUtc,
            Seconds = seconds,
            Name = name,
            ClientName = row.ClientName
        };

        if (string.Equals(row.ItemType, "Audio", StringComparison.OrdinalIgnoreCase))
        {
            record.Kind = PlayKind.Audio;
            if (ParseAudioName(name) is { } audio)
            {
                record.Artists = audio.Artists;
                record.Name = audio.Track;
                record.ParentName = audio.Album;
            }
        }
        else if (EpisodeNameRegex().Match(name) is { Success: true } episode)
        {
            record.Kind = PlayKind.Episode;
            record.ParentName = episode.Groups["series"].Value;
            record.Name = episode.Groups["episode"].Value;
        }
        else
        {
            record.Kind = PlayKind.Movie;
        }

        return record;
    }

    [GeneratedRegex(@"^(?<series>.+?) - s\d+e\d+ - (?<episode>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeNameRegex();

    /// <summary>
    /// Splits the "Artist - Track (Album)" name Playback Reporting stores for a track. The album is the
    /// last balanced parenthesised group, so "Song (feat. X) (Album (Deluxe))" keeps both parts whole.
    /// </summary>
    /// <param name="name">The stored name.</param>
    /// <returns>The parts, or null when the name has no " - ".</returns>
    internal static (string[] Artists, string Track, string? Album)? ParseAudioName(string name)
        => ParseAudioName(name, name.IndexOf(" - ", StringComparison.Ordinal));

    private static (string[] Artists, string Track, string? Album)? ParseAudioName(string name, int dash)
    {
        if (dash <= 0 || dash + 3 >= name.Length)
        {
            return null;
        }

        var artist = name[..dash];
        var rest = name[(dash + 3)..];
        string? album = null;
        if (rest.EndsWith(')'))
        {
            var depth = 0;
            for (var i = rest.Length - 1; i > 0; i--)
            {
                depth += rest[i] switch { ')' => 1, '(' => -1, _ => 0 };
                if (depth == 0)
                {
                    if (rest[i - 1] == ' ')
                    {
                        album = rest[(i + 1)..^1];
                        rest = rest[..(i - 1)];
                    }

                    break;
                }
            }
        }

        // Playback Reporting writes "Not Known" for a missing artist or album.
        return (
            artist == "Not Known" ? [] : artist.Split(", ", StringSplitOptions.RemoveEmptyEntries),
            rest,
            string.IsNullOrEmpty(album) || album == "Not Known" ? null : album);
    }

    /// <summary>
    /// The track is gone from the library, but the same song may still be there under another item:
    /// a duplicate copy was removed, or the file was re-imported under a new name.
    /// </summary>
    private BaseItem? FindLiveCopy(Row row)
    {
        var name = row.ItemName ?? string.Empty;
        if (!string.Equals(row.ItemType, "Audio", StringComparison.OrdinalIgnoreCase) || name.Length == 0)
        {
            return null;
        }

        return _liveCopies.GetOrAdd(name, n =>
        {
            // An artist may itself contain " - ": try each split, the first one first.
            for (var dash = n.IndexOf(" - ", StringComparison.Ordinal); dash > 0; dash = n.IndexOf(" - ", dash + 3, StringComparison.Ordinal))
            {
                if (ParseAudioName(n, dash) is not { } audio)
                {
                    continue;
                }

                var candidates = (_libraryManager.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = [BaseItemKind.Audio],
                    Name = audio.Track,
                    Recursive = true
                }) ?? []).OfType<AudioItem>().ToList();

                var key = PlayKeys.Track(audio.Track, audio.Album, audio.Artists);
                if (candidates.FirstOrDefault(c => PlayKeys.Track(c.Name, c.Album, ArtistsOf(c)) == key) is { } exact)
                {
                    return exact;
                }

                // Artist tags are often rewritten after the play was logged: accept the title and album
                // when they point at one song only.
                var sameRelease = candidates
                    .Where(c => PlayKeys.Track(c.Name, c.Album, []) == PlayKeys.Track(audio.Track, audio.Album, []))
                    .GroupBy(c => PlayKeys.Track(c.Name, c.Album, ArtistsOf(c)))
                    .ToList();
                if (audio.Album is not null && sameRelease.Count == 1)
                {
                    return sameRelease[0].First();
                }
            }

            return null;
        });
    }

    private static IEnumerable<string> ArtistsOf(AudioItem item) => item.Artists.Count > 0 ? item.Artists : item.AlbumArtists;

    private BaseItem? GetItem(Guid id) => _items.GetOrAdd(id, i => _libraryManager.GetItemById(i));

    private List<T> Query<T>(string sql, Action<SqliteCommand>? bind, Func<SqliteDataReader, T> read)
    {
        var result = new List<T>();
        if (!Available)
        {
            LastError = "Playback Reporting database not found: " + _dbPath;
            return result;
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Only constant SQL is passed here; values go through parameters.
            command.CommandText = sql;
#pragma warning restore CA2100
            bind?.Invoke(command);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result.Add(read(reader));
            }

            LastError = null;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException or TypeLoadException or FileNotFoundException)
        {
            LastError = ex.Message;
            _logger.LogWarning(ex, "Could not read the Playback Reporting database at {Path}", _dbPath);
        }

        return result;
    }

    private sealed record Row(long RowId, string DateCreated, string UserId, string ItemId, string? ItemType, string? ItemName, string? ClientName, long PlayDuration);
}
