using System.Globalization;

namespace GalaxyMusicDataset.Services.Reports;

/// <summary>Listener badges, fun facts, and the small formatting helpers shared by the report renderers.</summary>
public static class ReportFacts
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static IReadOnlyList<ReportBadge> BuildBadges(ListeningReport r)
    {
        var badges = new List<ReportBadge>();
        if (!r.HasData)
        {
            return badges;
        }

        var yearly = r.Period.Kind == ReportKind.Yearly;
        var period = yearly ? "year" : "month";
        var h = r.Habits;
        var hl = r.Highlights;
        var plays = r.Totals.Plays;

        if (plays >= 20 && h.NightSharePercent >= 30)
        {
            badges.Add(new ReportBadge(
                "Night Owl",
                $"{Pct(h.NightSharePercent)} of your plays happened between 10 PM and 5 AM."));
        }

        if (plays >= 20 && h.MorningSharePercent >= 30)
        {
            badges.Add(new ReportBadge(
                "Early Bird",
                $"{Pct(h.MorningSharePercent)} of your plays kicked in between 5 and 10 AM."));
        }

        if (plays >= 20 && h.WeekendSharePercent >= 45)
        {
            badges.Add(new ReportBadge(
                "Weekend Warrior",
                $"{Pct(h.WeekendSharePercent)} of your listening landed on a Saturday or Sunday."));
        }
        else if (plays >= 30 && h.WeekendSharePercent <= 15)
        {
            badges.Add(new ReportBadge(
                "Weekday Soundtrack",
                $"Only {Pct(h.WeekendSharePercent)} of your plays were on weekends. Music is part of your workday."));
        }

        if (plays >= 20 && hl.TopArtistSharePercent >= 25)
        {
            badges.Add(new ReportBadge(
                "Loyalist",
                $"One artist made up {Pct(hl.TopArtistSharePercent)} of this {period}."));
        }

        var d = r.Discovery;
        if (d.NewArtists >= 5 && r.Totals.UniqueArtists > 0 && d.NewArtists * 100.0 / r.Totals.UniqueArtists >= 35)
        {
            badges.Add(new ReportBadge(
                "Explorer",
                $"{d.NewArtists} brand-new artists joined your rotation."));
        }
        else if (plays >= 50 && d.FreshPlaysPercent <= 10)
        {
            badges.Add(new ReportBadge(
                "Comfort Zone Resident",
                d.FreshPlaysPercent < 0.5
                    ? "Every play was a song you already knew. No surprises this time."
                    : $"Only {Pct(d.FreshPlaysPercent)} of your plays were songs you had never played before."));
        }

        if ((hl.LongestRepeatRun?.Count ?? 0) >= 5 || (hl.DailyObsession?.Count ?? 0) >= 8)
        {
            var count = Math.Max(hl.LongestRepeatRun?.Count ?? 0, hl.DailyObsession?.Count ?? 0);
            badges.Add(new ReportBadge(
                "Repeat Offender",
                $"You ran one song back {count} times in a day."));
        }

        if (hl.LongestSession is { } s && s.Length >= TimeSpan.FromHours(4))
        {
            badges.Add(new ReportBadge(
                "Marathoner",
                $"Your longest session ran {HoursMinutes(s.Length)} without a real break."));
        }

        if (r.Totals.CalendarDays >= 7 && hl.LongestStreakDays >= Math.Max(7, (int)Math.Ceiling(r.Totals.CalendarDays * 0.8)))
        {
            badges.Add(new ReportBadge(
                "Streak Master",
                $"{hl.LongestStreakDays} days in a row with music on."));
        }

        if (r.GenreCount >= 25)
        {
            badges.Add(new ReportBadge("Genre Hopper", $"You touched {r.GenreCount} different genres."));
        }

        if (r.Comparison.PlaysChangePercent is double up && r.Comparison.PreviousPlays >= 20 && up >= 25)
        {
            badges.Add(new ReportBadge(
                "Turned It Up",
                $"Plays jumped {Pct(up)} compared with {r.Comparison.PreviousLabel}."));
        }

        if (badges.Count == 0)
        {
            badges.Add(new ReportBadge(
                "Well-Rounded Listener",
                $"Balanced across the day, the week, and your favorite artists this {period}."));
        }

        return badges.Take(4).ToList();
    }

    public static IReadOnlyList<string> BuildFunFacts(ListeningReport r)
    {
        var facts = new List<string>();
        if (!r.HasData)
        {
            return facts;
        }

        var yearly = r.Period.Kind == ReportKind.Yearly;
        var span = yearly ? "year" : "month";
        var t = r.Totals;
        var hl = r.Highlights;
        var hours = t.ListeningTimeMs / 3_600_000.0;

        if (hours >= 48)
        {
            facts.Add($"That is {(hours / 24).ToString("0.#", Inv)} full days of non-stop music.");
        }
        else if (hours >= 4)
        {
            facts.Add($"That is about {Math.Max(1, (int)Math.Round(hours / 2))} movies back-to-back.");
        }

        if (hours >= 28)
        {
            facts.Add($"Enough listening to fly from New York to Tokyo {Math.Max(2, (int)(hours / 14))} times.");
        }
        else if (hours >= 1.5)
        {
            var albums = (int)Math.Round(hours * 60 / 40);
            if (albums >= 2)
            {
                facts.Add($"Roughly {albums} full albums' worth of time.");
            }
        }

        if (t.Plays >= 30 && t.CalendarDays > 0)
        {
            var minutes = t.CalendarDays * 1440.0 / t.Plays;
            facts.Add($"That works out to a play every {FormatMinutes(minutes)}, around the clock.");
        }

        if (t.CalendarDays > 0)
        {
            facts.Add(
                $"You listened on {t.ActiveDays} of {t.CalendarDays} days ({Pct(t.ActiveDays * 100.0 / t.CalendarDays)}), averaging {t.AveragePerActiveDay.ToString("0", Inv)} plays on the days you pressed play.");
        }

        if (hl.BusiestDay is { } day)
        {
            var lead = day.TopTrack is null ? "" : $", led by {day.TopTrack}" + (day.TopArtist is null ? "" : $" ({day.TopArtist})");
            facts.Add($"{DayLabel(day.Day)} was your biggest day: {day.Plays} plays{lead}.");
        }

        facts.Add($"Your peak hour was {HourLabel(r.Habits.PeakHour)}, and {r.Habits.BusiestWeekday} was your busiest weekday.");

        if (hl.LongestSession is { } session && session.Tracks >= 3)
        {
            facts.Add(
                $"Your longest session ran {HoursMinutes(session.Length)} across {session.Tracks} tracks, starting with {session.FirstArtist}.");
        }

        if (hl.LongestRepeatRun is { } run)
        {
            facts.Add($"You played \"{run.Title}\" by {run.Artist} {run.Count} times in a row on {DayLabel(run.Day)}.");
        }

        if (hl.DailyObsession is { } obs && (hl.LongestRepeatRun is null || hl.LongestRepeatRun.Title != obs.Title || obs.Count > hl.LongestRepeatRun.Count))
        {
            facts.Add($"On {DayLabel(obs.Day)} you spun \"{obs.Title}\" by {obs.Artist} {obs.Count} times in one day.");
        }

        if (r.TopArtists.Count > 0 && hl.TopArtistSharePercent >= 10)
        {
            facts.Add($"{r.TopArtists[0].Name} alone made up {Pct(hl.TopArtistSharePercent)} of everything you played.");
        }

        if (hl.LongestSilenceDays >= 2)
        {
            facts.Add($"Your longest quiet stretch was {hl.LongestSilenceDays} days without a single play.");
        }

        if (hl.OneOffTracks > 0)
        {
            facts.Add($"{hl.OneOffTracks.ToString("N0", Inv)} tracks only got a single listen this {span}.");
        }

        if (r.GenreCount > 0 && r.TopGenres.Count > 0)
        {
            facts.Add($"You wandered through {r.GenreCount} genres, with {r.TopGenres[0].Name} on top.");
        }

        if (r.Discovery.NewArtists > 0)
        {
            facts.Add($"{r.Discovery.NewArtists} artists and {r.Discovery.NewTracks.ToString("N0", Inv)} tracks were new to you this {span}.");
        }

        if (r.Comparison.PlaysChangePercent is double change && r.Comparison.PreviousPlays > 0)
        {
            facts.Add($"Plays are {(change >= 0 ? "up" : "down")} {Pct(Math.Abs(change))} compared with {r.Comparison.PreviousLabel}.");
        }

        if (r.Comparison.YearAgoChangePercent is double yoy && r.Comparison.YearAgoLabel is not null)
        {
            facts.Add($"Versus {r.Comparison.YearAgoLabel}: {(yoy >= 0 ? "up" : "down")} {Pct(Math.Abs(yoy))}.");
        }

        if (hl.FirstPlay is { } first && hl.LastPlay is { } last)
        {
            facts.Add(
                $"You kicked off the {span} with \"{first.Title}\" by {first.Artist} and closed it with \"{last.Title}\" by {last.Artist}.");
        }

        return facts;
    }

    public static string Pct(double value) =>
        value >= 10 ? value.ToString("0", Inv) + "%" : value.ToString("0.#", Inv) + "%";

    public static string SignedPct(double value) =>
        (value >= 0 ? "+" : "-") + Pct(Math.Abs(value));

    public static string HourLabel(int hour)
    {
        var h12 = hour % 12 == 0 ? 12 : hour % 12;
        return $"{h12} {(hour < 12 ? "AM" : "PM")}";
    }

    public static string DayLabel(DateOnly day) => day.ToString("dddd, MMM d", Inv);

    public static string Duration(long ms)
    {
        if (ms <= 0)
        {
            return "0m";
        }

        var ts = TimeSpan.FromMilliseconds(ms);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:N0}h {ts.Minutes}m"
            : $"{Math.Max(1, (int)ts.TotalMinutes)}m";
    }

    public static string HoursMinutes(TimeSpan length)
    {
        if (length.TotalHours >= 1)
        {
            return $"{(int)length.TotalHours}h {length.Minutes}m";
        }

        return $"{Math.Max(1, (int)length.TotalMinutes)}m";
    }

    public static string Hours(long ms) =>
        (ms / 3_600_000.0).ToString(ms >= 36_000_000 ? "N0" : "0.#", Inv);

    public static string Count(int value) => value.ToString("N0", Inv);

    private static string FormatMinutes(double minutes) =>
        minutes >= 1.5
            ? $"{minutes.ToString("0", Inv)} minutes"
            : $"{Math.Max(1, (int)Math.Round(minutes * 60))} seconds";
}
