using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Services.Aggregation;

public sealed class AggregationHostedService(
    IServiceScopeFactory scopes,
    AggregationCoordinator coordinator,
    AggregationProgress progress,
    IOptionsMonitor<AggregationOptions> options,
    ExternalClientFactory clients,
    ILogger<AggregationHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var deletionCheckPaused = false;
        DateTimeOffset? lastDeletionCheckUtc = null;
        await using (var boot = scopes.CreateAsyncScope())
        {
            var db = boot.ServiceProvider.GetRequiredService<AppDbContext>();
            var state = await db.GetSyncStateAsync(stoppingToken);
            deletionCheckPaused = state.DeletionCheckPaused;
            lastDeletionCheckUtc = state.LastDeletionCheckUtc;
            progress.SetEnrichmentPaused(state.EnrichmentPaused);
            var lookups = boot.ServiceProvider.GetRequiredService<MusicBrainzLookupService>();
            var requeued = await lookups.RequeueTransientFailuresAsync(stoppingToken);
            if (requeued > 0)
            {
                progress.Log($"Requeued {requeued} MusicBrainz lookup(s) that failed because the server was busy.");
            }

            var metadata = boot.ServiceProvider.GetRequiredService<MetadataEnrichmentService>();
            var vocaRequeued = await metadata.RequeueVocaDbFamilyFalseNegativesAsync(stoppingToken);
            if (vocaRequeued > 0)
            {
                progress.Log($"Requeued {vocaRequeued} VocaDB-family search(es) that were marked not-found by the broken title+artist query.");
            }
        }

        progress.Log("Aggregation worker started.");
        var primary = options.CurrentValue.ResolvedPrimaryScrobbleSource;
        if (clients.IsScrobbleProviderConfigured(primary))
        {
            coordinator.TryEnqueue(new AggregationCommand(AggregationCommandKind.SyncIncremental));
            coordinator.TryEnqueue(new AggregationCommand(AggregationCommandKind.Backfill, 3));
            if (ScrobbleReconcile.NightlyCheckDue(lastDeletionCheckUtc, DateTimeOffset.UtcNow, deletionCheckPaused))
            {
                coordinator.TryEnqueue(new AggregationCommand(AggregationCommandKind.ReconcileRecent));
            }
        }
        else
        {
            progress.Log(
                $"Primary scrobble source '{primary}' is not configured. Set it on Settings (Last.fm, Maloja, ListenBrainz, or Libre.fm).");
        }

        var incrementalTimer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, options.CurrentValue.IncrementalIntervalMinutes)));
        var commandTask = ProcessCommandsAsync(stoppingToken);
        var timerTask = RunTimerAsync(incrementalTimer, stoppingToken);
        var enrichTask = RunEnrichmentLoopAsync(stoppingToken);
        await Task.WhenAll(commandTask, timerTask, enrichTask);
    }

    private async Task RunTimerAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (!clients.IsScrobbleProviderConfigured(options.CurrentValue.ResolvedPrimaryScrobbleSource))
                {
                    continue;
                }

                coordinator.TryEnqueue(new AggregationCommand(AggregationCommandKind.SyncIncremental));
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var state = await db.GetSyncStateAsync(stoppingToken);
                if (!state.IsBackfillComplete)
                {
                    coordinator.TryEnqueue(new AggregationCommand(AggregationCommandKind.Backfill, 7));
                }

                if (!progress.SyncRunning &&
                    ScrobbleReconcile.NightlyCheckDue(state.LastDeletionCheckUtc, DateTimeOffset.UtcNow, state.DeletionCheckPaused))
                {
                    coordinator.TryEnqueue(new AggregationCommand(AggregationCommandKind.ReconcileRecent));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ProcessCommandsAsync(CancellationToken stoppingToken)
    {
        await foreach (var command in coordinator.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sync = scope.ServiceProvider.GetRequiredService<ScrobbleSyncService>();
                var lookups = scope.ServiceProvider.GetRequiredService<MusicBrainzLookupService>();
                switch (command.Kind)
                {
                    case AggregationCommandKind.SyncIncremental:
                        await sync.RefreshUserInfoAsync(stoppingToken);
                        await sync.SyncIncrementalAsync(stoppingToken);
                        break;
                    case AggregationCommandKind.Backfill:
                        await sync.BackfillNextDaysAsync(command.BackfillDays, stoppingToken);
                        break;
                    case AggregationCommandKind.RetryFailedLookups:
                        await lookups.RetryFailedAsync(stoppingToken);
                        progress.Log("Queued failed/not-found lookups for retry.");
                        break;
                    case AggregationCommandKind.ReconcileRecent:
                        await sync.ReconcileRecentAsync(stoppingToken);
                        break;
                    case AggregationCommandKind.ReconcileFull:
                        await sync.ReconcileFullAsync(stoppingToken);
                        break;
                    case AggregationCommandKind.ScanOrphans:
                    {
                        var orphans = scope.ServiceProvider.GetRequiredService<OrphanScrobbleService>();
                        var provider = command.Provider
                                       ?? options.CurrentValue.ResolvedPrimaryScrobbleSource;
                        await orphans.ScanAsync(provider, command.MatchSeconds, stoppingToken);
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Aggregation command {Kind} failed", command.Kind);
                progress.Error($"{command.Kind} failed: {ex.Message}");
            }
        }
    }

    private async Task RunEnrichmentLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (progress.EnrichmentPaused || progress.SyncRunning)
                {
                    await Task.Delay(1000, stoppingToken);
                    continue;
                }

                await using var scope = scopes.CreateAsyncScope();
                var lookups = scope.ServiceProvider.GetRequiredService<MusicBrainzLookupService>();
                var metadata = scope.ServiceProvider.GetRequiredService<MetadataEnrichmentService>();
                progress.SetEnrichmentRunning(true);

                var worked = await lookups.ProcessNextAsync(stoppingToken);
                if (worked == 0)
                {
                    worked = await metadata.EnrichNextAsync(stoppingToken);
                }

                progress.SetEnrichmentRunning(worked > 0);
                if (worked == 0)
                {
                    if (progress.Phase != "Idle" && !progress.SyncRunning)
                    {
                        progress.SetPhase("Idle");
                        progress.SetCurrentItem(null);
                    }

                    await Task.Delay(2500, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Enrichment loop failed");
                progress.Error("Enrichment loop: " + ex.Message);
                await Task.Delay(3000, stoppingToken);
            }
        }
    }
}
