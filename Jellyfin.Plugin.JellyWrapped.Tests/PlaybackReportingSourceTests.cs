using System;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.JellyWrapped.Data;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using AudioItem = MediaBrowser.Controller.Entities.Audio.Audio;

namespace Jellyfin.Plugin.JellyWrapped.Tests;

[Collection("Plugin")]
public sealed class PlaybackReportingSourceTests : IDisposable
{
    private static readonly Guid _user = Guid.NewGuid();
    private static readonly Guid _otherUser = Guid.NewGuid();
    private static readonly Guid _knownTrack = Guid.NewGuid();
    private static readonly Guid _stuckTrack = Guid.NewGuid();

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jw-tests-" + Guid.NewGuid().ToString("N"));
    private readonly PlaybackReportingSource _source;

    public PlaybackReportingSourceTests()
    {
        Directory.CreateDirectory(_dir);
        SqliteConnection.ClearAllPools();
        using (var db = new SqliteConnection("Data Source=" + Path.Combine(_dir, "playback_reporting.db")))
        {
            db.Open();
            Exec(db, "CREATE TABLE PlaybackActivity (DateCreated DATETIME NOT NULL, UserId TEXT, ItemId TEXT, ItemType TEXT, ItemName TEXT, PlaybackMethod TEXT, ClientName TEXT, DeviceName TEXT, PlayDuration INT)");

            // Format written by Playback Reporting: server local time, "N" guids, ItemType "Audio" / "Video".
            Row(db, "2025-06-01 10:00:00.0000000", _user, _knownTrack, "Audio", "Ignored - Ignored", 200);
            Row(db, "2026-03-04 21:15:12.1234567", _user, _knownTrack, "Audio", "Ignored - Ignored", 240);
            Row(db, "2026-03-05 08:00:00.0000000", _user, Guid.NewGuid(), "Audio", "Daft Punk - One More Time (Discovery)", 320);
            Row(db, "2026-03-05 08:10:00.0000000", _user, Guid.NewGuid(), "Audio", "Skipped - Track", 5);
            Row(db, "2026-04-01 20:00:00.0000000", _user, Guid.NewGuid(), "Video", "The Office - s02e03 - Office Olympics", 1300);
            Row(db, "2026-04-02 20:00:00.0000000", _user, Guid.NewGuid(), "Video", "Some Deleted Movie", 6000);
            Row(db, "2026-04-03 20:00:00.0000000", _otherUser, Guid.NewGuid(), "Audio", "A - B", 100);

            // A client that never stopped the play: 124 hours logged for a 200 second track, and for a deleted one.
            Row(db, "2026-05-28 07:02:43.2513822", _user, _stuckTrack, "Audio", "Ignored - Ignored", 446484);
            Row(db, "2026-05-29 07:02:43.2513822", _user, Guid.NewGuid(), "Audio", "Gone - Forever (Away)", 446484);

            // Playback Reporting overflowed the duration.
            Row(db, "2026-10-28 00:29:51.348475", _user, Guid.NewGuid(), "Audio", "Over - Flow", int.MinValue);
        }

        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.DataPath).Returns(_dir);
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById(It.IsAny<Guid>())).Returns((Guid id) =>
            id == _knownTrack ? new AudioItem { Id = _knownTrack, Name = "Around the World", Artists = ["Daft Punk"], Album = "Homework", Genres = ["House"] }
            : id == _stuckTrack ? new AudioItem { Id = _stuckTrack, Name = "Stuck", Artists = ["Paused"], RunTimeTicks = TimeSpan.FromSeconds(200).Ticks }
            : null);

        _source = new PlaybackReportingSource(paths.Object, library.Object, NullLogger<PlaybackReportingSource>.Instance);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    [Fact]
    public void ReadsTheYearAndSkipsShortPlays()
    {
        var plays = _source.GetYears(2026).Where(p => p.UserId == _user).ToList();
        Assert.Equal(6, plays.Count);
        Assert.DoesNotContain(plays, p => p.Name == "Track");
        Assert.DoesNotContain(plays, p => p.Name == "Flow");
        Assert.Null(_source.LastError);
    }

    [Fact]
    public void UsesLibraryMetadataWhenTheItemExists()
    {
        var play = _source.GetYears(2026).Single(p => p.ItemId == _knownTrack);
        Assert.Equal(PlayKind.Audio, play.Kind);
        Assert.Equal("Around the World", play.Name);
        Assert.Equal(["Daft Punk"], play.Artists);
        Assert.Equal(["House"], play.Genres);
        Assert.Equal(240, play.Seconds);
    }

    [Fact]
    public void RebuildsDeletedItemsFromTheirName()
    {
        var plays = _source.GetYears(2026);
        var track = plays.Single(p => p.Name == "One More Time");
        Assert.Equal(PlayKind.Audio, track.Kind);
        Assert.Equal(["Daft Punk"], track.Artists);
        Assert.Equal("Discovery", track.ParentName);

        var episode = plays.Single(p => p.Kind == PlayKind.Episode);
        Assert.Equal("The Office", episode.ParentName);
        Assert.Equal("Office Olympics", episode.Name);

        Assert.Contains(plays, p => p.Kind == PlayKind.Movie && p.Name == "Some Deleted Movie");
    }

    [Fact]
    public void CapsPlaysThatOutlastTheTrack()
    {
        var plays = _source.GetYears(2026);
        Assert.Equal(250, plays.Single(p => p.ItemId == _stuckTrack).Seconds);
        Assert.Equal(3600, plays.Single(p => p.Name == "Forever").Seconds);
    }

    [Theory]
    [InlineData("Daft Punk - One More Time (Discovery)", "Daft Punk", "One More Time", "Discovery")]
    [InlineData("ALT BLK ERA, Wheatus - My Drummer's Girlfriend (feat. Wheatus) (My Drummer's Girlfriend (feat. Wheatus))", "ALT BLK ERA|Wheatus", "My Drummer's Girlfriend (feat. Wheatus)", "My Drummer's Girlfriend (feat. Wheatus)")]
    [InlineData("Delinquent - My Destiny - Original Mix (My Destiny)", "Delinquent", "My Destiny - Original Mix", "My Destiny")]
    [InlineData("Not Known - Untitled (Not Known)", "", "Untitled", null)]
    [InlineData("A - Song(remix)", "A", "Song(remix)", null)]
    public void ParsesStoredTrackNames(string name, string artists, string track, string? album)
    {
        var parsed = PlaybackReportingSource.ParseAudioName(name)!.Value;
        Assert.Equal(artists, string.Join('|', parsed.Artists));
        Assert.Equal(track, parsed.Track);
        Assert.Equal(album, parsed.Album);
    }

    [Theory]
    [InlineData("Alex G|Emily Yacina")]
    [InlineData("Alex G, Emily Yacina")]
    [InlineData("Alex G; Emily Yacina")]
    [InlineData("alex g,emily  yacina")]
    public void TrackKeyIgnoresTaggingDifferences(string artists)
        => Assert.Equal(
            PlayKeys.Track("Treehouse", "Treehouse", ["Alex G", "Emily Yacina"]),
            PlayKeys.Track("treehouse ", "Treehouse", artists.Split('|')));

    [Fact]
    public void ListsYears()
    {
        Assert.Equal([2025, 2026], _source.CountByYear().Keys);
        Assert.Equal(9, _source.CountByYear()[2026]);
        Assert.Equal([2025, 2026], _source.GetUserYears(_user).Order());
        Assert.Equal([2026], _source.GetUserYears(_otherUser));
        Assert.NotNull(_source.GetFirstPlayUtc());
    }

    [Fact]
    public void MissingDatabaseIsReportedNotThrown()
    {
        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.DataPath).Returns(Path.Combine(_dir, "nowhere"));
        var source = new PlaybackReportingSource(paths.Object, Mock.Of<ILibraryManager>(), NullLogger<PlaybackReportingSource>.Instance);
        Assert.Empty(source.GetYears(2026));
        Assert.False(source.Available);
        Assert.NotNull(source.LastError);
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Row(SqliteConnection db, string date, Guid user, Guid item, string type, string name, int seconds)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO PlaybackActivity VALUES ($d, $u, $i, $t, $n, 'DirectPlay', 'Jellyfin Web', 'Firefox', $s)";
        cmd.Parameters.AddWithValue("$d", date);
        cmd.Parameters.AddWithValue("$u", user.ToString("N"));
        cmd.Parameters.AddWithValue("$i", item.ToString("N"));
        cmd.Parameters.AddWithValue("$t", type);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$s", seconds);
        cmd.ExecuteNonQuery();
    }
}
