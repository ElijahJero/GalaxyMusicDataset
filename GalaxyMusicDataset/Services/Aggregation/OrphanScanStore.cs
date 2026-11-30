using GalaxyMusicDataset.Data;

namespace GalaxyMusicDataset.Services.Aggregation;

public sealed record OrphanScrobbleInfo(
    long Id,
    long UnixTimestamp,
    DateTimeOffset PlayedAt,
    ScrobbleProvider Source,
    string Artist,
    string Title,
    string? Album,
    long TrackId,
    string Fingerprint);

public sealed record OrphanReviewItem(
    OrphanScrobbleInfo Orphan,
    IReadOnlyList<OrphanScrobbleInfo> Before,
    IReadOnlyList<OrphanScrobbleInfo> After);

public sealed record OrphanScanSnapshot
{
    public bool Running { get; init; }
    public ScrobbleProvider? Provider { get; init; }
    public string? ProviderName { get; init; }
    public int MatchSeconds { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public string? Error { get; init; }
    public int DaysScanned { get; init; }
    public int LocalChecked { get; init; }
    public int Matched { get; init; }
    public int IncompleteDays { get; init; }
    public IReadOnlyList<long> OrphanIds { get; init; } = Array.Empty<long>();
    public string? Message { get; init; }
}

/// <summary>
/// In-memory result of the latest orphan scan (IDs only; the page loads rows + context).
/// </summary>
public sealed class OrphanScanStore
{
    private readonly object _gate = new();
    private OrphanScanSnapshot _snapshot = new();

    public OrphanScanSnapshot Get()
    {
        lock (_gate)
        {
            return _snapshot;
        }
    }

    public bool TryBegin(ScrobbleProvider provider, string providerName, int matchSeconds)
    {
        lock (_gate)
        {
            if (_snapshot.Running)
            {
                return false;
            }

            _snapshot = new OrphanScanSnapshot
            {
                Running = true,
                Provider = provider,
                ProviderName = providerName,
                MatchSeconds = matchSeconds,
                StartedAt = DateTimeOffset.UtcNow,
                Message = $"Scanning against {providerName}…"
            };
            return true;
        }
    }

    public void UpdateProgress(int daysScanned, int localChecked, int matched, int incompleteDays, string? currentDay)
    {
        lock (_gate)
        {
            if (!_snapshot.Running)
            {
                return;
            }

            _snapshot = _snapshot with
            {
                DaysScanned = daysScanned,
                LocalChecked = localChecked,
                Matched = matched,
                IncompleteDays = incompleteDays,
                Message = currentDay is null
                    ? _snapshot.Message
                    : $"Scanning {currentDay} ({daysScanned} day(s) done)…"
            };
        }
    }

    public void Complete(
        ScrobbleProvider provider,
        string providerName,
        int matchSeconds,
        int daysScanned,
        int localChecked,
        int matched,
        int incompleteDays,
        IReadOnlyList<long> orphanIds,
        string? message)
    {
        lock (_gate)
        {
            _snapshot = new OrphanScanSnapshot
            {
                Running = false,
                Provider = provider,
                ProviderName = providerName,
                MatchSeconds = matchSeconds,
                StartedAt = _snapshot.StartedAt,
                FinishedAt = DateTimeOffset.UtcNow,
                DaysScanned = daysScanned,
                LocalChecked = localChecked,
                Matched = matched,
                IncompleteDays = incompleteDays,
                OrphanIds = orphanIds.ToList(),
                Message = message
            };
        }
    }

    public void Fail(string error)
    {
        lock (_gate)
        {
            _snapshot = _snapshot with
            {
                Running = false,
                FinishedAt = DateTimeOffset.UtcNow,
                Error = error,
                Message = error
            };
        }
    }

    public void RemoveOrphan(long scrobbleId)
    {
        lock (_gate)
        {
            if (_snapshot.OrphanIds.Count == 0 || !_snapshot.OrphanIds.Contains(scrobbleId))
            {
                return;
            }

            _snapshot = _snapshot with
            {
                OrphanIds = _snapshot.OrphanIds.Where(id => id != scrobbleId).ToList()
            };
        }
    }
}
