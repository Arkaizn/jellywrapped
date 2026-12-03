using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.JellyWrapped.Data;
using Jellyfin.Plugin.JellyWrapped.Stats;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using AudioItem = MediaBrowser.Controller.Entities.Audio.Audio;

namespace Jellyfin.Plugin.JellyWrapped.Tests;

/// <summary>
/// End to end: a Playback Reporting database in, a recap out.
/// </summary>
[Collection("Plugin")]
public sealed class WrappedServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jw-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _track = Guid.NewGuid();
    private readonly Guid _movie = Guid.NewGuid();
    private readonly Guid _copyA = Guid.NewGuid();
    private readonly Guid _copyB = Guid.NewGuid();
    private readonly User _user = new("arkaizn", "auth", "reset") { Id = Guid.NewGuid() };
    private readonly Plugin _plugin;
    private readonly WrappedService _service;

    public WrappedServiceTests()
    {
        Directory.CreateDirectory(_dir);
        using (var db = new SqliteConnection("Data Source=" + Path.Combine(_dir, "playback_reporting.db") + ";Pooling=False"))
        {
            db.Open();
            Exec(db, "CREATE TABLE PlaybackActivity (DateCreated DATETIME NOT NULL, UserId TEXT, ItemId TEXT, ItemType TEXT, ItemName TEXT, PlaybackMethod TEXT, ClientName TEXT, DeviceName TEXT, PlayDuration INT)");
            Row(db, "2026-03-04 21:15:12.1234567", _track, "Audio", "x - y (z)", 240);
            Row(db, "2026-03-05 21:15:12.0000000", _track, "Audio", "x - y (z)", 240);
            Row(db, "2026-05-01 20:00:00.0000000", _movie, "Video", "Past Lives", 6000);
            Row(db, "2026-05-02 20:00:00.0000000", Guid.NewGuid(), "Video", "The Bear - s01e01 - System", 1800);
            Row(db, "2025-05-02 20:00:00.0000000", _track, "Audio", "x - y (z)", 240);

            // One song present twice in the library (two files): its plays are split over two items.
            Row(db, "2024-03-01 20:00:00.0000000", _track, "Audio", "x - y (z)", 240);
            Row(db, "2024-03-02 20:00:00.0000000", _track, "Audio", "x - y (z)", 240);
            Row(db, "2024-03-03 20:00:00.0000000", _copyA, "Audio", "x - y (z)", 120);
            Row(db, "2024-03-04 20:00:00.0000000", _copyA, "Audio", "x - y (z)", 120);
            Row(db, "2024-08-01 20:00:00.0000000", _copyB, "Audio", "x - y (z)", 120);

            // A third copy, since removed from the library, left paused for days.
            Row(db, "2024-09-01 20:00:00.0000000", Guid.NewGuid(), "Audio", "2hollis - poster boy (2)", 446484);
        }

        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.DataPath).Returns(_dir);
        paths.SetupGet(p => p.PluginConfigurationsPath).Returns(_dir);
        paths.SetupGet(p => p.PluginsPath).Returns(_dir);
        var xml = new Mock<IXmlSerializer>();
        xml.Setup(x => x.DeserializeFromFile(It.IsAny<Type>(), It.IsAny<string>())).Returns(() => new Configuration.PluginConfiguration());
        _plugin = new Plugin(paths.Object, xml.Object);

        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById(It.IsAny<Guid>())).Returns((Guid id) =>
            id == _track ? new AudioItem { Id = _track, Name = "Around the World", Artists = ["Daft Punk"], Album = "Homework", Genres = ["House"] }
            : id == _copyA || id == _copyB ? Copy(id)
            : id == _movie ? new Movie { Id = _movie, Name = "Past Lives", Studios = ["A24"], Genres = ["Drama"], ProductionYear = 2023 }
            : null);
        library.Setup(l => l.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([]);
        library.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.Name == "poster boy"))).Returns([Copy(_copyB)]);
        library.Setup(l => l.GetPeopleByItems(It.IsAny<IReadOnlyList<Guid>>())).Returns(new Dictionary<Guid, IReadOnlyList<PersonInfo>>());
        library.Setup(l => l.GetCollectionFolders(It.IsAny<BaseItem>())).Returns([]);

        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUserById(_user.Id)).Returns(_user);

        var history = new PlayHistory(
            new PlayHistoryStore(paths.Object, NullLogger<PlayHistoryStore>.Instance),
            new PlaybackReportingSource(paths.Object, library.Object, NullLogger<PlaybackReportingSource>.Instance));
        _service = new WrappedService(history, users.Object, library.Object, Mock.Of<IUserDataManager>());
    }

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void MusicOnlyByDefault()
    {
        var report = _service.GetReport(_user.Id, 2026, TimeZoneInfo.Utc)!;
        Assert.True(report.HasData);
        Assert.Equal(2, report.Totals.Plays);
        Assert.Equal(8, report.Totals.Minutes);
        Assert.Equal("Around the World", report.Music!.TopTracks[0].Name);
        Assert.Equal("Daft Punk", report.Music.TopArtists[0].Name);
        Assert.Null(report.Movies);
        Assert.Null(report.Series);
        Assert.Empty(report.TopStudios);
        Assert.False(report.IncludesMovies);
    }

    [Fact]
    public void MoviesSeriesAndStudiosWhenEnabled()
    {
        _plugin.Configuration.IncludeMovies = true;
        _plugin.Configuration.IncludeSeries = true;
        try
        {
            var report = _service.GetReport(_user.Id, 2026, TimeZoneInfo.Utc)!;
            Assert.Equal(4, report.Totals.Plays);
            Assert.Equal("Past Lives", report.Movies!.TopMovies[0].Name);
            Assert.Equal("The Bear", report.Series!.TopSeries[0].Name);
            Assert.Equal("A24", report.TopStudios[0].Name);
            Assert.Equal(1, report.TopStudios[0].Plays);
            Assert.Equal(100, report.TopStudios[0].Minutes);
        }
        finally
        {
            _plugin.Configuration.IncludeMovies = false;
            _plugin.Configuration.IncludeSeries = false;
        }
    }

    [Fact]
    public void LibraryFilterExcludesOtherLibraries()
    {
        _plugin.Configuration.LibraryIds = [Guid.NewGuid().ToString("N")];
        try
        {
            Assert.False(_service.GetReport(_user.Id, 2026, TimeZoneInfo.Utc)!.HasData);
        }
        finally
        {
            _plugin.Configuration.LibraryIds = [];
        }
    }

    [Fact]
    public void CopiesOfATrackCountAsOneTrack()
    {
        var music = _service.GetReport(_user.Id, 2024, TimeZoneInfo.Utc)!.Music!;
        Assert.Equal(2, music.DistinctTracks);
        Assert.Equal("poster boy", music.TopTracks[0].Name);
        Assert.Equal(4, music.TopTracks[0].Plays);

        // 3 plays of 120 s, and the stuck one capped at 1.25 x the live copy's 144 s.
        Assert.Equal(9, music.TopTracks[0].Minutes);
        Assert.NotNull(music.TopTracks[0].ImageId);
        Assert.Equal(4, Assert.Single(music.TopAlbums, a => a.Name == "2").Plays);
    }

    [Fact]
    public void EachYearHasItsOwnRecap()
    {
        Assert.Equal(1, _service.GetReport(_user.Id, 2025, TimeZoneInfo.Utc)!.Totals.Plays);
        Assert.False(_service.GetReport(_user.Id, 2027, TimeZoneInfo.Utc)!.HasData);
        Assert.Contains(2025, _service.GetYears(_user.Id, TimeZoneInfo.Utc));
        Assert.Contains(2026, _service.GetYears(_user.Id, TimeZoneInfo.Utc));
    }

    private static AudioItem Copy(Guid id)
        => new() { Id = id, Name = "poster boy", Artists = ["2hollis"], AlbumArtists = ["2hollis"], Album = "2", RunTimeTicks = TimeSpan.FromSeconds(144).Ticks };

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void Row(SqliteConnection db, string date, Guid item, string type, string name, int seconds)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO PlaybackActivity VALUES ($d, $u, $i, $t, $n, 'DirectPlay', 'Jellyfin Web', 'Firefox', $s)";
        cmd.Parameters.AddWithValue("$d", date);
        cmd.Parameters.AddWithValue("$u", _user.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$i", item.ToString("N"));
        cmd.Parameters.AddWithValue("$t", type);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$s", seconds);
        cmd.ExecuteNonQuery();
    }
}
