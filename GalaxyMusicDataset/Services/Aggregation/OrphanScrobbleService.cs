using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Data.Entities;
using GalaxyMusicDataset.Services.Normalization;
using GalaxyMusicDataset.Services.Scrobbling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Services.Aggregation;

public sealed class OrphanScrobbleService
{
    public const int ContextNeighbors = 2;

    private readonly AppDbContext _db;
    private readonly Func<ScrobbleProvider?, IScrobbleHistoryClient?> _tryCreateClient;
    private readonly Func<ScrobbleProvider, bool> _isConfigured;
    private readonly OrphanScanStore _scanStore;
    private readonly OrphanKeepStore _keepStore;
    private readonly AggregationProgress _progress;
    private readonly IOptionsMonitor<AggregationOptions> _aggregationOptions;

    public OrphanScrobbleService(
        AppDbContext db,
        ExternalClientFactory clients,
        OrphanScanStore scanStore,
        OrphanKeepStore keepStore,
        AggregationProgress progress,
        IOptionsMonitor<AggregationOptions> aggregationOptions)
        : this(
            db,
            clients.TryCreateScrobbleClient,
            clients.IsScrobbleProviderConfigured,
            scanStore,
            keepStore,
            progress,
            aggregationOptions)
    {
    }

    public OrphanScrobbleService(
        AppDbContext db,
        Func<ScrobbleProvider?, IScrobbleHistoryClient?> tryCreateClient,
        Func<ScrobbleProvider, bool> isConfigured,
        OrphanScanStore scanStore,
        OrphanKeepStore keepStore,
        AggregationProgress progress,
        IOptionsMonitor<AggregationOptions> aggregationOptions)
    {
        _db = db;
        _tryCreateClient = tryCreateClient;
        _isConfigured = isConfigured;
        _scanStore = scanStore;
        _keepStore = keepStore;
        _progress = progress;
        _aggregationOptions = aggregationOptions;
    }

    public IReadOnlyList<(ScrobbleProvider Provider, string Name, bool Configured)> ListProviders()
    {
        return new (ScrobbleProvider, string, bool)[]
        {
            (ScrobbleProvider.LastFm, "Last.fm", _isConfigured(ScrobbleProvider.LastFm)),
            (ScrobbleProvider.Maloja, "Maloja", _isConfigured(ScrobbleProvider.Maloja)),
            (ScrobbleProvider.ListenBrainz, "ListenBrainz", _isConfigured(ScrobbleProvider.ListenBrainz)),
            (ScrobbleProvider.LibreFm, "Libre.fm", _isConfigured(ScrobbleProvider.LibreFm))
        };
    }

    public async Task ScanAsync(ScrobbleProvider provider, int? matchSecondsOverride, CancellationToken cancellationToken)
    {
        var client = _tryCreateClient(provider)
                     ?? throw new InvalidOperationException(
                         $"Scrobble source '{provider}' is not configured. Set credentials on Settings.");

        var matchSeconds = Math.Max(
            0,
            matchSecondsOverride ?? _aggregationOptions.CurrentValue.CrossProviderMatchSeconds);
        if (!_scanStore.TryBegin(provider, client.DisplayName, matchSeconds))
        {
            throw new InvalidOperationException("An orphan scan is already running.");
        }

        _progress.SetSyncRunning(true);
        _progress.SetPhase($"{client.DisplayName} orphan scan");
        try
        {
            var days = await LoadLocalUtcDaysAsync(cancellationToken);
            if (days.Count == 0)
            {
                _scanStore.Complete(
                    provider,
                    client.DisplayName,
                    matchSeconds,
                    0,
                    0,
                    0,
                    0,
                    [],
                    "No local scrobbles to compare.");
                return;
            }

            var kept = _keepStore.All();
            var orphanIds = new List<long>();
            var localChecked = 0;
            var matched = 0;
            var incompleteDays = 0;
            var daysDone = 0;
            var pageSize = PageSize();

            foreach (var day in days)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (fromInclusive, toExclusive) = ScrobbleReconcile.UtcDayRange(day);
                var (apiFrom, apiTo) = ScrobbleReconcile.LastFmWindow(fromInclusive, toExclusive);
                _progress.SetCurrentItem($"Orphan scan {day:yyyy-MM-dd}");
                _progress.Log($"Orphan scan {day:yyyy-MM-dd} via {client.DisplayName}.");

                var window = await client.GetPlaysWindowAsync(apiFrom, apiTo, pageSize, cancellationToken);
                var locals = await _db.Scrobbles
                    .AsNoTracking()
                    .Where(s => s.UnixTimestamp >= fromInclusive && s.UnixTimestamp < toExclusive)
                    .Select(s => new
                    {
                        s.Id,
                        s.UnixTimestamp,
                        Fingerprint = s.Track.Fingerprint
                    })
                    .ToListAsync(cancellationToken);

                if (!window.Ok)
                {
                    // Same rule as reconcile deletes: incomplete remote windows must not
                    // invent orphans that may still exist on the provider.
                    incompleteDays++;
                    if (window.Warning is not null)
                    {
                        _progress.Log(window.Warning);
                    }

                    daysDone++;
                    _scanStore.UpdateProgress(daysDone, localChecked, matched, incompleteDays, day.ToString("yyyy-MM-dd"));
                    continue;
                }

                var remotePlays = window.Plays
                    .Where(p => !p.IsNowPlaying && p.TimestampUnix is > 0)
                    .Select(p => (
                        Unix: p.TimestampUnix!.Value,
                        Fingerprint: TrackFingerprint.Compute(p.ArtistName, p.TrackName)))
                    .ToList();
                var remoteTimestamps = remotePlays.Select(p => p.Unix).ToHashSet();

                foreach (var local in locals)
                {
                    localChecked++;
                    if (OrphanScrobbleMatch.IsPresentInRemote(
                            local.UnixTimestamp,
                            local.Fingerprint,
                            remoteTimestamps,
                            remotePlays,
                            matchSeconds))
                    {
                        matched++;
                        continue;
                    }

                    if (!kept.Contains(local.Id))
                    {
                        orphanIds.Add(local.Id);
                    }
                }

                daysDone++;
                _scanStore.UpdateProgress(daysDone, localChecked, matched, incompleteDays, day.ToString("yyyy-MM-dd"));
                _progress.SetJobCounts(localChecked, matched, orphanIds.Count);
            }

            orphanIds.Sort();
            var message = incompleteDays == 0
                ? $"Found {orphanIds.Count} orphan scrobble(s) across {daysDone} day(s) ({matched} matched, {localChecked} checked)."
                : $"Found {orphanIds.Count} orphan scrobble(s) across {daysDone} day(s) ({matched} matched, {localChecked} checked). Skipped {incompleteDays} incomplete remote day(s).";
            _progress.Log(message);
            _scanStore.Complete(
                provider,
                client.DisplayName,
                matchSeconds,
                daysDone,
                localChecked,
                matched,
                incompleteDays,
                orphanIds,
                message);
        }
        catch (OperationCanceledException)
        {
            _scanStore.Fail("Orphan scan cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            _progress.Error(ex.Message);
            _scanStore.Fail(ex.Message);
            throw;
        }
        finally
        {
            _progress.SetSyncRunning(false);
            _progress.SetPhase("Idle");
            _progress.SetCurrentItem(null);
        }
    }

    public async Task<IReadOnlyList<OrphanReviewItem>> LoadReviewItemsAsync(
        IReadOnlyList<long> orphanIds,
        int take,
        int skip,
        CancellationToken cancellationToken)
    {
        if (orphanIds.Count == 0 || take <= 0)
        {
            return [];
        }

        var pageIds = orphanIds.Skip(skip).Take(take).ToList();
        if (pageIds.Count == 0)
        {
            return [];
        }

        var orphans = await _db.Scrobbles
            .AsNoTracking()
            .Where(s => pageIds.Contains(s.Id))
            .Select(s => new OrphanScrobbleInfo(
                s.Id,
                s.UnixTimestamp,
                s.PlayedAt,
                s.Source,
                s.OriginalArtist,
                s.OriginalTitle,
                s.OriginalAlbum,
                s.TrackId,
                s.Track.Fingerprint))
            .ToListAsync(cancellationToken);

        var byId = orphans.ToDictionary(o => o.Id);
        var ordered = pageIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        var items = new List<OrphanReviewItem>(ordered.Count);
        foreach (var orphan in ordered)
        {
            var before = await LoadNeighborsAsync(orphan.UnixTimestamp, before: true, cancellationToken);
            var after = await LoadNeighborsAsync(orphan.UnixTimestamp, before: false, cancellationToken);
            items.Add(new OrphanReviewItem(orphan, before, after));
        }

        return items;
    }

    public async Task<bool> DeleteAsync(long scrobbleId, CancellationToken cancellationToken)
    {
        var removed = await _db.Scrobbles
            .Where(s => s.Id == scrobbleId)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed > 0)
        {
            _keepStore.Remove(scrobbleId);
            _scanStore.RemoveOrphan(scrobbleId);
            return true;
        }

        _scanStore.RemoveOrphan(scrobbleId);
        _keepStore.Remove(scrobbleId);
        return false;
    }

    public void Keep(long scrobbleId)
    {
        _keepStore.Keep(scrobbleId);
        _scanStore.RemoveOrphan(scrobbleId);
    }

    private async Task<IReadOnlyList<OrphanScrobbleInfo>> LoadNeighborsAsync(
        long unix,
        bool before,
        CancellationToken cancellationToken)
    {
        IQueryable<Scrobble> query = _db.Scrobbles.AsNoTracking();
        if (before)
        {
            query = query
                .Where(s => s.UnixTimestamp < unix)
                .OrderByDescending(s => s.UnixTimestamp);
        }
        else
        {
            query = query
                .Where(s => s.UnixTimestamp > unix)
                .OrderBy(s => s.UnixTimestamp);
        }

        var rows = await query
            .Take(ContextNeighbors)
            .Select(s => new OrphanScrobbleInfo(
                s.Id,
                s.UnixTimestamp,
                s.PlayedAt,
                s.Source,
                s.OriginalArtist,
                s.OriginalTitle,
                s.OriginalAlbum,
                s.TrackId,
                s.Track.Fingerprint))
            .ToListAsync(cancellationToken);

        if (before)
        {
            rows.Reverse();
        }

        return rows;
    }

    private async Task<List<DateTime>> LoadLocalUtcDaysAsync(CancellationToken cancellationToken)
    {
        var stamps = await _db.Scrobbles
            .AsNoTracking()
            .Select(s => s.UnixTimestamp)
            .Distinct()
            .ToListAsync(cancellationToken);

        return stamps
            .Select(u => DateTimeOffset.FromUnixTimeSeconds(u).UtcDateTime.Date)
            .Distinct()
            .OrderByDescending(d => d)
            .ToList();
    }

    private int PageSize()
    {
        var agg = _aggregationOptions.CurrentValue;
        return Math.Max(1, agg.ScrobblePageSize > 0 ? agg.ScrobblePageSize : agg.LastFmPageSize);
    }
}
