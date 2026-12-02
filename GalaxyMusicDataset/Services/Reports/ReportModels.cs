using System.Globalization;
using GalaxyMusicDataset.Services.Analytics;

namespace GalaxyMusicDataset.Services.Reports;

public enum ReportKind
{
    Monthly,
    Yearly
}

/// <summary>A calendar month or year (in the analytics time zone) that a report covers.</summary>
public sealed record ReportPeriod(
    ReportKind Kind,
    int Year,
    int Month,
    TimeRange Range,
    TimeRange Previous,
    string Key,
    string Label,
    string PreviousLabel)
{
    public static ReportPeriod Monthly(int year, int month, AppTimeZone tz)
    {
        var range = TimeRangeParser.ForCalendarMonth(year, month, tz.Zone);
        var prev = new DateOnly(year, month, 1).AddMonths(-1);
        var previous = TimeRangeParser.ForCalendarMonth(prev.Year, prev.Month, tz.Zone);
        return new ReportPeriod(
            ReportKind.Monthly,
            year,
            month,
            range,
            previous,
            $"{year:0000}-{month:00}",
            MonthLabel(year, month),
            MonthLabel(prev.Year, prev.Month));
    }

    public static ReportPeriod Yearly(int year, AppTimeZone tz) =>
        new(
            ReportKind.Yearly,
            year,
            0,
            TimeRangeParser.ForCalendarYear(year, tz.Zone),
            TimeRangeParser.ForCalendarYear(year - 1, tz.Zone),
            year.ToString("0000", CultureInfo.InvariantCulture),
            year.ToString(CultureInfo.InvariantCulture),
            (year - 1).ToString(CultureInfo.InvariantCulture));

    public static bool TryParse(ReportKind kind, string? key, AppTimeZone tz, out ReportPeriod period)
    {
        period = null!;
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var text = key.Trim();
        if (kind == ReportKind.Yearly)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1970 and <= 2999)
            {
                period = Yearly(year, tz);
                return true;
            }

            return false;
        }

        var parts = text.Split('-');
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var y)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && y is >= 1970 and <= 2999
            && m is >= 1 and <= 12)
        {
            period = Monthly(y, m, tz);
            return true;
        }

        return false;
    }

    public static bool TryParseKind(string? value, out ReportKind kind)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "monthly" or "month":
                kind = ReportKind.Monthly;
                return true;
            case "yearly" or "year" or "annual":
                kind = ReportKind.Yearly;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public int CalendarDays => TimeRangeParser.CalendarDays(Range);

    public static string MonthLabel(int year, int month) =>
        new DateTime(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);
}

public sealed record ReportItem(
    long Id,
    string Name,
    string? Subtitle,
    int Plays,
    long? DurationMs,
    int Rank,
    int PreviousPlays,
    bool IsNew,
    string? ImageUrl);

public sealed record ReportTotals(
    int Plays,
    long ListeningTimeMs,
    int UniqueTracks,
    int UniqueArtists,
    int UniqueAlbums,
    int ActiveDays,
    int CalendarDays,
    double AveragePerDay,
    double AveragePerActiveDay,
    int AllTimePlays);

public sealed record ReportComparison(
    string PreviousLabel,
    int PreviousPlays,
    long PreviousListeningTimeMs,
    int PreviousUniqueArtists,
    double? PlaysChangePercent,
    string? YearAgoLabel,
    int? YearAgoPlays,
    double? YearAgoChangePercent);

public sealed record ReportBar(string Label, int Value, string? Tooltip = null);

public sealed record ReportHabits(
    IReadOnlyList<int> HourCounts,
    IReadOnlyList<int> WeekdayCounts,
    int PeakHour,
    int PeakHourPlays,
    string BusiestWeekday,
    double WeekendSharePercent,
    double NightSharePercent,
    double MorningSharePercent,
    IReadOnlyList<ReportBar> TimeOfDay);

public sealed record ReportSpotlight(string Label, string Title, string? Subtitle, int Plays, string? Detail = null);

public sealed record ReportMoment(DateTimeOffset At, string Title, string Artist);

public sealed record ReportDay(DateOnly Day, int Plays, long ListeningTimeMs, string? TopTrack, string? TopArtist);

public sealed record ReportSession(DateTimeOffset Start, TimeSpan Length, int Tracks, string FirstArtist);

public sealed record ReportRepeatRun(string Title, string Artist, int Count, DateOnly Day);

public sealed record ReportHighlights(
    ReportDay? BusiestDay,
    int LongestStreakDays,
    int LongestSilenceDays,
    int SessionCount,
    double AverageSessionMinutes,
    ReportSession? LongestSession,
    ReportRepeatRun? LongestRepeatRun,
    ReportRepeatRun? DailyObsession,
    ReportSpotlight? MorningSoundtrack,
    ReportSpotlight? NightSoundtrack,
    ReportMoment? FirstPlay,
    ReportMoment? LastPlay,
    int OneOffTracks,
    double TopArtistSharePercent,
    double TopThreeArtistsSharePercent);

public sealed record ReportComeback(string Artist, int DaysAway, int Plays);

public sealed record ReportDiscovery(
    int NewArtists,
    int NewTracks,
    double FreshPlaysPercent,
    IReadOnlyList<ReportItem> TopNewArtists,
    IReadOnlyList<ReportItem> TopNewTracks,
    ReportComeback? Comeback);

public sealed record ReportMilestone(long Number, string Title, string Artist, DateTimeOffset At);

public sealed record ReportMonthRow(
    int Month,
    string Label,
    int Plays,
    long ListeningTimeMs,
    string? TopArtist,
    string? TopTrack,
    int NewArtists);

public sealed record ReportAudio(
    double? Bpm,
    double? Danceability,
    string? TopMood,
    double ProfiledPercent);

public sealed record ReportBadge(string Title, string Description);

public sealed record ListeningReport(
    ReportPeriod Period,
    string Listener,
    DateTimeOffset GeneratedAt,
    string TimeZoneLabel,
    ReportTotals Totals,
    ReportComparison Comparison,
    IReadOnlyList<ReportItem> TopArtists,
    IReadOnlyList<ReportItem> TopTracks,
    IReadOnlyList<ReportItem> TopAlbums,
    IReadOnlyList<TagStat> TopGenres,
    int GenreCount,
    IReadOnlyList<ReportBar> Timeline,
    ReportHabits Habits,
    ReportHighlights Highlights,
    ReportDiscovery Discovery,
    IReadOnlyList<ReportMilestone> Milestones,
    IReadOnlyList<ReportMonthRow> Months,
    ReportAudio? Audio,
    IReadOnlyList<ReportBadge> Badges,
    IReadOnlyList<string> FunFacts)
{
    public bool HasData => Totals.Plays > 0;
}
