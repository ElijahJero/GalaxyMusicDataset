using System.Text;
using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Services.Analytics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Services.Reports;

public sealed record RenderedReport(
    ListeningReport Report,
    string Subject,
    string Html,
    string Text,
    IReadOnlyList<EmailAttachment> Attachments);

public sealed record ReportSendResult(ReportSendStatus Status, string Message, ReportPeriod Period);

public sealed class EmailReportService(
    AppDbContext db,
    AnalyticsQueries queries,
    AppTimeZone tz,
    IOptionsMonitor<EmailReportOptions> options,
    IOptionsMonitor<LastFmOptions> lastFm,
    IOptionsMonitor<ListenBrainzOptions> listenBrainz,
    IReportEmailSender sender,
    ReportHistoryStore history,
    ILogger<EmailReportService> logger)
{
    public async Task<ListeningReport> BuildAsync(ReportPeriod period, CancellationToken cancellationToken)
    {
        var listener = await ResolveListenerAsync(cancellationToken);
        var builder = new ListeningReportBuilder(db, queries, tz);
        return await builder.BuildAsync(period, listener, null, cancellationToken);
    }

    public async Task<RenderedReport> RenderAsync(ReportPeriod period, CancellationToken cancellationToken)
    {
        var report = await BuildAsync(period, cancellationToken);
        var baseUrl = options.CurrentValue.ResolvedBaseUrl;
        var attachments = new List<EmailAttachment>();
        if (report.HasData && period.Kind == ReportKind.Yearly && options.CurrentValue.AttachWrapped)
        {
            var export = await queries.GetWrappedHtmlExport(period.Year, null, cancellationToken);
            attachments.Add(new EmailAttachment(
                $"wrapped-{period.Year}.html",
                "text/html",
                Encoding.UTF8.GetBytes(WrappedHtmlGenerator.Generate(export))));
        }

        return new RenderedReport(
            report,
            ListeningReportRenderer.Subject(report),
            ListeningReportRenderer.Html(report, baseUrl),
            ListeningReportRenderer.Text(report, baseUrl),
            attachments);
    }

    public async Task<ReportSendResult> SendAsync(
        ReportPeriod period,
        bool manual,
        CancellationToken cancellationToken,
        DateTimeOffset? nowUtc = null)
    {
        var at = nowUtc ?? DateTimeOffset.UtcNow;
        var current = options.CurrentValue;
        if (!current.IsConfigured)
        {
            return new ReportSendResult(
                ReportSendStatus.Failed,
                "Email reports are not configured. Set SMTP host, from address, and at least one recipient.",
                period);
        }

        var recipients = string.Join(", ", current.RecipientList);
        try
        {
            var rendered = await RenderAsync(period, cancellationToken);
            if (!rendered.Report.HasData)
            {
                var skipped = $"No plays in {period.Label}; nothing to send.";
                history.Add(new ReportHistoryEntry(period.Kind, period.Key, ReportSendStatus.Skipped, at, manual, recipients, skipped));
                return new ReportSendResult(ReportSendStatus.Skipped, skipped, period);
            }

            await sender.SendAsync(
                new OutgoingEmail(current.RecipientList, rendered.Subject, rendered.Html, rendered.Text, rendered.Attachments),
                cancellationToken);
            var message = $"Sent \"{rendered.Subject}\" to {recipients}.";
            history.Add(new ReportHistoryEntry(period.Kind, period.Key, ReportSendStatus.Sent, at, manual, recipients, message));
            logger.LogInformation("Email report {Kind} {Period} sent to {Recipients}", period.Kind, period.Key, recipients);
            return new ReportSendResult(ReportSendStatus.Sent, message, period);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Email report {Kind} {Period} failed", period.Kind, period.Key);
            var message = $"Sending failed: {ex.Message}";
            history.Add(new ReportHistoryEntry(period.Kind, period.Key, ReportSendStatus.Failed, at, manual, recipients, message));
            return new ReportSendResult(ReportSendStatus.Failed, message, period);
        }
    }

    /// <summary>Calendar months that contain scrobbles, newest first.</summary>
    public async Task<IReadOnlyList<ReportPeriod>> AvailableMonthsAsync(CancellationToken cancellationToken)
    {
        if (!await db.Scrobbles.AsNoTracking().AnyAsync(cancellationToken))
        {
            return [];
        }

        var min = await db.Scrobbles.AsNoTracking().MinAsync(s => s.UnixTimestamp, cancellationToken);
        var max = await db.Scrobbles.AsNoTracking().MaxAsync(s => s.UnixTimestamp, cancellationToken);
        var cursor = tz.LocalDate(max);
        cursor = new DateOnly(cursor.Year, cursor.Month, 1);
        var first = tz.LocalDate(min);
        first = new DateOnly(first.Year, first.Month, 1);
        var months = new List<ReportPeriod>();
        while (cursor >= first && months.Count < 120)
        {
            months.Add(ReportPeriod.Monthly(cursor.Year, cursor.Month, tz));
            cursor = cursor.AddMonths(-1);
        }

        return months;
    }

    public async Task<IReadOnlyList<ReportPeriod>> AvailableYearsAsync(CancellationToken cancellationToken) =>
        (await queries.GetYears(cancellationToken)).Select(y => ReportPeriod.Yearly(y, tz)).ToList();

    private Task<string> ResolveListenerAsync(CancellationToken cancellationToken)
    {
        var name = new[]
        {
            options.CurrentValue.ListenerName,
            lastFm.CurrentValue.Username,
            listenBrainz.CurrentValue.Username
        }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        return Task.FromResult(string.IsNullOrWhiteSpace(name) ? "there" : name.Trim());
    }
}
