using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Data.Entities;
using GalaxyMusicDataset.Services.Aggregation;
using GalaxyMusicDataset.Services.Normalization;
using GalaxyMusicDataset.Services.Scrobbling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Tests;

file sealed class StaticOrphanOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;
    public T Get(string? name) => value;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

file sealed class FakeScrobbleClient : IScrobbleHistoryClient
{
    public required ScrobbleProvider Provider { get; init; }
    public required string DisplayName { get; init; }
    public bool SupportsDeletionReconcile => true;
    public Dictionary<string, List<IncomingPlay>> WindowsByDay { get; } = new();

    public Task<ScrobbleUserInfo> GetUserInfoAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new ScrobbleUserInfo("test", 0, null));

    public Task<PlayWindowResult> GetPlaysWindowAsync(
        long? fromUnix,
        long? toUnix,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var day = DateTimeOffset.FromUnixTimeSeconds((fromUnix ?? 0) + 1).UtcDateTime.Date.ToString("yyyy-MM-dd");
        WindowsByDay.TryGetValue(day, out var plays);
        plays ??= [];
        return Task.FromResult(new PlayWindowResult(plays, plays.Count, 1, true, null));
    }
}

public class OrphanScrobbleTests
{
    [Fact]
    public void Exact_timestamp_counts_as_present()
    {
        var remoteTs = new HashSet<long> { 100, 200 };
        var remotePlays = new List<(long, string)> { (100, "aaa"), (200, "bbb") };
        Assert.True(OrphanScrobbleMatch.IsPresentInRemote(100, "zzz", remoteTs, remotePlays, 2));
        Assert.False(OrphanScrobbleMatch.IsPresentInRemote(150, "zzz", remoteTs, remotePlays, 2));
    }

    [Fact]
    public void Soft_match_requires_fingerprint_within_window()
    {
        var remoteTs = new HashSet<long> { 100 };
        var fp = TrackFingerprint.Compute("Artist", "Title");
        var remotePlays = new List<(long, string)> { (100, fp) };

        Assert.True(OrphanScrobbleMatch.IsPresentInRemote(101, fp, remoteTs, remotePlays, 2));
        Assert.False(OrphanScrobbleMatch.IsPresentInRemote(101, TrackFingerprint.Compute("Other", "Song"), remoteTs, remotePlays, 2));
        Assert.False(OrphanScrobbleMatch.IsPresentInRemote(104, fp, remoteTs, remotePlays, 2));
        Assert.False(OrphanScrobbleMatch.IsPresentInRemote(101, fp, remoteTs, remotePlays, 0));
    }

    [Fact]
    public void Keep_store_persists_and_clears()
    {
        var path = Path.Combine(Path.GetTempPath(), "orphan-keeps-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new OrphanKeepStore(path);
            store.Keep(10);
            store.Keep(20);
            Assert.Equal(2, store.Count);
            Assert.True(store.Contains(10));

            var reloaded = new OrphanKeepStore(path);
            Assert.True(reloaded.Contains(20));
            reloaded.Remove(20);
            Assert.False(reloaded.Contains(20));
            reloaded.Clear();
            Assert.Equal(0, reloaded.Count);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task Scan_lists_local_plays_missing_from_remote_and_loads_context()
    {
        await using var harness = await TestDb.CreateAsync();
        var day = new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var (from, _) = ScrobbleReconcile.UtcDayRange(day);
        var keepUnix = from + 100;
        var orphanUnix = from + 200;
        var afterUnix = from + 300;

        await SeedScrobbleAsync(harness.Db, keepUnix, "Keep Artist", "Keep Song", ScrobbleProvider.LastFm);
        await SeedScrobbleAsync(harness.Db, orphanUnix, "Orphan Artist", "Orphan Song", ScrobbleProvider.LastFm);
        await SeedScrobbleAsync(harness.Db, afterUnix, "After Artist", "After Song", ScrobbleProvider.Maloja);

        var fake = new FakeScrobbleClient
        {
            Provider = ScrobbleProvider.Maloja,
            DisplayName = "Maloja"
        };
        fake.WindowsByDay["2024-06-01"] =
        [
            new IncomingPlay(
                ScrobbleProvider.Maloja,
                "Keep Artist",
                "Keep Song",
                null,
                keepUnix,
                null,
                null,
                null,
                false,
                "{}"),
            new IncomingPlay(
                ScrobbleProvider.Maloja,
                "After Artist",
                "After Song",
                null,
                afterUnix,
                null,
                null,
                null,
                false,
                "{}")
        ];

        var scanStore = new OrphanScanStore();
        var keepPath = Path.Combine(Path.GetTempPath(), "orphan-keeps-scan-" + Guid.NewGuid().ToString("N") + ".json");
        var keepStore = new OrphanKeepStore(keepPath);
        var service = CreateService(harness.Db, fake, scanStore, keepStore);

        try
        {
            await service.ScanAsync(ScrobbleProvider.Maloja, matchSecondsOverride: 2, CancellationToken.None);
            var snap = scanStore.Get();
            Assert.False(snap.Running);
            Assert.Null(snap.Error);
            Assert.Single(snap.OrphanIds);
            Assert.Equal(3, snap.LocalChecked);
            Assert.Equal(2, snap.Matched);

            var items = await service.LoadReviewItemsAsync(snap.OrphanIds, 10, 0, CancellationToken.None);
            Assert.Single(items);
            Assert.Equal("Orphan Song", items[0].Orphan.Title);
            Assert.Contains(items[0].Before, b => b.Title == "Keep Song");
            Assert.Contains(items[0].After, a => a.Title == "After Song");

            service.Keep(items[0].Orphan.Id);
            Assert.Empty(scanStore.Get().OrphanIds);
            Assert.True(keepStore.Contains(items[0].Orphan.Id));
        }
        finally
        {
            if (File.Exists(keepPath))
            {
                File.Delete(keepPath);
            }
        }
    }

    [Fact]
    public async Task Delete_removes_scrobble_and_orphan_id()
    {
        await using var harness = await TestDb.CreateAsync();
        var unix = new DateTimeOffset(2024, 6, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var scrobble = await SeedScrobbleAsync(harness.Db, unix, "A", "T", ScrobbleProvider.LastFm);

        var scanStore = new OrphanScanStore();
        scanStore.TryBegin(ScrobbleProvider.LastFm, "Last.fm", 2);
        scanStore.Complete(ScrobbleProvider.LastFm, "Last.fm", 2, 1, 1, 0, 0, [scrobble.Id], "done");
        var keepPath = Path.Combine(Path.GetTempPath(), "orphan-keeps-del-" + Guid.NewGuid().ToString("N") + ".json");
        var keepStore = new OrphanKeepStore(keepPath);
        keepStore.Keep(scrobble.Id);

        var fake = new FakeScrobbleClient { Provider = ScrobbleProvider.LastFm, DisplayName = "Last.fm" };
        var service = CreateService(harness.Db, fake, scanStore, keepStore);

        try
        {
            Assert.True(await service.DeleteAsync(scrobble.Id, CancellationToken.None));
            Assert.Empty(scanStore.Get().OrphanIds);
            Assert.False(keepStore.Contains(scrobble.Id));
            Assert.Equal(0, await harness.Db.Scrobbles.CountAsync());
        }
        finally
        {
            if (File.Exists(keepPath))
            {
                File.Delete(keepPath);
            }
        }
    }

    private static OrphanScrobbleService CreateService(
        AppDbContext db,
        IScrobbleHistoryClient client,
        OrphanScanStore scanStore,
        OrphanKeepStore keepStore) =>
        new(
            db,
            provider => provider == client.Provider ? client : null,
            provider => provider == client.Provider,
            scanStore,
            keepStore,
            new AggregationProgress(),
            new StaticOrphanOptionsMonitor<AggregationOptions>(new AggregationOptions
            {
                CrossProviderMatchSeconds = 2,
                ScrobblePageSize = 200
            }));

    private static async Task<Scrobble> SeedScrobbleAsync(
        AppDbContext db,
        long unix,
        string artistName,
        string title,
        ScrobbleProvider source)
    {
        var artist = new Artist
        {
            Name = artistName,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Artists.Add(artist);
        await db.SaveChangesAsync();

        var track = new Track
        {
            ArtistId = artist.Id,
            Title = title,
            Fingerprint = TrackFingerprint.Compute(artistName, title),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Tracks.Add(track);
        await db.SaveChangesAsync();

        var scrobble = new Scrobble
        {
            TrackId = track.Id,
            PlayedAt = DateTimeOffset.FromUnixTimeSeconds(unix),
            UnixTimestamp = unix,
            Source = source,
            OriginalArtist = artistName,
            OriginalTitle = title
        };
        db.Scrobbles.Add(scrobble);
        await db.SaveChangesAsync();
        return scrobble;
    }
}
