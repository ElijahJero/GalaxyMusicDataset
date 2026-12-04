using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Data.Entities;
using GalaxyMusicDataset.Services.Aggregation;
using GalaxyMusicDataset.Services.Analytics;
using GalaxyMusicDataset.Services.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Tests;

public class EmailReportTests
{
    private static readonly AppTimeZone Utc = AppTimeZone.Utc;
    private static readonly DateTimeOffset Created = new(2023, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Monthly_report_computes_totals_highlights_and_comparison()
    {
        await using var harness = await SeedAsync();
        var report = await Build(harness, ReportPeriod.Monthly(2024, 1, Utc));

        Assert.True(report.HasData);
        Assert.Equal("January 2024", report.Period.Label);
        Assert.Equal(11, report.Totals.Plays);
        Assert.Equal(3, report.Totals.UniqueTracks);
        Assert.Equal(2, report.Totals.UniqueArtists);
        Assert.Equal(5, report.Totals.ActiveDays);
        Assert.Equal(31, report.Totals.CalendarDays);

        Assert.Equal("Lose-Lose Days", report.TopTracks[0].Name);
        Assert.Equal(7, report.TopTracks[0].Plays);
        Assert.Equal("Mori Calliope", report.TopArtists[0].Name);
        Assert.Equal(10, report.TopArtists[0].Plays);

        Assert.Equal(new DateOnly(2024, 1, 2), report.Highlights.BusiestDay!.Day);
        Assert.Equal(4, report.Highlights.BusiestDay.Plays);
        Assert.Equal(3, report.Highlights.LongestStreakDays);
        Assert.Equal(4, report.Highlights.LongestRepeatRun!.Count);
        Assert.Equal("Lose-Lose Days", report.Highlights.LongestRepeatRun.Title);

        Assert.Equal("December 2023", report.Comparison.PreviousLabel);
        Assert.Equal(2, report.Comparison.PreviousPlays);
        Assert.Equal(450d, report.Comparison.PlaysChangePercent);

        Assert.Equal(1, report.Discovery.NewArtists);
        Assert.Contains(report.TopArtists, a => a.Name == "Ouro Kronii" && a.IsNew);
        Assert.NotEmpty(report.Badges);
        Assert.NotEmpty(report.FunFacts);
        Assert.Equal(31, report.Timeline.Count);
        Assert.Equal(11, report.Timeline.Sum(b => b.Value));
        Assert.Equal(24, report.Habits.HourCounts.Count);
        Assert.Equal(7, report.Habits.WeekdayCounts.Count);
    }

    [Fact]
    public async Task Yearly_report_breaks_down_months()
    {
        await using var harness = await SeedAsync();
        var report = await Build(harness, ReportPeriod.Yearly(2024, Utc));

        Assert.Equal(12, report.Months.Count);
        Assert.Equal(11, report.Months[0].Plays);
        Assert.Equal(1, report.Months[1].Plays);
        Assert.Equal(12, report.Totals.Plays);
        Assert.Equal("2023", report.Comparison.PreviousLabel);
        Assert.Equal(2, report.Comparison.PreviousPlays);
    }

    [Fact]
    public async Task Empty_period_has_no_data_and_still_renders()
    {
        await using var harness = await SeedAsync();
        var report = await Build(harness, ReportPeriod.Monthly(2022, 6, Utc));

        Assert.False(report.HasData);
        var html = ListeningReportRenderer.Html(report, "https://music.example");
        Assert.Contains("No plays were recorded in June 2022", html);
        Assert.Contains("June 2022", ListeningReportRenderer.Text(report, null));
    }

    [Fact]
    public async Task Renderer_outputs_escaped_html_and_text_with_links()
    {
        await using var harness = await SeedAsync();
        var report = await Build(harness, ReportPeriod.Monthly(2024, 1, Utc), "<b>Sam</b>");

        var html = ListeningReportRenderer.Html(report, "https://music.example/");
        Assert.Contains("Lose-Lose Days", html);
        Assert.Contains("Mori Calliope", html);
        Assert.Contains("&lt;b&gt;Sam&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>Sam</b>", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://music.example/Dashboard?range=custom&amp;from=2024-01-01&amp;to=2024-01-31", html);

        var text = ListeningReportRenderer.Text(report, "https://music.example");
        Assert.Contains("Lose-Lose Days", text);
        Assert.Contains("https://music.example/Dashboard", text);
        Assert.Equal("Your January 2024 in music: 11 plays, 0.6 hours", ListeningReportRenderer.Subject(report), ignoreCase: false);
    }

    [Fact]
    public async Task Renderer_html_links_to_wrapped_for_yearly_reports()
    {
        await using var harness = await SeedAsync();
        var report = await Build(harness, ReportPeriod.Yearly(2024, Utc));
        var html = ListeningReportRenderer.Html(report, "https://music.example");
        Assert.Contains("https://music.example/Wrapped?year=2024", html);
        Assert.Contains("year in music", ListeningReportRenderer.Subject(report));
    }

    [Fact]
    public void Schedule_is_due_on_the_first_and_stays_due_through_catch_up_window()
    {
        var options = new EmailReportOptions { Enabled = true, Monthly = true, Yearly = true, SendHour = 9, CatchUpDays = 3 };
        var none = new Func<ReportKind, string, bool>((_, _) => false);

        Assert.Empty(ReportSchedule.Due(At(2024, 2, 1, 8, 59), Utc, options, none));

        var feb1 = ReportSchedule.Due(At(2024, 2, 1, 9, 0), Utc, options, none);
        var monthly = Assert.Single(feb1);
        Assert.Equal("2024-01", monthly.Period.Key);

        var jan1 = ReportSchedule.Due(At(2024, 1, 1, 9, 30), Utc, options, none);
        Assert.Equal(["2023-12", "2023"], jan1.Select(d => d.Period.Key).ToArray());

        Assert.Single(ReportSchedule.Due(At(2024, 2, 3, 12, 0), Utc, options, none));
        Assert.Empty(ReportSchedule.Due(At(2024, 2, 4, 9, 0), Utc, options, none));
    }

    [Fact]
    public void Schedule_respects_flags_history_and_time_zone()
    {
        var done = new Func<ReportKind, string, bool>((kind, key) => kind == ReportKind.Monthly && key == "2023-12");
        var options = new EmailReportOptions { Enabled = true, Monthly = true, Yearly = true, SendHour = 9 };
        var due = ReportSchedule.Due(At(2024, 1, 1, 15, 0), Utc, options, done);
        Assert.Equal("2023", Assert.Single(due).Period.Key);

        options.Yearly = false;
        Assert.Empty(ReportSchedule.Due(At(2024, 1, 1, 15, 0), Utc, options, done));

        options.Enabled = false;
        options.Monthly = true;
        Assert.Empty(ReportSchedule.Due(At(2024, 1, 1, 15, 0), Utc, options, (_, _) => false));

        var eastern = AppTimeZone.FromId("America/New_York");
        options.Enabled = true;
        options.Yearly = true;
        Assert.Empty(ReportSchedule.Due(At(2024, 1, 1, 12, 0), eastern, options, (_, _) => false));
        Assert.Equal(2, ReportSchedule.Due(At(2024, 1, 1, 14, 0), eastern, options, (_, _) => false).Count);
    }

    [Fact]
    public void Next_due_dates_roll_forward()
    {
        var next = ReportSchedule.NextMonthlyDue(At(2024, 1, 15, 0, 0), Utc, 9);
        Assert.Equal(At(2024, 2, 1, 9, 0), next);
        Assert.Equal(At(2024, 1, 1, 9, 0), ReportSchedule.NextMonthlyDue(At(2023, 12, 31, 0, 0), Utc, 9));
        Assert.Equal(At(2025, 1, 1, 9, 0), ReportSchedule.NextYearlyDue(At(2024, 1, 15, 0, 0), Utc, 9));
    }

    [Fact]
    public void Options_parse_recipients_and_require_complete_smtp()
    {
        var options = new EmailReportOptions
        {
            Enabled = true,
            Recipients = "a@example.com; b@example.com, a@example.com  not-an-email",
            Smtp = { Host = "smtp.example.com", FromAddress = "from@example.com" }
        };
        Assert.Equal(["a@example.com", "b@example.com"], options.RecipientList);
        Assert.True(options.IsConfigured);

        options.Smtp.Host = null;
        Assert.False(options.IsConfigured);
        Assert.Equal(23, new EmailReportOptions { SendHour = 99 }.ResolvedSendHour);
    }

    [Fact]
    public void History_store_tracks_scheduled_sends_and_keeps_manual_separate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"report-history-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ReportHistoryStore(path);
            Assert.False(store.IsScheduledDone(ReportKind.Monthly, "2024-01"));

            store.Add(new ReportHistoryEntry(ReportKind.Monthly, "2024-01", ReportSendStatus.Failed, DateTimeOffset.UtcNow, false, "a", "boom"));
            Assert.False(store.IsScheduledDone(ReportKind.Monthly, "2024-01"));

            store.Add(new ReportHistoryEntry(ReportKind.Yearly, "2023", ReportSendStatus.Sent, DateTimeOffset.UtcNow, true, "a", null));
            Assert.False(store.IsScheduledDone(ReportKind.Yearly, "2023"));

            store.Add(new ReportHistoryEntry(ReportKind.Monthly, "2024-01", ReportSendStatus.Sent, DateTimeOffset.UtcNow, false, "a", null));
            Assert.True(new ReportHistoryStore(path).IsScheduledDone(ReportKind.Monthly, "2024-01"));
            Assert.Equal(3, store.List().Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Hosted_service_sends_each_due_report_once_and_retries_failures_after_backoff()
    {
        await using var harness = await SeedAsync();
        var path = Path.Combine(Path.GetTempPath(), $"report-history-{Guid.NewGuid():N}.json");
        try
        {
            var sender = new FakeSender();
            var (hosted, _) = CreateHosted(harness, path, sender, Utc);

            Assert.Empty(await hosted.RunOnceAsync(At(2024, 1, 20, 9, 0), CancellationToken.None));

            var first = await hosted.RunOnceAsync(At(2024, 2, 1, 9, 5), CancellationToken.None);
            var sent = Assert.Single(first);
            Assert.Equal(ReportSendStatus.Sent, sent.Status);
            var email = Assert.Single(sender.Sent);
            Assert.Equal(["me@example.com"], email.To);
            Assert.Contains("January 2024", email.Subject);
            Assert.Empty(email.Attachments);

            Assert.Empty(await hosted.RunOnceAsync(At(2024, 2, 1, 9, 20), CancellationToken.None));
            Assert.Single(sender.Sent);

            sender.Fail = true;
            var yearly = await hosted.RunOnceAsync(At(2025, 1, 1, 9, 0), CancellationToken.None);
            Assert.Equal(2, yearly.Count);
            Assert.Contains(yearly, r => r.Status == ReportSendStatus.Failed && r.Period.Key == "2024");
            Assert.Contains(yearly, r => r.Status == ReportSendStatus.Skipped && r.Period.Key == "2024-12");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Failed_scheduled_send_is_retried_after_backoff_and_yearly_attaches_wrapped()
    {
        await using var harness = await SeedAsync();
        var path = Path.Combine(Path.GetTempPath(), $"report-history-{Guid.NewGuid():N}.json");
        try
        {
            var sender = new FakeSender { Fail = true };
            var (hosted, _) = CreateHosted(harness, path, sender, Utc, monthly: false);

            var failed = await hosted.RunOnceAsync(At(2025, 1, 1, 9, 0), CancellationToken.None);
            Assert.Equal(ReportSendStatus.Failed, Assert.Single(failed).Status);

            Assert.Empty(await hosted.RunOnceAsync(At(2025, 1, 1, 9, 10), CancellationToken.None));

            sender.Fail = false;
            var retried = await hosted.RunOnceAsync(At(2025, 1, 1, 9, 40), CancellationToken.None);
            Assert.Equal(ReportSendStatus.Sent, Assert.Single(retried).Status);
            var email = Assert.Single(sender.Sent);
            Assert.Equal("wrapped-2024.html", Assert.Single(email.Attachments).FileName);
            Assert.Contains("year in music", email.Subject);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Manual_send_of_empty_period_is_skipped_without_emailing()
    {
        await using var harness = await SeedAsync();
        var path = Path.Combine(Path.GetTempPath(), $"report-history-{Guid.NewGuid():N}.json");
        try
        {
            var sender = new FakeSender();
            var (_, service) = CreateHosted(harness, path, sender, Utc);
            var result = await service.SendAsync(ReportPeriod.Monthly(2020, 3, Utc), manual: true, CancellationToken.None);
            Assert.Equal(ReportSendStatus.Skipped, result.Status);
            Assert.Empty(sender.Sent);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Send_reports_configuration_problem_without_throwing()
    {
        await using var harness = await SeedAsync();
        var path = Path.Combine(Path.GetTempPath(), $"report-history-{Guid.NewGuid():N}.json");
        try
        {
            var (_, service) = CreateHosted(harness, path, new FakeSender(), Utc, configured: false);
            var result = await service.SendAsync(ReportPeriod.Monthly(2024, 1, Utc), manual: true, CancellationToken.None);
            Assert.Equal(ReportSendStatus.Failed, result.Status);
            Assert.Contains("not configured", result.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Available_months_lists_months_with_plays_newest_first()
    {
        await using var harness = await SeedAsync();
        var path = Path.Combine(Path.GetTempPath(), $"report-history-{Guid.NewGuid():N}.json");
        try
        {
            var (_, service) = CreateHosted(harness, path, new FakeSender(), Utc);
            var months = await service.AvailableMonthsAsync(CancellationToken.None);
            Assert.Equal(["2024-02", "2024-01", "2023-12"], months.Select(m => m.Key).ToArray());
            var years = await service.AvailableYearsAsync(CancellationToken.None);
            Assert.Contains(years, y => y.Key == "2024");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Mime_message_has_html_text_and_attachment()
    {
        var smtp = new SmtpOptions { Host = "h", FromAddress = "from@example.com", FromName = "Reports" };
        var message = MailKitReportEmailSender.Build(
            new OutgoingEmail(
                ["to@example.com"],
                "Subject",
                "<p>hi</p>",
                "hi",
                [new EmailAttachment("wrapped-2024.html", "text/html", [1, 2, 3])]),
            smtp);

        Assert.Equal("Subject", message.Subject);
        Assert.Equal("to@example.com", message.To.Mailboxes.Single().Address);
        Assert.Equal("<p>hi</p>", message.HtmlBody);
        Assert.Equal("hi", message.TextBody);
        Assert.Single(message.Attachments);
    }

    private static (EmailReportHostedService Hosted, EmailReportService Service) CreateHosted(
        TestDb harness,
        string historyPath,
        FakeSender sender,
        AppTimeZone tz,
        bool monthly = true,
        bool configured = true)
    {
        var options = new EmailReportOptions
        {
            Enabled = true,
            Monthly = monthly,
            Yearly = true,
            SendHour = 9,
            Recipients = configured ? "me@example.com" : null,
            Smtp = { Host = configured ? "smtp.example.com" : null, FromAddress = "reports@example.com" }
        };
        var monitor = new StaticMonitor<EmailReportOptions>(options);
        var history = new ReportHistoryStore(historyPath);
        var service = new EmailReportService(
            harness.Db,
            new AnalyticsQueries(harness.Db),
            tz,
            monitor,
            new StaticMonitor<LastFmOptions>(new LastFmOptions { Username = "tester" }),
            new StaticMonitor<ListenBrainzOptions>(new ListenBrainzOptions()),
            sender,
            history,
            NullLogger<EmailReportService>.Instance);
        var services = new ServiceCollection();
        services.AddSingleton(service);
        var provider = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var hosted = new EmailReportHostedService(provider, monitor, tz, history, NullLogger<EmailReportHostedService>.Instance);
        return (hosted, service);
    }

    private static Task<ListeningReport> Build(TestDb harness, ReportPeriod period, string listener = "tester") =>
        new ListeningReportBuilder(harness.Db, new AnalyticsQueries(harness.Db), Utc)
            .BuildAsync(period, listener, At(2024, 3, 1, 0, 0), CancellationToken.None);

    private static DateTimeOffset At(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, TimeSpan.Zero);

    private static async Task<TestDb> SeedAsync()
    {
        var harness = await TestDb.CreateAsync();
        var catalog = new CatalogService(harness.Db);
        var calliope = await catalog.GetOrCreateArtistAsync("Mori Calliope", null, CancellationToken.None);
        var kronii = await catalog.GetOrCreateArtistAsync("Ouro Kronii", null, CancellationToken.None);
        var unalive = await catalog.GetOrCreateAlbumAsync(calliope, "UnAlive", null, CancellationToken.None);
        var lose = await AddTrack(harness.Db, calliope, unalive, "Lose-Lose Days");
        var lullaby = await AddTrack(harness.Db, calliope, unalive, "Left For Dead Lullaby");
        var way = await AddTrack(harness.Db, kronii, null, "Way 2 U");

        // December 2023 (previous month): 2 plays
        await AddPlay(harness.Db, lose, At(2023, 12, 10, 12, 0));
        await AddPlay(harness.Db, lullaby, At(2023, 12, 11, 12, 0));

        // January 2024: 11 plays across 5 days, with a 4-in-a-row repeat on the 2nd and a 3-day streak (1st-3rd)
        await AddPlay(harness.Db, lose, At(2024, 1, 1, 10, 0));
        await AddPlay(harness.Db, lullaby, At(2024, 1, 1, 10, 5));
        await AddPlay(harness.Db, lose, At(2024, 1, 2, 18, 0));
        await AddPlay(harness.Db, lose, At(2024, 1, 2, 18, 4));
        await AddPlay(harness.Db, lose, At(2024, 1, 2, 18, 8));
        await AddPlay(harness.Db, lose, At(2024, 1, 2, 18, 12));
        await AddPlay(harness.Db, lullaby, At(2024, 1, 3, 23, 30));
        await AddPlay(harness.Db, lose, At(2024, 1, 3, 23, 40));
        await AddPlay(harness.Db, way, At(2024, 1, 11, 21, 0));
        await AddPlay(harness.Db, lose, At(2024, 1, 12, 9, 0));
        await AddPlay(harness.Db, lullaby, At(2024, 1, 12, 9, 5));

        // February 2024
        await AddPlay(harness.Db, lose, At(2024, 2, 5, 8, 0));
        return harness;
    }

    private static async Task<Track> AddTrack(AppDbContext db, Artist artist, Album? album, string title)
    {
        var track = new Track
        {
            ArtistId = artist.Id,
            AlbumId = album?.Id,
            Title = title,
            DurationMs = 180_000,
            Fingerprint = title,
            CreatedAt = Created,
            UpdatedAt = Created
        };
        db.Tracks.Add(track);
        await db.SaveChangesAsync();
        return track;
    }

    private static async Task AddPlay(AppDbContext db, Track track, DateTimeOffset at)
    {
        db.Scrobbles.Add(new Scrobble
        {
            TrackId = track.Id,
            PlayedAt = at,
            UnixTimestamp = at.ToUnixTimeSeconds(),
            OriginalArtist = track.Title,
            OriginalTitle = track.Title
        });
        await db.SaveChangesAsync();
    }

    private sealed class FakeSender : IReportEmailSender
    {
        public List<OutgoingEmail> Sent { get; } = [];
        public bool Fail { get; set; }

        public Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new InvalidOperationException("smtp down");
            }

            Sent.Add(email);
            return Task.CompletedTask;
        }
    }

    private sealed class StaticMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
