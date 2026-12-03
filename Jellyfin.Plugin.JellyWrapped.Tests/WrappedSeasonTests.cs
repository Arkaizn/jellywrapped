using System;
using Jellyfin.Plugin.JellyWrapped.Configuration;
using Jellyfin.Plugin.JellyWrapped.Web;
using Xunit;

namespace Jellyfin.Plugin.JellyWrapped.Tests;

public class WrappedSeasonTests
{
    private static PluginConfiguration Season(int startMonth, int startDay, int endMonth, int endDay) => new()
    {
        BannerStartMonth = startMonth,
        BannerStartDay = startDay,
        BannerEndMonth = endMonth,
        BannerEndDay = endDay
    };

    [Fact]
    public void DefaultSeasonIsDecember()
    {
        var config = new PluginConfiguration();
        Assert.Equal(new DateTime(2026, 12, 1), WrappedSeason.ReleaseDate(config, 2026));
        Assert.Equal(new DateTime(2026, 12, 31), WrappedSeason.EndDate(config, 2026));
    }

    [Theory]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2026, 12, 1, true)]
    [InlineData(2027, 3, 1, true)]
    public void ReleasedFromTheFirstDayOfTheSeason(int y, int m, int d, bool released)
        => Assert.Equal(released, WrappedSeason.IsReleased(new PluginConfiguration(), 2026, new DateTime(y, m, d, 15, 0, 0)));

    [Fact]
    public void WorksEveryYearWithoutChanges()
    {
        var config = new PluginConfiguration();
        for (var year = 2024; year < 2040; year++)
        {
            Assert.Equal(year, WrappedSeason.GetYear(config, new DateTime(year, 12, 15)));
            Assert.Null(WrappedSeason.GetYear(config, new DateTime(year, 11, 15)));
            Assert.Equal(year - 1, WrappedSeason.LatestReleasedYear(config, new DateTime(year, 11, 30)));
            Assert.Equal(year, WrappedSeason.LatestReleasedYear(config, new DateTime(year, 12, 1)));
        }
    }

    [Fact]
    public void SeasonSpanningNewYear()
    {
        var config = Season(12, 1, 1, 31);
        Assert.Equal(2026, WrappedSeason.GetYear(config, new DateTime(2027, 1, 20)));
        Assert.Null(WrappedSeason.GetYear(config, new DateTime(2027, 2, 1)));
        Assert.Equal(2026, WrappedSeason.GetYear(config, new DateTime(2026, 12, 2)));
    }

    [Fact]
    public void SeasonInJanuaryIsAboutThePreviousYear()
    {
        var config = Season(1, 2, 1, 31);
        Assert.Equal(new DateTime(2027, 1, 2), WrappedSeason.ReleaseDate(config, 2026));
        Assert.Equal(2026, WrappedSeason.GetYear(config, new DateTime(2027, 1, 10)));
        Assert.False(WrappedSeason.IsReleased(config, 2026, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void ClampsDaysToTheMonth()
    {
        var config = Season(11, 31, 12, 31);
        Assert.Equal(new DateTime(2026, 11, 30), WrappedSeason.ReleaseDate(config, 2026));
    }
}
