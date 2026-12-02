using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Services.Analytics;
using GalaxyMusicDataset.Services.Api;
using GalaxyMusicDataset.Services.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Api.Controllers;

[ApiController]
[Authorize(Policy = ApiPolicies.Read)]
[Route("api/v1/reports")]
[Produces("application/json")]
public sealed class ReportsApiController(
    EmailReportService reports,
    ReportHistoryStore history,
    IOptionsMonitor<EmailReportOptions> options,
    AppTimeZone tz) : ControllerBase
{
    [HttpGet("status")]
    public ActionResult<ReportStatusResponse> Status()
    {
        var current = options.CurrentValue;
        var now = DateTimeOffset.UtcNow;
        return Ok(new ReportStatusResponse(
            current.Enabled,
            current.IsConfigured,
            current.Monthly,
            current.Yearly,
            current.RecipientList.Count,
            current.Enabled && current.Monthly ? ReportSchedule.NextMonthlyDue(now, tz, current.ResolvedSendHour) : null,
            current.Enabled && current.Yearly ? ReportSchedule.NextYearlyDue(now, tz, current.ResolvedSendHour) : null,
            history.List().Take(20).ToList()));
    }

    /// <summary>The report as JSON (default), rendered <c>html</c>, or plain <c>text</c>.</summary>
    [HttpGet("{kind}/{period}")]
    public async Task<IActionResult> Get(
        string kind,
        string period,
        [FromQuery] string? format,
        CancellationToken cancellationToken)
    {
        if (!TryParse(kind, period, out var parsed))
        {
            return BadRequest(new ApiError("Use kind 'monthly' with yyyy-MM, or 'yearly' with yyyy."));
        }

        if (string.Equals(format, "html", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "text", StringComparison.OrdinalIgnoreCase))
        {
            var rendered = await reports.RenderAsync(parsed, cancellationToken);
            return format!.Equals("html", StringComparison.OrdinalIgnoreCase)
                ? Content(rendered.Html, "text/html; charset=utf-8")
                : Content(rendered.Text, "text/plain; charset=utf-8");
        }

        return Ok(await reports.BuildAsync(parsed, cancellationToken));
    }

    [Authorize(Policy = ApiPolicies.Write)]
    [HttpPost("{kind}/{period}/send")]
    public async Task<ActionResult<ReportSendResponse>> Send(
        string kind,
        string period,
        CancellationToken cancellationToken)
    {
        if (!TryParse(kind, period, out var parsed))
        {
            return BadRequest(new ApiError("Use kind 'monthly' with yyyy-MM, or 'yearly' with yyyy."));
        }

        if (!options.CurrentValue.IsConfigured)
        {
            return BadRequest(new ApiError("Email reports are not configured (SMTP host, from address, recipients)."));
        }

        var result = await reports.SendAsync(parsed, manual: true, cancellationToken);
        var response = new ReportSendResponse(result.Status.ToString(), result.Message, parsed.Kind.ToString(), parsed.Key);
        return result.Status == ReportSendStatus.Failed ? StatusCode(StatusCodes.Status502BadGateway, response) : Ok(response);
    }

    private bool TryParse(string kind, string period, out ReportPeriod parsed)
    {
        parsed = null!;
        return ReportPeriod.TryParseKind(kind, out var k) && ReportPeriod.TryParse(k, period, tz, out parsed);
    }
}

public sealed record ReportStatusResponse(
    bool Enabled,
    bool Configured,
    bool Monthly,
    bool Yearly,
    int RecipientCount,
    DateTimeOffset? NextMonthlyDue,
    DateTimeOffset? NextYearlyDue,
    IReadOnlyList<ReportHistoryEntry> History);

public sealed record ReportSendResponse(string Status, string Message, string Kind, string Period);
