using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Services.Aggregation;
using GalaxyMusicDataset.Services.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Api.Controllers;

[ApiController]
[Authorize(Policy = ApiPolicies.Read)]
[Route("api/v1/orphans")]
[Produces("application/json")]
public sealed class OrphansApiController(
    OrphanScrobbleService orphans,
    OrphanScanStore scanStore,
    OrphanKeepStore keepStore,
    AggregationCoordinator coordinator,
    IOptionsMonitor<AggregationOptions> aggregation) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<OrphanScanResponse>> Get(
        [FromQuery] int take = 20,
        [FromQuery] int skip = 0,
        CancellationToken cancellationToken = default)
    {
        take = Math.Clamp(take, 1, 100);
        skip = Math.Max(0, skip);
        var scan = scanStore.Get();
        var items = scan.Running || scan.OrphanIds.Count == 0
            ? []
            : await orphans.LoadReviewItemsAsync(scan.OrphanIds, take, skip, cancellationToken);

        return Ok(ToResponse(scan, items, keepStore.Count, orphans.ListProviders()));
    }

    [Authorize(Policy = ApiPolicies.Write)]
    [HttpPost("scan")]
    public ActionResult<JobQueuedResponse> Scan([FromBody] OrphanScanRequest? body)
    {
        var provider = AggregationOptions.ParseScrobbleProvider(body?.Provider)
                       ?? aggregation.CurrentValue.ResolvedPrimaryScrobbleSource;
        if (!orphans.ListProviders().Any(p => p.Provider == provider && p.Configured))
        {
            return BadRequest(new ApiError($"Scrobble source '{provider}' is not configured."));
        }

        if (scanStore.Get().Running)
        {
            return Conflict(new ApiError("An orphan scan is already running."));
        }

        coordinator.TryEnqueue(new AggregationCommand(
            AggregationCommandKind.ScanOrphans,
            Provider: provider,
            MatchSeconds: body?.MatchSeconds));
        return Accepted(new JobQueuedResponse(true, $"orphans-scan:{provider}"));
    }

    [Authorize(Policy = ApiPolicies.Write)]
    [HttpPost("{id:long}/keep")]
    public ActionResult Keep(long id)
    {
        orphans.Keep(id);
        return Ok(new JobQueuedResponse(true, $"orphans-keep:{id}"));
    }

    [Authorize(Policy = ApiPolicies.Write)]
    [HttpDelete("{id:long}")]
    public async Task<ActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var removed = await orphans.DeleteAsync(id, cancellationToken);
        if (!removed)
        {
            return NotFound(new ApiError("Scrobble not found."));
        }

        return Ok(new JobQueuedResponse(true, $"orphans-delete:{id}"));
    }

    [Authorize(Policy = ApiPolicies.Write)]
    [HttpPost("keeps/clear")]
    public ActionResult ClearKeeps()
    {
        keepStore.Clear();
        return Ok(new JobQueuedResponse(true, "orphans-keeps-clear"));
    }

    private static OrphanScanResponse ToResponse(
        OrphanScanSnapshot scan,
        IReadOnlyList<OrphanReviewItem> items,
        int keptCount,
        IReadOnlyList<(ScrobbleProvider Provider, string Name, bool Configured)> providers) =>
        new(
            scan.Running,
            scan.Provider?.ToString(),
            scan.ProviderName,
            scan.MatchSeconds,
            scan.StartedAt,
            scan.FinishedAt,
            scan.Error,
            scan.DaysScanned,
            scan.LocalChecked,
            scan.Matched,
            scan.IncompleteDays,
            scan.OrphanIds.Count,
            keptCount,
            scan.Message,
            providers.Select(p => new OrphanProviderDto(p.Provider.ToString(), p.Name, p.Configured)).ToList(),
            items.Select(ToItem).ToList());

    private static OrphanReviewItemDto ToItem(OrphanReviewItem item) =>
        new(ToInfo(item.Orphan), item.Before.Select(ToInfo).ToList(), item.After.Select(ToInfo).ToList());

    private static OrphanScrobbleDto ToInfo(OrphanScrobbleInfo info) =>
        new(
            info.Id,
            info.UnixTimestamp,
            info.PlayedAt,
            info.Source.ToString(),
            info.Artist,
            info.Title,
            info.Album,
            info.TrackId,
            info.Fingerprint);
}

public sealed record OrphanScanRequest(string? Provider, int? MatchSeconds);

public sealed record OrphanProviderDto(string Provider, string Name, bool Configured);

public sealed record OrphanScrobbleDto(
    long Id,
    long UnixTimestamp,
    DateTimeOffset PlayedAt,
    string Source,
    string Artist,
    string Title,
    string? Album,
    long TrackId,
    string Fingerprint);

public sealed record OrphanReviewItemDto(
    OrphanScrobbleDto Orphan,
    IReadOnlyList<OrphanScrobbleDto> Before,
    IReadOnlyList<OrphanScrobbleDto> After);

public sealed record OrphanScanResponse(
    bool Running,
    string? Provider,
    string? ProviderName,
    int MatchSeconds,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Error,
    int DaysScanned,
    int LocalChecked,
    int Matched,
    int IncompleteDays,
    int OrphanCount,
    int KeptCount,
    string? Message,
    IReadOnlyList<OrphanProviderDto> Providers,
    IReadOnlyList<OrphanReviewItemDto> Items);
