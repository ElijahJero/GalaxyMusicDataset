using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Services.Analytics;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Services.Reports;

/// <summary>Checks every few minutes whether a monthly or yearly report is due and sends it once.</summary>
public sealed class EmailReportHostedService(
    IServiceScopeFactory scopes,
    IOptionsMonitor<EmailReportOptions> options,
    AppTimeZone tz,
    ReportHistoryStore history,
    ILogger<EmailReportHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
            using var timer = new PeriodicTimer(CheckInterval);
            do
            {
                try
                {
                    await RunOnceAsync(DateTimeOffset.UtcNow, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Email report check failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Sends every report that is due at <paramref name="utcNow"/>. Returns the results (for tests and logging).</summary>
    public async Task<IReadOnlyList<ReportSendResult>> RunOnceAsync(DateTimeOffset utcNow, CancellationToken cancellationToken)
    {
        var current = options.CurrentValue;
        var results = new List<ReportSendResult>();
        if (!current.Enabled || !current.IsConfigured)
        {
            return results;
        }

        var due = ReportSchedule.Due(utcNow, tz, current, history.IsScheduledDone);
        foreach (var item in due)
        {
            var lastAttempt = history.LastScheduledAttempt(item.Period.Kind, item.Period.Key);
            if (lastAttempt is { } last && utcNow - last < RetryAfterFailure)
            {
                continue;
            }

            await using var scope = scopes.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<EmailReportService>();
            var result = await service.SendAsync(item.Period, manual: false, cancellationToken, utcNow);
            results.Add(result);
            logger.LogInformation("Scheduled {Kind} report {Period}: {Status}", item.Period.Kind, item.Period.Key, result.Status);
        }

        return results;
    }
}
