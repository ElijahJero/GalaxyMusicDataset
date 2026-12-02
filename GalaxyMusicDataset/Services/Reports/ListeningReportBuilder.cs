using System.Globalization;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Services.Analytics;
using Microsoft.EntityFrameworkCore;

namespace GalaxyMusicDataset.Services.Reports;

/// <summary>
/// Computes a monthly or yearly listening report from the warehouse. The period's plays are loaded once
/// and most "fun" stats are derived in memory in the analytics time zone.
/// </summary>
public sealed class ListeningReportBuilder(AppDbContext db, AnalyticsQueries queries, AppTimeZone tz)
{
    public const int TopCount = 10;
    public const int SessionGapMinutes = 30;
    public const int MinRepeatRun = 3;
    public const int MinDailyObsession = 3;
    public const int ComebackMinDays = 90;
    public const double FallbackTrackMs = 210_000;

    private static readonly string[] WeekdayNames =
        ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    private static readonly string[] MonthAbbreviations =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    public async Task<ListeningReport> BuildAsync(
        ReportPeriod period,
        string listener,
        DateTimeOffset? utcNow,
        CancellationToken cancellationToken)
    {
        var range = period.Range;
        var fromUnix = range.From.ToUnixTimeSeconds();
        var toUnix = range.To.ToUnixTimeSeconds();

        var plays = await LoadPlays(range, cancellationToken);
        var avgMs = await EstimateAverageTrackMs(plays, cancellationToken);
        var totals = await ComputeTotals(plays, period, avgMs, fromUnix, cancellationToken);
        var comparison = await ComputeComparison(period, totals, avgMs, cancellationToken);

        var topArtists = await queries.GetTopArtists(range, period.Previous, null, TopCount, cancellationToken);
        var topTracks = await queries.GetTopTracks(range, period.Previous, null, TopCount, cancellationToken);
        var topAlbums = await queries.GetTopAlbums(range, period.Previous, null, TopCount, cancellationToken);
        var artistItems = await WithImages(topArtists.Items, ImageKind.Artist, cancellationToken);
        var trackItems = await WithImages(topTracks.Items, ImageKind.Track, cancellationToken);
        var albumItems = await WithImages(topAlbums.Items, ImageKind.Album, cancellationToken);

        var cloud = await queries.GetTagCloud(range, null, 500, cancellationToken);
        var habits = ComputeHabits(plays);
        var firsts = await LoadFirstPlays(cancellationToken);
        var discovery = await ComputeDiscovery(plays, firsts, fromUnix, toUnix, cancellationToken);
        var highlights = ComputeHighlights(plays, avgMs);
        var milestones = await ComputeMilestones(totals, fromUnix, cancellationToken);
        var months = period.Kind == ReportKind.Yearly ? ComputeMonths(plays, firsts, avgMs, period) : [];
        var audio = await ComputeAudio(range, cancellationToken);

        var report = new ListeningReport(
            period,
            listener,
            utcNow ?? DateTimeOffset.UtcNow,
            tz.DisplayLabel,
            totals,
            comparison,
            artistItems,
            trackItems,
            albumItems,
            cloud.Genres.Take(8).ToList(),
            cloud.Genres.Count,
            ComputeTimeline(plays, period),
            habits,
            highlights,
            discovery,
            milestones,
            months,
            audio,
            [],
            []);
        return report with
        {
            Badges = ReportFacts.BuildBadges(report),
            FunFacts = ReportFacts.BuildFunFacts(report)
        };
    }

    private async Task<List<Play>> LoadPlays(TimeRange range, CancellationToken cancellationToken)
    {
        var rows = await queries.Filter(range, null)
            .OrderBy(s => s.UnixTimestamp)
            .ThenBy(s => s.Id)
            .Select(s => new RawPlay(
                s.UnixTimestamp,
                s.TrackId,
                s.Track.Title,
                s.Track.ArtistId,
                s.Track.Artist.Name,
                s.Track.AlbumId,
                s.Track.Album != null ? s.Track.Album.Title : null,
                s.Track.DurationMs))
            .ToListAsync(cancellationToken);

        var list = new List<Play>(rows.Count);
        foreach (var r in rows)
        {
            var local = tz.ToLocal(r.Unix);
            list.Add(new Play(
                r.Unix,
                r.TrackId,
                r.Title,
                r.ArtistId,
                r.Artist,
                r.AlbumId,
                r.Album,
                r.DurationMs,
                DateOnly.FromDateTime(local.DateTime),
                local.Hour,
                ((int)local.DayOfWeek + 6) % 7));
        }

        return list;
    }

    /// <summary>
    /// Mean length of distinct tracks that have a duration (same estimate the Overview uses for plays
    /// without one). Falls back to the catalog, then to null.
    /// </summary>
    private async Task<double?> EstimateAverageTrackMs(IReadOnlyList<Play> plays, CancellationToken cancellationToken)
    {
        var known = plays
            .Where(p => p.DurationMs is > 0)
            .GroupBy(p => p.TrackId)
            .Select(g => (double)g.Max(p => p.DurationMs!.Value))
            .ToList();
        if (known.Count > 0)
        {
            return known.Average();
        }

        if (!await db.Tracks.AsNoTracking().AnyAsync(t => t.DurationMs != null, cancellationToken))
        {
            return null;
        }

        return await db.Tracks.AsNoTracking()
            .Where(t => t.DurationMs != null)
            .AverageAsync(t => (double)t.DurationMs!.Value, cancellationToken);
    }

    private async Task<ReportTotals> ComputeTotals(
        IReadOnlyList<Play> plays,
        ReportPeriod period,
        double? avgMs,
        long fromUnix,
        CancellationToken cancellationToken)
    {
        var known = plays.Where(p => p.DurationMs is > 0).Sum(p => (long)p.DurationMs!.Value);
        var missing = plays.Count(p => p.DurationMs is not > 0);
        var listening = known + (avgMs is > 0 ? (long)Math.Round(missing * avgMs.Value) : 0);
        var activeDays = plays.Select(p => p.Day).Distinct().Count();
        var calendarDays = period.CalendarDays;
        var before = await db.Scrobbles.AsNoTracking().CountAsync(s => s.UnixTimestamp < fromUnix, cancellationToken);
        return new ReportTotals(
            plays.Count,
            listening,
            plays.Select(p => p.TrackId).Distinct().Count(),
            plays.Select(p => p.ArtistId).Distinct().Count(),
            plays.Where(p => p.AlbumId is not null).Select(p => p.AlbumId).Distinct().Count(),
            activeDays,
            calendarDays,
            plays.Count / (double)Math.Max(1, calendarDays),
            activeDays == 0 ? 0 : plays.Count / (double)activeDays,
            before + plays.Count);
    }

    private async Task<ReportComparison> ComputeComparison(
        ReportPeriod period,
        ReportTotals totals,
        double? avgMs,
        CancellationToken cancellationToken)
    {
        var prev = queries.Filter(period.Previous, null);
        var prevPlays = await prev.CountAsync(cancellationToken);
        var prevArtists = prevPlays == 0
            ? 0
            : await prev.Select(s => s.Track.ArtistId).Distinct().CountAsync(cancellationToken);
        long prevListening = 0;
        if (prevPlays > 0)
        {
            var withDuration = await prev.CountAsync(s => s.Track.DurationMs != null && s.Track.DurationMs > 0, cancellationToken);
            var knownMs = withDuration == 0
                ? 0L
                : await prev.Where(s => s.Track.DurationMs != null && s.Track.DurationMs > 0)
                    .SumAsync(s => (long)s.Track.DurationMs!, cancellationToken);
            prevListening = knownMs + (avgMs is > 0 ? (long)Math.Round((prevPlays - withDuration) * avgMs.Value) : 0);
        }

        double? change = prevPlays > 0 ? (totals.Plays - prevPlays) * 100.0 / prevPlays : null;

        string? yearAgoLabel = null;
        int? yearAgoPlays = null;
        double? yearAgoChange = null;
        if (period.Kind == ReportKind.Monthly)
        {
            var yearAgo = TimeRangeParser.ForCalendarMonth(period.Year - 1, period.Month, tz.Zone);
            var count = await queries.Filter(yearAgo, null).CountAsync(cancellationToken);
            if (count > 0)
            {
                yearAgoLabel = ReportPeriod.MonthLabel(period.Year - 1, period.Month);
                yearAgoPlays = count;
                yearAgoChange = (totals.Plays - count) * 100.0 / count;
            }
        }

        return new ReportComparison(
            period.PreviousLabel,
            prevPlays,
            prevListening,
            prevArtists,
            change,
            yearAgoLabel,
            yearAgoPlays,
            yearAgoChange);
    }

    private enum ImageKind { Artist, Track, Album }

    private async Task<IReadOnlyList<ReportItem>> WithImages(
        IReadOnlyList<RankedItem> items,
        ImageKind kind,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var ids = items.Select(i => i.Id).ToList();
        Dictionary<long, string?> images = kind switch
        {
            ImageKind.Artist => await db.Artists.AsNoTracking()
                .Where(a => ids.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.ImageUrl, cancellationToken),
            ImageKind.Album => await db.Albums.AsNoTracking()
                .Where(a => ids.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.CoverUrl, cancellationToken),
            _ => await db.Tracks.AsNoTracking()
                .Where(t => ids.Contains(t.Id))
                .Select(t => new { t.Id, Cover = t.Album != null ? t.Album.CoverUrl : null })
                .ToDictionaryAsync(x => x.Id, x => x.Cover, cancellationToken)
        };

        return items
            .Select(i => new ReportItem(
                i.Id,
                i.Name,
                i.Subtitle,
                i.Plays,
                i.DurationMs,
                i.Rank,
                i.PreviousPlays,
                i.IsNew,
                BlankToNull(images.GetValueOrDefault(i.Id))))
            .ToList();
    }

    private ReportHabits ComputeHabits(IReadOnlyList<Play> plays)
    {
        var hours = new int[24];
        var weekdays = new int[7];
        foreach (var p in plays)
        {
            hours[p.Hour]++;
            weekdays[p.Weekday]++;
        }

        var total = Math.Max(1, plays.Count);
        var peakHour = 0;
        for (var h = 1; h < 24; h++)
        {
            if (hours[h] > hours[peakHour])
            {
                peakHour = h;
            }
        }

        var busiest = 0;
        for (var d = 1; d < 7; d++)
        {
            if (weekdays[d] > weekdays[busiest])
            {
                busiest = d;
            }
        }

        int Sum(Func<int, bool> pick) => Enumerable.Range(0, 24).Where(pick).Sum(h => hours[h]);
        var morning = Sum(h => h is >= 5 and < 11);
        var afternoon = Sum(h => h is >= 11 and < 17);
        var evening = Sum(h => h is >= 17 and < 22);
        var night = Sum(h => h >= 22 || h < 5);
        var earlyBird = Sum(h => h is >= 5 and < 10);

        return new ReportHabits(
            hours,
            weekdays,
            peakHour,
            hours[peakHour],
            WeekdayNames[busiest],
            (weekdays[5] + weekdays[6]) * 100.0 / total,
            night * 100.0 / total,
            earlyBird * 100.0 / total,
            [
                new ReportBar("Morning", morning),
                new ReportBar("Afternoon", afternoon),
                new ReportBar("Evening", evening),
                new ReportBar("Night", night)
            ]);
    }

    private IReadOnlyList<ReportBar> ComputeTimeline(IReadOnlyList<Play> plays, ReportPeriod period)
    {
        if (period.Kind == ReportKind.Yearly)
        {
            var perMonth = new int[12];
            foreach (var p in plays)
            {
                perMonth[p.Day.Month - 1]++;
            }

            return Enumerable.Range(0, 12)
                .Select(i => new ReportBar(MonthAbbreviations[i], perMonth[i]))
                .ToList();
        }

        var daysInMonth = DateTime.DaysInMonth(period.Year, period.Month);
        var perDay = new int[daysInMonth];
        foreach (var p in plays)
        {
            if (p.Day.Year == period.Year && p.Day.Month == period.Month)
            {
                perDay[p.Day.Day - 1]++;
            }
        }

        return Enumerable.Range(0, daysInMonth)
            .Select(i => new ReportBar((i + 1).ToString(CultureInfo.InvariantCulture), perDay[i]))
            .ToList();
    }

    private ReportHighlights ComputeHighlights(IReadOnlyList<Play> plays, double? avgMs)
    {
        if (plays.Count == 0)
        {
            return new ReportHighlights(null, 0, 0, 0, 0, null, null, null, null, null, null, null, 0, 0, 0);
        }

        long Effective(Play p) => p.DurationMs is > 0 ? p.DurationMs.Value : (long)(avgMs ?? FallbackTrackMs);

        var byDay = plays.GroupBy(p => p.Day).OrderBy(g => g.Key).ToList();
        var busiestGroup = byDay.OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
        var busiest = new ReportDay(
            busiestGroup.Key,
            busiestGroup.Count(),
            busiestGroup.Sum(Effective),
            TopBy(busiestGroup, p => p.Title)?.Key,
            TopBy(busiestGroup, p => p.Artist)?.Key);

        var activeDays = byDay.Select(g => g.Key).ToList();
        var silence = 0;
        for (var i = 1; i < activeDays.Count; i++)
        {
            silence = Math.Max(silence, activeDays[i].DayNumber - activeDays[i - 1].DayNumber - 1);
        }

        var sessions = BuildSessions(plays, Effective);
        var longestSession = sessions.OrderByDescending(s => s.Length).ThenBy(s => s.Start).FirstOrDefault();

        ReportRepeatRun? repeat = null;
        var runStart = 0;
        for (var i = 1; i <= plays.Count; i++)
        {
            if (i < plays.Count && plays[i].TrackId == plays[i - 1].TrackId)
            {
                continue;
            }

            var length = i - runStart;
            if (length >= MinRepeatRun && (repeat is null || length > repeat.Count))
            {
                repeat = new ReportRepeatRun(plays[runStart].Title, plays[runStart].Artist, length, plays[runStart].Day);
            }

            runStart = i;
        }

        var obsession = plays
            .GroupBy(p => (p.Day, p.TrackId))
            .Select(g => new { g.Key.Day, First = g.First(), Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Day)
            .FirstOrDefault();
        var dailyObsession = obsession is { Count: >= MinDailyObsession }
            ? new ReportRepeatRun(obsession.First.Title, obsession.First.Artist, obsession.Count, obsession.Day)
            : null;

        var artistCounts = plays.GroupBy(p => p.ArtistId).Select(g => g.Count()).OrderByDescending(c => c).ToList();
        var oneOffs = plays.GroupBy(p => p.TrackId).Count(g => g.Count() == 1);

        var first = plays[0];
        var last = plays[^1];
        return new ReportHighlights(
            busiest,
            AnalyticsQueries.LongestRun(activeDays),
            silence,
            sessions.Count,
            sessions.Count == 0 ? 0 : sessions.Average(s => s.Length.TotalMinutes),
            longestSession,
            repeat,
            dailyObsession,
            Soundtrack("Morning soundtrack", plays.Where(p => p.Hour is >= 5 and < 11)),
            Soundtrack("Late-night soundtrack", plays.Where(p => p.Hour >= 22 || p.Hour < 5)),
            new ReportMoment(DateTimeOffset.FromUnixTimeSeconds(first.Unix), first.Title, first.Artist),
            new ReportMoment(DateTimeOffset.FromUnixTimeSeconds(last.Unix), last.Title, last.Artist),
            oneOffs,
            artistCounts[0] * 100.0 / plays.Count,
            artistCounts.Take(3).Sum() * 100.0 / plays.Count);
    }

    private static ReportSpotlight? Soundtrack(string label, IEnumerable<Play> window)
    {
        var top = window
            .GroupBy(p => p.TrackId)
            .Select(g => new { g.First().Title, g.First().Artist, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Title, StringComparer.Ordinal)
            .FirstOrDefault();
        return top is { Count: >= 3 }
            ? new ReportSpotlight(label, top.Title, top.Artist, top.Count)
            : null;
    }

    private static IGrouping<string, Play>? TopBy(IEnumerable<Play> plays, Func<Play, string> key) =>
        plays.GroupBy(key)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault();

    private static List<ReportSession> BuildSessions(IReadOnlyList<Play> plays, Func<Play, long> effective)
    {
        var sessions = new List<ReportSession>();
        var gap = SessionGapMinutes * 60L;
        var start = 0;
        for (var i = 1; i <= plays.Count; i++)
        {
            if (i < plays.Count && plays[i].Unix - plays[i - 1].Unix <= gap)
            {
                continue;
            }

            var first = plays[start];
            var last = plays[i - 1];
            var span = TimeSpan.FromSeconds(last.Unix - first.Unix) + TimeSpan.FromMilliseconds(effective(last));
            sessions.Add(new ReportSession(
                DateTimeOffset.FromUnixTimeSeconds(first.Unix),
                span,
                i - start,
                first.Artist));
            start = i;
        }

        return sessions;
    }

    private sealed record FirstPlays(
        Dictionary<long, long> ArtistFirst,
        Dictionary<long, long> TrackFirst);

    private async Task<FirstPlays> LoadFirstPlays(CancellationToken cancellationToken)
    {
        var artistRows = await db.Scrobbles.AsNoTracking()
            .GroupBy(s => s.Track.ArtistId)
            .Select(g => new { Id = g.Key, First = g.Min(x => x.UnixTimestamp) })
            .ToListAsync(cancellationToken);
        var trackRows = await db.Scrobbles.AsNoTracking()
            .GroupBy(s => s.TrackId)
            .Select(g => new { Id = g.Key, First = g.Min(x => x.UnixTimestamp) })
            .ToListAsync(cancellationToken);
        return new FirstPlays(
            artistRows.ToDictionary(x => x.Id, x => x.First),
            trackRows.ToDictionary(x => x.Id, x => x.First));
    }

    private async Task<ReportDiscovery> ComputeDiscovery(
        IReadOnlyList<Play> plays,
        FirstPlays firsts,
        long fromUnix,
        long toUnix,
        CancellationToken cancellationToken)
    {
        bool InRange(long unix) => unix >= fromUnix && unix < toUnix;
        var newArtistIds = firsts.ArtistFirst.Where(kv => InRange(kv.Value)).Select(kv => kv.Key).ToHashSet();
        var newTrackIds = firsts.TrackFirst.Where(kv => InRange(kv.Value)).Select(kv => kv.Key).ToHashSet();
        var freshPlays = plays.Count(p => newTrackIds.Contains(p.TrackId));

        var topNewArtists = plays
            .Where(p => newArtistIds.Contains(p.ArtistId))
            .GroupBy(p => p.ArtistId)
            .Select(g => new { Id = g.Key, g.First().Artist, Plays = g.Count() })
            .OrderByDescending(x => x.Plays)
            .ThenBy(x => x.Artist, StringComparer.Ordinal)
            .Take(5)
            .Select((x, i) => new RankedItem(x.Id, x.Artist, null, x.Plays, null, i + 1, 0, x.Plays, null, true))
            .ToList();
        var topNewTracks = plays
            .Where(p => newTrackIds.Contains(p.TrackId))
            .GroupBy(p => p.TrackId)
            .Select(g => new { Id = g.Key, g.First().Title, g.First().Artist, Plays = g.Count() })
            .OrderByDescending(x => x.Plays)
            .ThenBy(x => x.Title, StringComparer.Ordinal)
            .Take(5)
            .Select((x, i) => new RankedItem(x.Id, x.Title, x.Artist, x.Plays, null, i + 1, 0, x.Plays, null, true))
            .ToList();

        ReportComeback? comeback = null;
        var returning = plays
            .Where(p => !newArtistIds.Contains(p.ArtistId))
            .GroupBy(p => p.ArtistId)
            .ToDictionary(g => g.Key, g => g.ToList());
        if (returning.Count > 0)
        {
            var lastBefore = await db.Scrobbles.AsNoTracking()
                .Where(s => s.UnixTimestamp < fromUnix)
                .GroupBy(s => s.Track.ArtistId)
                .Select(g => new { Id = g.Key, Last = g.Max(x => x.UnixTimestamp) })
                .ToListAsync(cancellationToken);
            foreach (var row in lastBefore)
            {
                if (!returning.TryGetValue(row.Id, out var artistPlays) || artistPlays.Count < 3)
                {
                    continue;
                }

                var days = (int)((artistPlays[0].Unix - row.Last) / 86_400);
                if (days < ComebackMinDays)
                {
                    continue;
                }

                if (comeback is null || days > comeback.DaysAway)
                {
                    comeback = new ReportComeback(artistPlays[0].Artist, days, artistPlays.Count);
                }
            }
        }

        var artistImages = await WithImages(topNewArtists, ImageKind.Artist, cancellationToken);
        var trackImages = await WithImages(topNewTracks, ImageKind.Track, cancellationToken);
        return new ReportDiscovery(
            newArtistIds.Count,
            newTrackIds.Count,
            plays.Count == 0 ? 0 : freshPlays * 100.0 / plays.Count,
            artistImages,
            trackImages,
            comeback);
    }

    private async Task<IReadOnlyList<ReportMilestone>> ComputeMilestones(
        ReportTotals totals,
        long fromUnix,
        CancellationToken cancellationToken)
    {
        var before = totals.AllTimePlays - totals.Plays;
        var after = totals.AllTimePlays;
        if (totals.Plays == 0)
        {
            return [];
        }

        foreach (var step in new[] { 100_000, 50_000, 25_000, 10_000, 5_000, 2_500, 1_000, 500, 250, 100 })
        {
            var crossed = new List<long>();
            for (var n = (before / step + 1L) * step; n <= after; n += step)
            {
                crossed.Add(n);
            }

            if (crossed.Count == 0)
            {
                continue;
            }

            var result = new List<ReportMilestone>();
            foreach (var number in crossed.TakeLast(3))
            {
                var row = await db.Scrobbles.AsNoTracking()
                    .OrderBy(s => s.UnixTimestamp)
                    .ThenBy(s => s.Id)
                    .Skip((int)number - 1)
                    .Select(s => new { s.UnixTimestamp, s.Track.Title, Artist = s.Track.Artist.Name })
                    .FirstOrDefaultAsync(cancellationToken);
                if (row is not null)
                {
                    result.Add(new ReportMilestone(
                        number,
                        row.Title,
                        row.Artist,
                        DateTimeOffset.FromUnixTimeSeconds(row.UnixTimestamp)));
                }
            }

            return result;
        }

        return [];
    }

    private IReadOnlyList<ReportMonthRow> ComputeMonths(
        IReadOnlyList<Play> plays,
        FirstPlays firsts,
        double? avgMs,
        ReportPeriod period)
    {
        var newArtistsByMonth = new int[12];
        var fromUnix = period.Range.From.ToUnixTimeSeconds();
        var toUnix = period.Range.To.ToUnixTimeSeconds();
        foreach (var first in firsts.ArtistFirst.Values)
        {
            if (first >= fromUnix && first < toUnix)
            {
                newArtistsByMonth[tz.LocalDate(first).Month - 1]++;
            }
        }

        var rows = new List<ReportMonthRow>(12);
        for (var month = 1; month <= 12; month++)
        {
            var slice = plays.Where(p => p.Day.Month == month).ToList();
            var known = slice.Where(p => p.DurationMs is > 0).Sum(p => (long)p.DurationMs!.Value);
            var missing = slice.Count(p => p.DurationMs is not > 0);
            var listening = known + (avgMs is > 0 ? (long)Math.Round(missing * avgMs.Value) : 0);
            rows.Add(new ReportMonthRow(
                month,
                MonthAbbreviations[month - 1],
                slice.Count,
                listening,
                TopBy(slice, p => p.Artist)?.Key,
                TopBy(slice, p => p.Title)?.Key,
                newArtistsByMonth[month - 1]));
        }

        return rows;
    }

    private async Task<ReportAudio?> ComputeAudio(TimeRange range, CancellationToken cancellationToken)
    {
        var audio = await queries.GetAudioAnalytics(range, null, 5, cancellationToken);
        if (audio.ProfiledPlays < 5 || audio.PercentProfiledPlays < 5)
        {
            return null;
        }

        return new ReportAudio(audio.MeanBpm, audio.MeanDanceability, audio.TopMood, audio.PercentProfiledPlays);
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record RawPlay(
        long Unix,
        long TrackId,
        string Title,
        long ArtistId,
        string Artist,
        long? AlbumId,
        string? Album,
        int? DurationMs);

    private sealed record Play(
        long Unix,
        long TrackId,
        string Title,
        long ArtistId,
        string Artist,
        long? AlbumId,
        string? Album,
        int? DurationMs,
        DateOnly Day,
        int Hour,
        int Weekday);
}
