using System.Globalization;
using System.Net;
using System.Text;
using GalaxyMusicDataset.Services.Analytics;

namespace GalaxyMusicDataset.Services.Reports;

/// <summary>
/// Renders a <see cref="ListeningReport"/> as an email-safe HTML document (tables + inline styles, no scripts
/// or external CSS) and a plain-text alternative.
/// </summary>
public static class ListeningReportRenderer
{
    private const string Ink = "#0b1210";
    private const string Muted = "#5b6b63";
    private const string Forest = "#0f3d32";
    private const string Green = "#1a6b52";
    private const string Lime = "#c4f06a";
    private const string Page = "#e9efe9";
    private const string Card = "#ffffff";
    private const string Soft = "#f2f6f2";
    private const string Line = "#dbe5dd";
    private const string Font = "'Segoe UI',Helvetica,Arial,sans-serif";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Subject(ListeningReport r)
    {
        if (!r.HasData)
        {
            return $"Your {r.Period.Label} in music";
        }

        var hours = ReportFacts.Hours(r.Totals.ListeningTimeMs);
        return r.Period.Kind == ReportKind.Yearly
            ? $"Your {r.Period.Label} year in music: {ReportFacts.Count(r.Totals.Plays)} plays, {hours} hours"
            : $"Your {r.Period.Label} in music: {ReportFacts.Count(r.Totals.Plays)} plays, {hours} hours";
    }

    public static string Html(ListeningReport r, string? baseUrl = null)
    {
        var yearly = r.Period.Kind == ReportKind.Yearly;
        var sb = new StringBuilder(32_000);
        var title = Esc(Subject(r));
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<meta name=\"color-scheme\" content=\"light\"><meta name=\"supported-color-schemes\" content=\"light\">");
        sb.Append("<title>").Append(title).Append("</title></head>");
        sb.Append("<body style=\"margin:0;padding:0;background:").Append(Page).Append(";font-family:").Append(Font)
            .Append(";color:").Append(Ink).Append(";\">");
        sb.Append("<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;color:transparent;\">")
            .Append(Esc(Preheader(r))).Append("</div>");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"")
            .Append(Page).Append("\"><tr><td align=\"center\" style=\"padding:24px 10px;\">");
        sb.Append("<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:600px;\">");

        Header(sb, r);

        if (!r.HasData)
        {
            Row(sb, Panel($"<p style=\"margin:0;font-size:16px;line-height:24px;\">No plays were recorded in {Esc(r.Period.Label)}. Nothing to chart this time. Put something on and check back next {(yearly ? "year" : "month")}.</p>"));
            Footer(sb, r, baseUrl);
            sb.Append("</table></td></tr></table></body></html>");
            return sb.ToString();
        }

        Badges(sb, r);
        NumbersGrid(sb, r);
        Timeline(sb, r);
        HeroTrack(sb, r);
        TopLists(sb, r);
        Discovery(sb, r);
        Habits(sb, r);
        Records(sb, r);
        Vibe(sb, r);
        Milestones(sb, r);
        if (yearly)
        {
            MonthByMonth(sb, r);
        }

        FunFacts(sb, r);
        CallToAction(sb, r, baseUrl);
        Footer(sb, r, baseUrl);
        sb.Append("</table></td></tr></table></body></html>");
        return sb.ToString();
    }

    public static string Text(ListeningReport r, string? baseUrl = null)
    {
        var sb = new StringBuilder();
        var kind = r.Period.Kind == ReportKind.Yearly ? "YEAR IN MUSIC" : "MONTH IN MUSIC";
        sb.AppendLine($"{r.Period.Label} - YOUR {kind}");
        sb.AppendLine(new string('=', 48));
        sb.AppendLine($"Hey {r.Listener}, here is what your ears were up to.");
        sb.AppendLine();
        if (!r.HasData)
        {
            sb.AppendLine($"No plays were recorded in {r.Period.Label}.");
            AppendTextFooter(sb, r, baseUrl);
            return sb.ToString();
        }

        var t = r.Totals;
        sb.AppendLine("THE NUMBERS");
        sb.AppendLine($"  Plays:            {ReportFacts.Count(t.Plays)}{ChangeText(r)}");
        sb.AppendLine($"  Listening time:   {ReportFacts.Duration(t.ListeningTimeMs)}");
        sb.AppendLine($"  Artists:          {ReportFacts.Count(t.UniqueArtists)}");
        sb.AppendLine($"  Tracks:           {ReportFacts.Count(t.UniqueTracks)}");
        sb.AppendLine($"  Albums:           {ReportFacts.Count(t.UniqueAlbums)}");
        sb.AppendLine($"  Active days:      {t.ActiveDays} of {t.CalendarDays}");
        sb.AppendLine($"  Average per day:  {t.AveragePerDay.ToString("0.#", Inv)}");
        sb.AppendLine();

        if (r.Badges.Count > 0)
        {
            sb.AppendLine("YOUR LISTENER TYPE");
            foreach (var b in r.Badges)
            {
                sb.AppendLine($"  * {b.Title}: {b.Description}");
            }

            sb.AppendLine();
        }

        TextList(sb, "TOP ARTISTS", r.TopArtists.Take(5), i => $"{i.Name} ({i.Plays} plays)");
        TextList(sb, "TOP TRACKS", r.TopTracks.Take(5), i => $"{i.Name} - {i.Subtitle} ({i.Plays} plays)");
        TextList(sb, "TOP ALBUMS", r.TopAlbums.Take(5), i => $"{i.Name} - {i.Subtitle} ({i.Plays} plays)");
        if (r.TopGenres.Count > 0)
        {
            sb.AppendLine("TOP GENRES");
            sb.AppendLine("  " + string.Join(", ", r.TopGenres.Take(5).Select(g => $"{g.Name} ({g.Plays})")));
            sb.AppendLine();
        }

        var d = r.Discovery;
        sb.AppendLine("DISCOVERY");
        sb.AppendLine($"  {d.NewArtists} new artists, {ReportFacts.Count(d.NewTracks)} new tracks ({ReportFacts.Pct(d.FreshPlaysPercent)} of plays were fresh finds)");
        if (d.TopNewArtists.Count > 0)
        {
            sb.AppendLine("  Top new artists: " + string.Join(", ", d.TopNewArtists.Select(a => $"{a.Name} ({a.Plays})")));
        }

        if (d.Comeback is { } cb)
        {
            sb.AppendLine($"  Comeback: {cb.Artist} after {cb.DaysAway} days away ({cb.Plays} plays)");
        }

        sb.AppendLine();

        var h = r.Highlights;
        sb.AppendLine("HALL OF RECORDS");
        if (h.BusiestDay is { } bd)
        {
            sb.AppendLine($"  Busiest day: {ReportFacts.DayLabel(bd.Day)} ({bd.Plays} plays)");
        }

        if (h.LongestSession is { } ls)
        {
            sb.AppendLine($"  Longest session: {ReportFacts.HoursMinutes(ls.Length)} / {ls.Tracks} tracks");
        }

        sb.AppendLine($"  Longest streak: {h.LongestStreakDays} days");
        if (h.LongestRepeatRun is { } rr)
        {
            sb.AppendLine($"  On repeat: {rr.Title} by {rr.Artist} x{rr.Count} in a row");
        }

        sb.AppendLine($"  Peak hour: {ReportFacts.HourLabel(r.Habits.PeakHour)}; busiest weekday: {r.Habits.BusiestWeekday}");
        sb.AppendLine();

        if (r.Audio is { } a)
        {
            sb.AppendLine("VIBE CHECK");
            sb.AppendLine($"  Average tempo {a.Bpm?.ToString("0", Inv) ?? "n/a"} BPM, danceability {a.Danceability?.ToString("0.00", Inv) ?? "n/a"}, mood: {a.TopMood ?? "n/a"}");
            sb.AppendLine();
        }

        if (r.Milestones.Count > 0)
        {
            sb.AppendLine("MILESTONES");
            foreach (var m in r.Milestones)
            {
                sb.AppendLine($"  Scrobble #{m.Number:N0}: {m.Title} - {m.Artist} ({m.At.ToString("yyyy-MM-dd", Inv)})");
            }

            sb.AppendLine();
        }

        if (r.Months.Count > 0)
        {
            sb.AppendLine("MONTH BY MONTH");
            foreach (var m in r.Months.Where(m => m.Plays > 0))
            {
                sb.AppendLine($"  {m.Label}: {ReportFacts.Count(m.Plays)} plays - {m.TopArtist} / {m.TopTrack}");
            }

            sb.AppendLine();
        }

        sb.AppendLine("FUN FACTS");
        foreach (var fact in r.FunFacts)
        {
            sb.AppendLine("  * " + fact);
        }

        sb.AppendLine();
        AppendTextFooter(sb, r, baseUrl);
        return sb.ToString();
    }

    private static void TextList(StringBuilder sb, string heading, IEnumerable<ReportItem> items, Func<ReportItem, string> line)
    {
        var list = items.ToList();
        if (list.Count == 0)
        {
            return;
        }

        sb.AppendLine(heading);
        foreach (var i in list)
        {
            sb.AppendLine($"  {i.Rank}. {line(i)}");
        }

        sb.AppendLine();
    }

    private static void AppendTextFooter(StringBuilder sb, ListeningReport r, string? baseUrl)
    {
        var link = DashboardLink(r, baseUrl);
        if (link is not null)
        {
            sb.AppendLine("Explore the full analytics: " + link);
        }

        sb.AppendLine($"Times are shown in {r.TimeZoneLabel}. Sent by Galaxy Music Dataset.");
    }

    private static string Preheader(ListeningReport r) =>
        r.HasData
            ? $"{ReportFacts.Count(r.Totals.Plays)} plays, {ReportFacts.Hours(r.Totals.ListeningTimeMs)} hours, {r.Totals.UniqueArtists} artists"
              + (r.TopArtists.Count > 0 ? $" - led by {r.TopArtists[0].Name}." : ".")
            : $"No plays recorded in {r.Period.Label}.";

    private static string ChangeText(ListeningReport r) =>
        r.Comparison.PlaysChangePercent is double c && r.Comparison.PreviousPlays > 0
            ? $" ({ReportFacts.SignedPct(c)} vs {r.Comparison.PreviousLabel})"
            : "";

    private static void Header(StringBuilder sb, ListeningReport r)
    {
        var yearly = r.Period.Kind == ReportKind.Yearly;
        var eyebrow = yearly ? "YOUR YEAR IN MUSIC" : "YOUR MONTH IN MUSIC";
        sb.Append("<tr><td bgcolor=\"").Append(Forest).Append("\" style=\"background:").Append(Forest)
            .Append(";background-image:linear-gradient(145deg,").Append(Forest).Append(" 0%,").Append(Green)
            .Append(" 65%,#4f9a5f 100%);border-radius:18px 18px 0 0;padding:34px 30px 26px 30px;color:#f4f7f2;\">");
        sb.Append("<div style=\"font-size:12px;letter-spacing:3px;font-weight:700;color:").Append(Lime).Append(";\">")
            .Append(eyebrow).Append("</div>");
        sb.Append("<div style=\"font-size:44px;line-height:48px;font-weight:800;margin:8px 0 6px 0;letter-spacing:-1px;\">")
            .Append(Esc(r.Period.Label)).Append("</div>");
        sb.Append("<div style=\"font-size:16px;line-height:24px;opacity:.92;\">Hey ").Append(Esc(r.Listener))
            .Append(", here is what your ears were up to.</div>");

        if (r.HasData)
        {
            sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-top:24px;\"><tr>");
            HeroStat(sb, ReportFacts.Count(r.Totals.Plays), "plays");
            HeroStat(sb, ReportFacts.Hours(r.Totals.ListeningTimeMs), "hours listened");
            HeroStat(sb, ReportFacts.Count(r.Totals.UniqueArtists), "artists");
            sb.Append("</tr></table>");
        }

        sb.Append("</td></tr>");
    }

    private static void HeroStat(StringBuilder sb, string value, string label)
    {
        sb.Append("<td width=\"33%\" valign=\"top\" style=\"padding-right:8px;\">")
            .Append("<div style=\"font-size:34px;line-height:36px;font-weight:800;color:").Append(Lime).Append(";\">")
            .Append(Esc(value)).Append("</div>")
            .Append("<div style=\"font-size:12px;letter-spacing:1px;text-transform:uppercase;opacity:.85;\">")
            .Append(Esc(label)).Append("</div></td>");
    }

    private static void Badges(StringBuilder sb, ListeningReport r)
    {
        if (r.Badges.Count == 0)
        {
            return;
        }

        var html = new StringBuilder();
        html.Append(SectionTitle("Your listener type"));
        foreach (var b in r.Badges)
        {
            html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 8px 0;\"><tr>")
                .Append("<td bgcolor=\"").Append(Soft).Append("\" style=\"background:").Append(Soft)
                .Append(";border-left:4px solid ").Append(Green).Append(";border-radius:8px;padding:10px 14px;\">")
                .Append("<div style=\"font-size:15px;font-weight:800;color:").Append(Forest).Append(";\">").Append(Esc(b.Title)).Append("</div>")
                .Append("<div style=\"font-size:13px;line-height:19px;color:").Append(Muted).Append(";\">").Append(Esc(b.Description)).Append("</div>")
                .Append("</td></tr></table>");
        }

        Row(sb, Panel(html.ToString()));
    }

    private static void NumbersGrid(StringBuilder sb, ListeningReport r)
    {
        var t = r.Totals;
        var html = new StringBuilder();
        html.Append(SectionTitle("The numbers"));
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">");
        var tiles = new List<(string Value, string Label, string? Sub)>
        {
            (ReportFacts.Count(t.Plays), "Plays", ChangeSub(r)),
            (ReportFacts.Duration(t.ListeningTimeMs), "Listening time", ListeningChange(r)),
            (ReportFacts.Count(t.UniqueTracks), "Unique tracks", null),
            (ReportFacts.Count(t.UniqueArtists), "Unique artists", r.Comparison.PreviousUniqueArtists > 0 ? $"{r.Comparison.PreviousUniqueArtists} in {r.Comparison.PreviousLabel}" : null),
            ($"{t.ActiveDays}/{t.CalendarDays}", "Active days", null),
            (t.AveragePerDay.ToString("0.#", Inv), "Plays per day", $"{t.AveragePerActiveDay.ToString("0", Inv)} on active days")
        };
        for (var i = 0; i < tiles.Count; i += 2)
        {
            html.Append("<tr>");
            for (var j = i; j < i + 2; j++)
            {
                var tile = tiles[j];
                html.Append("<td width=\"50%\" valign=\"top\" style=\"padding:0 ").Append(j % 2 == 0 ? "6px 12px 0" : "0 12px 6px").Append(";\">")
                    .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td bgcolor=\"").Append(Soft)
                    .Append("\" style=\"background:").Append(Soft).Append(";border-radius:10px;padding:12px 14px;\">")
                    .Append("<div style=\"font-size:26px;line-height:30px;font-weight:800;color:").Append(Forest).Append(";\">").Append(Esc(tile.Value)).Append("</div>")
                    .Append("<div style=\"font-size:12px;letter-spacing:1px;text-transform:uppercase;color:").Append(Muted).Append(";\">").Append(Esc(tile.Label)).Append("</div>");
                if (tile.Sub is not null)
                {
                    html.Append("<div style=\"font-size:12px;color:").Append(Green).Append(";margin-top:2px;\">").Append(Esc(tile.Sub)).Append("</div>");
                }

                html.Append("</td></tr></table></td>");
            }

            html.Append("</tr>");
        }

        html.Append("</table>");
        Row(sb, Panel(html.ToString()));
    }

    private static string? ChangeSub(ListeningReport r)
    {
        var c = r.Comparison;
        if (c.PlaysChangePercent is double pct && c.PreviousPlays > 0)
        {
            return $"{Arrow(pct)} {ReportFacts.Pct(Math.Abs(pct))} vs {c.PreviousLabel}";
        }

        return null;
    }

    private static string? ListeningChange(ListeningReport r)
    {
        var c = r.Comparison;
        if (c.PreviousListeningTimeMs > 0)
        {
            var pct = (r.Totals.ListeningTimeMs - c.PreviousListeningTimeMs) * 100.0 / c.PreviousListeningTimeMs;
            return $"{Arrow(pct)} {ReportFacts.Pct(Math.Abs(pct))} vs {c.PreviousLabel}";
        }

        return null;
    }

    private static string Arrow(double pct) => pct >= 0 ? "\u25B2" : "\u25BC";

    private static void Timeline(StringBuilder sb, ListeningReport r)
    {
        var yearly = r.Period.Kind == ReportKind.Yearly;
        var html = new StringBuilder();
        html.Append(SectionTitle(yearly ? "Your year, month by month" : "Your month, day by day"));
        html.Append(Columns(r.Timeline, 80, labelEvery: yearly ? 1 : 5, highlightMax: true));
        var peak = r.Timeline.OrderByDescending(b => b.Value).First();
        html.Append("<div style=\"font-size:13px;color:").Append(Muted).Append(";margin-top:8px;\">")
            .Append(yearly
                ? $"Peak month: <strong>{Esc(MonthName(peak.Label))}</strong> with {ReportFacts.Count(peak.Value)} plays."
                : $"Peak day: the <strong>{Esc(Ordinal(peak.Label))}</strong> with {ReportFacts.Count(peak.Value)} plays.")
            .Append("</div>");
        Row(sb, Panel(html.ToString()));
    }

    private static void HeroTrack(StringBuilder sb, ListeningReport r)
    {
        if (r.TopTracks.Count == 0)
        {
            return;
        }

        var top = r.TopTracks[0];
        var label = r.Period.Kind == ReportKind.Yearly ? "Song of the year" : "Song of the month";
        var html = new StringBuilder();
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
        html.Append("<td width=\"112\" valign=\"top\" style=\"padding-right:16px;\">").Append(Cover(top, 96)).Append("</td>");
        html.Append("<td valign=\"middle\">")
            .Append("<div style=\"font-size:12px;letter-spacing:2px;font-weight:700;color:").Append(Green).Append(";text-transform:uppercase;\">").Append(label).Append("</div>")
            .Append("<div style=\"font-size:22px;line-height:26px;font-weight:800;margin:4px 0 2px 0;\">").Append(Esc(top.Name)).Append("</div>")
            .Append("<div style=\"font-size:14px;color:").Append(Muted).Append(";\">").Append(Esc(top.Subtitle ?? "")).Append("</div>")
            .Append("<div style=\"font-size:14px;margin-top:6px;\"><strong>").Append(ReportFacts.Count(top.Plays)).Append("</strong> plays");
        if (r.TopTracks.Count > 1)
        {
            var lead = top.Plays - r.TopTracks[1].Plays;
            if (lead > 0)
            {
                html.Append(" &middot; ").Append(lead).Append(" ahead of #2");
            }
        }

        html.Append("</div></td></tr></table>");
        Row(sb, Panel(html.ToString()));
    }

    private static void TopLists(StringBuilder sb, ListeningReport r)
    {
        var html = new StringBuilder();
        if (r.TopArtists.Count > 0)
        {
            html.Append(SectionTitle("Top artists"));
            html.Append(Ranked(r.TopArtists.Take(8).ToList(), round: true));
        }

        if (r.TopTracks.Count > 0)
        {
            html.Append(SectionTitle("Top tracks", spaced: true));
            html.Append(Ranked(r.TopTracks.Take(8).ToList(), round: false));
        }

        if (r.TopAlbums.Count > 0)
        {
            html.Append(SectionTitle("Top albums", spaced: true));
            html.Append(Ranked(r.TopAlbums.Take(5).ToList(), round: false));
        }

        if (r.TopGenres.Count > 0)
        {
            html.Append(SectionTitle("Top genres", spaced: true));
            var maxGenre = Math.Max(1, r.TopGenres.Max(g => g.Plays));
            foreach (var g in r.TopGenres.Take(6))
            {
                html.Append(LabeledBar(g.Name, g.Plays, maxGenre, $"{ReportFacts.Count(g.Plays)} plays"));
            }
        }

        if (html.Length > 0)
        {
            Row(sb, Panel(html.ToString()));
        }
    }

    private static string Ranked(IReadOnlyList<ReportItem> items, bool round)
    {
        var max = Math.Max(1, items.Max(i => i.Plays));
        var sb = new StringBuilder("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">");
        foreach (var item in items)
        {
            sb.Append("<tr><td width=\"26\" valign=\"middle\" style=\"font-size:15px;font-weight:800;color:").Append(Green).Append(";padding:6px 0;\">")
                .Append(item.Rank).Append("</td>");
            sb.Append("<td width=\"52\" valign=\"middle\" style=\"padding:6px 10px 6px 0;\">").Append(Cover(item, 42, round)).Append("</td>");
            sb.Append("<td valign=\"middle\" style=\"padding:6px 0;\">")
                .Append("<div style=\"font-size:14px;font-weight:700;line-height:18px;\">").Append(Esc(item.Name));
            if (item.IsNew)
            {
                sb.Append(" <span style=\"font-size:10px;font-weight:800;background:").Append(Lime).Append(";color:").Append(Forest)
                    .Append(";border-radius:4px;padding:1px 5px;vertical-align:middle;\">NEW</span>");
            }

            sb.Append("</div>");
            if (!string.IsNullOrWhiteSpace(item.Subtitle))
            {
                sb.Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";\">").Append(Esc(item.Subtitle)).Append("</div>");
            }

            sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-top:4px;\"><tr>")
                .Append("<td width=\"").Append(Math.Max(2, item.Plays * 100 / max)).Append("%\" height=\"5\" bgcolor=\"").Append(Green)
                .Append("\" style=\"height:5px;line-height:5px;font-size:0;border-radius:3px;\">&nbsp;</td><td style=\"font-size:0;\">&nbsp;</td></tr></table>");
            sb.Append("</td>");
            sb.Append("<td width=\"84\" align=\"right\" valign=\"middle\" style=\"padding:6px 0 6px 8px;font-size:13px;\">")
                .Append("<strong>").Append(ReportFacts.Count(item.Plays)).Append("</strong> plays");
            if (!item.IsNew && item.PreviousPlays > 0 && item.Plays != item.PreviousPlays)
            {
                var up = item.Plays > item.PreviousPlays;
                sb.Append("<div style=\"font-size:11px;color:").Append(up ? Green : "#a14a3a").Append(";\">")
                    .Append(up ? "\u25B2" : "\u25BC").Append(' ').Append(Math.Abs(item.Plays - item.PreviousPlays)).Append("</div>");
            }

            sb.Append("</td></tr>");
        }

        sb.Append("</table>");
        return sb.ToString();
    }

    private static void Discovery(StringBuilder sb, ListeningReport r)
    {
        var d = r.Discovery;
        var span = r.Period.Kind == ReportKind.Yearly ? "year" : "month";
        var html = new StringBuilder();
        html.Append(SectionTitle("Discovery"));
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
        html.Append(MiniStat(d.NewArtists.ToString("N0", Inv), "new artists"));
        html.Append(MiniStat(d.NewTracks.ToString("N0", Inv), "new tracks"));
        html.Append(MiniStat(ReportFacts.Pct(d.FreshPlaysPercent), "plays were fresh"));
        html.Append("</tr></table>");

        var fresh = (int)Math.Round(Math.Clamp(d.FreshPlaysPercent, 0, 100));
        html.Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";margin:12px 0 4px 0;\">Fresh finds vs old favorites</div>");
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
        if (fresh > 0)
        {
            html.Append("<td width=\"").Append(fresh).Append("%\" height=\"12\" bgcolor=\"").Append(Lime).Append("\" style=\"height:12px;font-size:0;border-radius:6px 0 0 6px;\">&nbsp;</td>");
        }

        if (fresh < 100)
        {
            html.Append("<td height=\"12\" bgcolor=\"").Append(Green).Append("\" style=\"height:12px;font-size:0;border-radius:0 6px 6px 0;\">&nbsp;</td>");
        }

        html.Append("</tr></table>");

        if (d.TopNewArtists.Count > 0)
        {
            html.Append("<div style=\"font-size:13px;font-weight:700;margin:16px 0 4px 0;\">New artists you leaned on this ").Append(span).Append("</div>");
            html.Append(Ranked(d.TopNewArtists, round: true));
        }

        if (d.TopNewTracks.Count > 0)
        {
            html.Append("<div style=\"font-size:13px;font-weight:700;margin:16px 0 4px 0;\">New tracks that stuck</div>");
            html.Append(Ranked(d.TopNewTracks, round: false));
        }

        if (d.Comeback is { } cb)
        {
            html.Append("<div style=\"margin-top:16px;background:").Append(Soft).Append(";border-radius:8px;padding:10px 14px;font-size:13px;line-height:19px;\">")
                .Append("<strong>Blast from the past:</strong> you came back to ").Append(Esc(cb.Artist)).Append(" after ")
                .Append(cb.DaysAway.ToString("N0", Inv)).Append(" days away and played them ").Append(cb.Plays).Append(" times.</div>");
        }

        Row(sb, Panel(html.ToString()));
    }

    private static void Habits(StringBuilder sb, ListeningReport r)
    {
        var h = r.Habits;
        var html = new StringBuilder();
        html.Append(SectionTitle("When you listen"));
        html.Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";margin-bottom:4px;\">Plays by hour of day (").Append(Esc(r.TimeZoneLabel)).Append(")</div>");
        var hours = h.HourCounts.Select((c, i) => new ReportBar(i % 6 == 0 ? HourShort(i) : "", c)).ToList();
        html.Append(Columns(hours, 64, labelEvery: 1, highlightMax: true));

        html.Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";margin:16px 0 4px 0;\">Plays by weekday</div>");
        var days = new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        var weekdays = h.WeekdayCounts.Select((c, i) => new ReportBar(days[i], c)).ToList();
        html.Append(Columns(weekdays, 56, labelEvery: 1, highlightMax: true));

        html.Append("<div style=\"margin-top:16px;\">");
        var maxBucket = Math.Max(1, h.TimeOfDay.Max(b => b.Value));
        var labels = new Dictionary<string, string>
        {
            ["Morning"] = "Morning (5 AM - 11 AM)",
            ["Afternoon"] = "Afternoon (11 AM - 5 PM)",
            ["Evening"] = "Evening (5 PM - 10 PM)",
            ["Night"] = "Night (10 PM - 5 AM)"
        };
        foreach (var b in h.TimeOfDay)
        {
            html.Append(LabeledBar(labels.GetValueOrDefault(b.Label, b.Label), b.Value, maxBucket, ReportFacts.Count(b.Value)));
        }

        html.Append("</div>");

        var hl = r.Highlights;
        foreach (var s in new[] { hl.MorningSoundtrack, hl.NightSoundtrack })
        {
            if (s is null)
            {
                continue;
            }

            html.Append("<div style=\"margin-top:10px;background:").Append(Soft).Append(";border-radius:8px;padding:10px 14px;font-size:13px;line-height:19px;\">")
                .Append("<strong>").Append(Esc(s.Label)).Append(":</strong> ").Append(Esc(s.Title)).Append(" by ").Append(Esc(s.Subtitle ?? ""))
                .Append(" (").Append(s.Plays).Append(" plays)</div>");
        }

        Row(sb, Panel(html.ToString()));
    }

    private static void Records(StringBuilder sb, ListeningReport r)
    {
        var hl = r.Highlights;
        var rows = new List<(string Label, string Value)>();
        if (hl.BusiestDay is { } day)
        {
            rows.Add(("Busiest day", $"{ReportFacts.DayLabel(day.Day)} - {day.Plays} plays, {ReportFacts.Duration(day.ListeningTimeMs)}"));
        }

        if (hl.LongestSession is { } session)
        {
            rows.Add(("Longest session", $"{ReportFacts.HoursMinutes(session.Length)}, {session.Tracks} tracks, started {session.Start.ToString("MMM d", Inv)}"));
        }

        rows.Add(("Sessions", $"{hl.SessionCount} sessions, averaging {hl.AverageSessionMinutes.ToString("0", Inv)} minutes"));
        rows.Add(("Longest streak", $"{hl.LongestStreakDays} day{(hl.LongestStreakDays == 1 ? "" : "s")} in a row"));
        if (hl.LongestSilenceDays > 0)
        {
            rows.Add(("Longest quiet stretch", $"{hl.LongestSilenceDays} day{(hl.LongestSilenceDays == 1 ? "" : "s")} of silence"));
        }

        if (hl.LongestRepeatRun is { } run)
        {
            rows.Add(("On repeat", $"{run.Title} by {run.Artist}, {run.Count} plays in a row"));
        }

        if (hl.DailyObsession is { } obs)
        {
            rows.Add(("Single-day obsession", $"{obs.Title} by {obs.Artist}, {obs.Count} plays on {obs.Day.ToString("MMM d", Inv)}"));
        }

        if (hl.OneOffTracks > 0)
        {
            rows.Add(("One-time plays", $"{ReportFacts.Count(hl.OneOffTracks)} tracks heard just once"));
        }

        rows.Add(("Artist loyalty", $"Your top artist = {ReportFacts.Pct(hl.TopArtistSharePercent)} of plays; top 3 = {ReportFacts.Pct(hl.TopThreeArtistsSharePercent)}"));

        var html = new StringBuilder();
        html.Append(SectionTitle("Hall of records"));
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">");
        foreach (var (label, value) in rows)
        {
            html.Append("<tr><td width=\"36%\" valign=\"top\" style=\"padding:7px 8px 7px 0;border-top:1px solid ").Append(Line)
                .Append(";font-size:12px;letter-spacing:.5px;text-transform:uppercase;color:").Append(Muted).Append(";\">").Append(Esc(label)).Append("</td>")
                .Append("<td valign=\"top\" style=\"padding:7px 0;border-top:1px solid ").Append(Line).Append(";font-size:14px;line-height:19px;\">").Append(Esc(value)).Append("</td></tr>");
        }

        html.Append("</table>");
        Row(sb, Panel(html.ToString()));
    }

    private static void Vibe(StringBuilder sb, ListeningReport r)
    {
        if (r.Audio is not { } a)
        {
            return;
        }

        var html = new StringBuilder();
        html.Append(SectionTitle("Vibe check"));
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
        html.Append(MiniStat(a.Bpm?.ToString("0", Inv) ?? "-", "average BPM"));
        html.Append(MiniStat(a.Danceability?.ToString("0.00", Inv) ?? "-", "danceability"));
        html.Append(MiniStat(string.IsNullOrWhiteSpace(a.TopMood) ? "-" : Capitalize(a.TopMood), "dominant mood"));
        html.Append("</tr></table>");
        html.Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";margin-top:8px;\">Based on the ")
            .Append(ReportFacts.Pct(a.ProfiledPercent)).Append(" of your plays with Essentia audio profiles.</div>");
        Row(sb, Panel(html.ToString()));
    }

    private static void Milestones(StringBuilder sb, ListeningReport r)
    {
        if (r.Milestones.Count == 0)
        {
            return;
        }

        var html = new StringBuilder();
        html.Append(SectionTitle("Milestones"));
        foreach (var m in r.Milestones)
        {
            html.Append("<div style=\"margin-bottom:8px;font-size:14px;line-height:20px;\"><span style=\"font-weight:800;color:").Append(Green).Append(";\">Scrobble #")
                .Append(m.Number.ToString("N0", Inv)).Append("</span> &mdash; ").Append(Esc(m.Title)).Append(" by ").Append(Esc(m.Artist))
                .Append(" <span style=\"color:").Append(Muted).Append(";\">(").Append(m.At.ToString("MMM d", Inv)).Append(")</span></div>");
        }

        html.Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";\">You now have ")
            .Append(r.Totals.AllTimePlays.ToString("N0", Inv)).Append(" scrobbles on the books.</div>");
        Row(sb, Panel(html.ToString()));
    }

    private static void MonthByMonth(StringBuilder sb, ListeningReport r)
    {
        var html = new StringBuilder();
        html.Append(SectionTitle("Month by month"));
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:13px;\">");
        html.Append("<tr style=\"font-size:11px;letter-spacing:1px;text-transform:uppercase;color:").Append(Muted).Append(";\">")
            .Append("<td style=\"padding:4px 0;\">Month</td><td align=\"right\" style=\"padding:4px 8px;\">Plays</td><td style=\"padding:4px 0;\">Top artist / top track</td></tr>");
        foreach (var m in r.Months)
        {
            html.Append("<tr><td valign=\"top\" style=\"padding:7px 0;border-top:1px solid ").Append(Line).Append(";font-weight:700;\">").Append(Esc(m.Label)).Append("</td>")
                .Append("<td align=\"right\" valign=\"top\" style=\"padding:7px 8px;border-top:1px solid ").Append(Line).Append(";\">").Append(ReportFacts.Count(m.Plays)).Append("</td>")
                .Append("<td valign=\"top\" style=\"padding:7px 0;border-top:1px solid ").Append(Line).Append(";\">");
            if (m.Plays == 0)
            {
                html.Append("<span style=\"color:").Append(Muted).Append(";\">No plays</span>");
            }
            else
            {
                html.Append(Esc(m.TopArtist ?? "")).Append("<div style=\"font-size:12px;color:").Append(Muted).Append(";\">")
                    .Append(Esc(m.TopTrack ?? "")).Append(m.NewArtists > 0 ? $" &middot; {m.NewArtists} new artists" : "").Append("</div>");
            }

            html.Append("</td></tr>");
        }

        html.Append("</table>");
        var best = r.Months.OrderByDescending(m => m.Plays).First();
        var quietCandidates = r.Months.Where(m => m.Plays > 0).OrderBy(m => m.Plays).ToList();
        html.Append("<div style=\"font-size:13px;color:").Append(Muted).Append(";margin-top:10px;\">")
            .Append("Biggest month: <strong>").Append(Esc(best.Label)).Append("</strong> (").Append(ReportFacts.Count(best.Plays)).Append(" plays)");
        if (quietCandidates.Count > 1)
        {
            html.Append(". Quietest: <strong>").Append(Esc(quietCandidates[0].Label)).Append("</strong> (")
                .Append(ReportFacts.Count(quietCandidates[0].Plays)).Append(")");
        }

        html.Append(".</div>");
        Row(sb, Panel(html.ToString()));
    }

    private static void FunFacts(StringBuilder sb, ListeningReport r)
    {
        if (r.FunFacts.Count == 0)
        {
            return;
        }

        var html = new StringBuilder();
        html.Append(SectionTitle("Fun facts"));
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">");
        foreach (var fact in r.FunFacts)
        {
            html.Append("<tr><td width=\"18\" valign=\"top\" style=\"padding:5px 0;color:").Append(Green).Append(";font-weight:800;\">&bull;</td>")
                .Append("<td style=\"padding:5px 0;font-size:14px;line-height:21px;\">").Append(Esc(fact)).Append("</td></tr>");
        }

        html.Append("</table>");
        Row(sb, Panel(html.ToString()));
    }

    private static void CallToAction(StringBuilder sb, ListeningReport r, string? baseUrl)
    {
        var link = DashboardLink(r, baseUrl);
        if (link is null)
        {
            return;
        }

        var yearly = r.Period.Kind == ReportKind.Yearly;
        var html = new StringBuilder();
        html.Append("<div align=\"center\"><a href=\"").Append(Esc(link)).Append("\" style=\"display:inline-block;background:").Append(Forest)
            .Append(";color:").Append(Lime).Append(";text-decoration:none;font-weight:800;font-size:15px;border-radius:999px;padding:12px 26px;\">")
            .Append(yearly ? "Open your full analytics" : "Dig into the full month").Append("</a></div>");
        if (yearly && baseUrl is not null)
        {
            html.Append("<div align=\"center\" style=\"font-size:13px;margin-top:12px;\"><a href=\"").Append(Esc($"{baseUrl}/Wrapped?year={r.Period.Year}"))
                .Append("\" style=\"color:").Append(Green).Append(";\">See your ").Append(r.Period.Year).Append(" Wrapped</a></div>");
        }

        Row(sb, Panel(html.ToString()));
    }

    private static void Footer(StringBuilder sb, ListeningReport r, string? baseUrl)
    {
        sb.Append("<tr><td style=\"padding:6px 20px 0 20px;font-size:12px;line-height:18px;color:").Append(Muted).Append(";text-align:center;\">")
            .Append("Times are shown in ").Append(Esc(r.TimeZoneLabel)).Append(". Generated ")
            .Append(r.GeneratedAt.ToString("MMM d, yyyy", Inv)).Append(" by Galaxy Music Dataset.");
        if (baseUrl is not null)
        {
            sb.Append("<br>Manage these emails in <a href=\"").Append(Esc(baseUrl + "/EmailReports")).Append("\" style=\"color:").Append(Green).Append(";\">Email reports</a>.");
        }

        sb.Append("</td></tr>");
    }

    private static string? DashboardLink(ListeningReport r, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return null;
        }

        var first = r.Period.Kind == ReportKind.Yearly
            ? new DateOnly(r.Period.Year, 1, 1)
            : new DateOnly(r.Period.Year, r.Period.Month, 1);
        var last = (r.Period.Kind == ReportKind.Yearly ? first.AddYears(1) : first.AddMonths(1)).AddDays(-1);
        return $"{baseUrl.TrimEnd('/')}/Dashboard?range=custom&from={first:yyyy-MM-dd}&to={last:yyyy-MM-dd}";
    }

    private static void Row(StringBuilder sb, string inner) =>
        sb.Append("<tr><td style=\"padding:0 0 14px 0;\">").Append(inner).Append("</td></tr>");

    private static string Panel(string inner) =>
        $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td bgcolor=\"{Card}\" style=\"background:{Card};padding:20px 24px;border-radius:14px;\">{inner}</td></tr></table>";

    private static string SectionTitle(string text, bool spaced = false) =>
        $"<div style=\"font-size:13px;letter-spacing:2px;font-weight:800;text-transform:uppercase;color:{Green};margin:{(spaced ? "22px" : "0")} 0 10px 0;\">{Esc(text)}</div>";

    private static string MiniStat(string value, string label) =>
        $"<td width=\"33%\" valign=\"top\"><div style=\"font-size:24px;line-height:28px;font-weight:800;color:{Forest};\">{Esc(value)}</div><div style=\"font-size:11px;letter-spacing:1px;text-transform:uppercase;color:{Muted};\">{Esc(label)}</div></td>";

    private static string LabeledBar(string label, int value, int max, string valueText)
    {
        var pct = Math.Clamp(value * 100 / Math.Max(1, max), value > 0 ? 3 : 0, 100);
        return "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-bottom:7px;\">"
               + $"<tr><td style=\"font-size:13px;padding-bottom:3px;\">{Esc(label)}</td><td align=\"right\" style=\"font-size:12px;color:{Muted};\">{Esc(valueText)}</td></tr>"
               + "<tr><td colspan=\"2\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>"
               + (pct > 0 ? $"<td width=\"{pct}%\" height=\"8\" bgcolor=\"{Green}\" style=\"height:8px;font-size:0;line-height:0;border-radius:4px;\">&nbsp;</td>" : "")
               + $"<td bgcolor=\"{Soft}\" height=\"8\" style=\"height:8px;font-size:0;line-height:0;\">&nbsp;</td></tr></table></td></tr></table>";
    }

    private static string Columns(IReadOnlyList<ReportBar> bars, int maxHeight, int labelEvery, bool highlightMax)
    {
        var max = Math.Max(1, bars.Max(b => b.Value));
        var peak = bars.Select((b, i) => (b, i)).OrderByDescending(x => x.b.Value).First().i;
        var sb = new StringBuilder("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"table-layout:fixed;\"><tr>");
        for (var i = 0; i < bars.Count; i++)
        {
            var h = bars[i].Value == 0 ? 2 : Math.Max(3, (int)Math.Round(bars[i].Value * (double)maxHeight / max));
            var color = highlightMax && i == peak && bars[i].Value > 0 ? Lime : Green;
            var edge = highlightMax && i == peak && bars[i].Value > 0 ? $"border:1px solid {Green};" : "";
            sb.Append("<td valign=\"bottom\" align=\"center\" height=\"").Append(maxHeight).Append("\" style=\"height:").Append(maxHeight)
                .Append("px;padding:0 1px;\"><div style=\"height:").Append(h).Append("px;line-height:").Append(h).Append("px;font-size:0;background:")
                .Append(bars[i].Value == 0 ? Line : color).Append(";").Append(edge).Append("border-radius:2px 2px 0 0;\">&nbsp;</div></td>");
        }

        sb.Append("</tr><tr>");
        for (var i = 0; i < bars.Count; i++)
        {
            var show = !string.IsNullOrEmpty(bars[i].Label) && (labelEvery <= 1 || i % labelEvery == 0 || i == bars.Count - 1);
            sb.Append("<td align=\"center\" style=\"font-size:9px;color:").Append(Muted).Append(";padding-top:3px;overflow:hidden;\">")
                .Append(show ? Esc(bars[i].Label) : "&nbsp;").Append("</td>");
        }

        sb.Append("</tr></table>");
        return sb.ToString();
    }

    private static string Cover(ReportItem item, int size, bool round = false)
    {
        var radius = round ? size / 2 : Math.Max(4, size / 8);
        var url = SafeImageUrl(item.ImageUrl);
        if (url is not null)
        {
            return $"<img src=\"{Esc(url)}\" width=\"{size}\" height=\"{size}\" alt=\"\" style=\"display:block;width:{size}px;height:{size}px;border-radius:{radius}px;object-fit:cover;background:{Soft};\">";
        }

        var initial = string.IsNullOrWhiteSpace(item.Name) ? "?" : item.Name.Trim()[..1].ToUpperInvariant();
        return $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\"><tr><td width=\"{size}\" height=\"{size}\" align=\"center\" valign=\"middle\" bgcolor=\"{Green}\" style=\"width:{size}px;height:{size}px;border-radius:{radius}px;background:{Green};color:{Lime};font-weight:800;font-size:{Math.Max(14, size / 2)}px;\">{Esc(initial)}</td></tr></table>";
    }

    private static string? SafeImageUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;

    private static string HourShort(int hour)
    {
        var h12 = hour % 12 == 0 ? 12 : hour % 12;
        return $"{h12}{(hour < 12 ? "a" : "p")}";
    }

    private static string MonthName(string abbreviation)
    {
        var parsed = DateTime.TryParseExact(abbreviation, "MMM", Inv, DateTimeStyles.None, out var d);
        return parsed ? d.ToString("MMMM", Inv) : abbreviation;
    }

    private static string Ordinal(string dayNumber)
    {
        if (!int.TryParse(dayNumber, NumberStyles.None, Inv, out var n))
        {
            return dayNumber;
        }

        var suffix = (n % 100) is >= 11 and <= 13
            ? "th"
            : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n + suffix;
    }

    private static string Capitalize(string value) =>
        string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value[1..];

    private static string Esc(string? value) => WebUtility.HtmlEncode(value ?? "");
}
