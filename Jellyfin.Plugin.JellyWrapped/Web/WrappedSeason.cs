using System;
using Jellyfin.Plugin.JellyWrapped.Configuration;

namespace Jellyfin.Plugin.JellyWrapped.Web;

/// <summary>
/// The "Wrapped season": the yearly window, set by the admin, during which a year's recap is released and announced.
/// The recap of year Y is released on the season's start date, in year Y (or in Y + 1 when the start date is
/// in the first half of the year, e.g. a season from 2 to 31 January), and stays available afterwards.
/// </summary>
internal static class WrappedSeason
{
    /// <summary>
    /// Gets the day the recap of a year is released.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="year">The recap year.</param>
    /// <returns>The release date (local time, midnight).</returns>
    public static DateTime ReleaseDate(PluginConfiguration config, int year)
    {
        var month = Math.Clamp(config.BannerStartMonth, 1, 12);
        var releaseYear = month < 7 ? year + 1 : year;
        var day = Math.Clamp(config.BannerStartDay, 1, DateTime.DaysInMonth(releaseYear, month));
        return new DateTime(releaseYear, month, day, 0, 0, 0, DateTimeKind.Local);
    }

    /// <summary>
    /// Gets the last day of the season of a year.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="year">The recap year.</param>
    /// <returns>The last day of the season (local time, midnight).</returns>
    public static DateTime EndDate(PluginConfiguration config, int year)
    {
        var start = ReleaseDate(config, year);
        var month = Math.Clamp(config.BannerEndMonth, 1, 12);
        var endYear = start.Year;
        var day = Math.Clamp(config.BannerEndDay, 1, DateTime.DaysInMonth(endYear, month));
        var end = new DateTime(endYear, month, day, 0, 0, 0, DateTimeKind.Local);
        if (end < start)
        {
            day = Math.Clamp(config.BannerEndDay, 1, DateTime.DaysInMonth(endYear + 1, month));
            end = new DateTime(endYear + 1, month, day, 0, 0, 0, DateTimeKind.Local);
        }

        return end;
    }

    /// <summary>
    /// Gets a value indicating whether the recap of a year has been released.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="year">The recap year.</param>
    /// <param name="today">Today's date.</param>
    /// <returns>Whether users can open it.</returns>
    public static bool IsReleased(PluginConfiguration config, int year, DateTime today)
        => today.Date >= ReleaseDate(config, year);

    /// <summary>
    /// Gets the year whose recap is being announced today, or null outside the season.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="today">Today's date.</param>
    /// <returns>The year, or null.</returns>
    public static int? GetYear(PluginConfiguration config, DateTime today)
    {
        for (var year = today.Year; year >= today.Year - 1; year--)
        {
            if (today.Date >= ReleaseDate(config, year) && today.Date <= EndDate(config, year))
            {
                return year;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the most recent year whose recap is released.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="today">Today's date.</param>
    /// <returns>The year.</returns>
    public static int LatestReleasedYear(PluginConfiguration config, DateTime today)
    {
        var year = today.Year;
        while (!IsReleased(config, year, today))
        {
            year--;
        }

        return year;
    }
}
