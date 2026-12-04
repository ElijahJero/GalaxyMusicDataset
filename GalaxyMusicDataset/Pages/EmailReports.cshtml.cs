using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Services.Analytics;
using GalaxyMusicDataset.Services.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Pages;

[Authorize]
public class EmailReportsModel(
    IOptionsMonitor<EmailReportOptions> options,
    EmailReportSettingsStore store,
    EmailReportService reports,
    ReportHistoryStore history,
    AppTimeZone tz) : PageModel
{
    [BindProperty]
    public EmailReportSettingsModel Input { get; set; } = new();

    [BindProperty]
    public string SendKind { get; set; } = "monthly";

    [BindProperty]
    public string? SendPeriod { get; set; }

    public string? Saved { get; set; }
    public string? SendMessage { get; set; }
    public bool SendOk { get; set; }
    public bool PasswordSaved { get; set; }
    public bool IsConfigured { get; set; }
    public string TimeZoneLabel { get; set; } = "";
    public DateTimeOffset? NextMonthly { get; set; }
    public DateTimeOffset? NextYearly { get; set; }
    public IReadOnlyList<ReportPeriod> Months { get; private set; } = [];
    public IReadOnlyList<ReportPeriod> Years { get; private set; } = [];
    public IReadOnlyList<ReportHistoryEntry> History { get; private set; } = [];
    public ReportPeriod LatestMonth { get; private set; } = null!;
    public ReportPeriod LatestYear { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken cancellationToken) => await LoadAsync(cancellationToken);

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await store.SaveAsync(Input, options.CurrentValue.Smtp.Password, cancellationToken);
        Saved = "Saved. A blank SMTP password keeps the current one.";
        await LoadAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostSendAsync(CancellationToken cancellationToken)
    {
        var kind = ReportPeriodKinds.Parse(SendKind);
        if (!ReportPeriod.TryParse(kind, SendPeriod, tz, out var period))
        {
            SendMessage = "Pick a valid period to send.";
        }
        else
        {
            var result = await reports.SendAsync(period, manual: true, cancellationToken);
            SendMessage = result.Message;
            SendOk = result.Status == ReportSendStatus.Sent;
        }

        await LoadAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnGetPreviewAsync(
        string? kind,
        string? period,
        string? format,
        CancellationToken cancellationToken)
    {
        if (!ReportPeriod.TryParse(ReportPeriodKinds.Parse(kind), period, tz, out var parsed))
        {
            return BadRequest("Unknown report period.");
        }

        var rendered = await reports.RenderAsync(parsed, cancellationToken);
        return string.Equals(format, "text", StringComparison.OrdinalIgnoreCase)
            ? Content(rendered.Text, "text/plain; charset=utf-8")
            : Content(rendered.Html, "text/html; charset=utf-8");
    }

    public string Stamp(DateTimeOffset value) =>
        $"{tz.ToLocal(value):yyyy-MM-dd HH:mm} {tz.Abbreviation(value)}";

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var current = options.CurrentValue;
        Input = EmailReportSettingsModel.From(current);
        PasswordSaved = !string.IsNullOrEmpty(current.Smtp.Password);
        IsConfigured = current.IsConfigured;
        TimeZoneLabel = tz.DisplayLabel;
        var now = DateTimeOffset.UtcNow;
        NextMonthly = current.Enabled && current.Monthly ? ReportSchedule.NextMonthlyDue(now, tz, current.ResolvedSendHour) : null;
        NextYearly = current.Enabled && current.Yearly ? ReportSchedule.NextYearlyDue(now, tz, current.ResolvedSendHour) : null;
        LatestMonth = ReportSchedule.LastCompletedMonth(now, tz);
        LatestYear = ReportSchedule.LastCompletedYear(now, tz);
        Months = await reports.AvailableMonthsAsync(cancellationToken);
        Years = await reports.AvailableYearsAsync(cancellationToken);
        History = history.List().Take(15).ToList();
    }
}

internal static class ReportPeriodKinds
{
    public static ReportKind Parse(string? value) =>
        ReportPeriod.TryParseKind(value, out var kind) ? kind : ReportKind.Monthly;
}
