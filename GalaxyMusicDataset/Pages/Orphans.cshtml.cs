using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Services.Aggregation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Pages;

[Authorize]
public class OrphansModel(
    OrphanScrobbleService orphans,
    OrphanScanStore scanStore,
    OrphanKeepStore keepStore,
    AggregationCoordinator coordinator,
    IOptionsMonitor<AggregationOptions> aggregation) : PageModel
{
    public const int PageSize = 20;

    [BindProperty]
    public string Provider { get; set; } = "";

    [BindProperty]
    public int? MatchSeconds { get; set; }

    [BindProperty(SupportsGet = true)]
    public int P { get; set; } = 1;

    public OrphanScanSnapshot Scan { get; private set; } = new();
    public IReadOnlyList<(ScrobbleProvider Provider, string Name, bool Configured)> Providers { get; private set; } = [];
    public IReadOnlyList<OrphanReviewItem> Items { get; private set; } = [];
    public int KeptCount { get; private set; }
    public int TotalOrphans { get; private set; }
    public int TotalPages { get; private set; }
    public string? Notice { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Notice = TempData["Notice"] as string;
        Error = TempData["Error"] as string;
        await LoadAsync(cancellationToken);
    }

    public IActionResult OnPostScan()
    {
        var provider = AggregationOptions.ParseScrobbleProvider(Provider)
                       ?? aggregation.CurrentValue.ResolvedPrimaryScrobbleSource;
        if (!orphans.ListProviders().Any(p => p.Provider == provider && p.Configured))
        {
            TempData["Error"] = $"Scrobble source '{provider}' is not configured.";
            return RedirectToPage();
        }

        if (scanStore.Get().Running)
        {
            TempData["Notice"] = "A scan is already running.";
            return RedirectToPage(new { P });
        }

        coordinator.TryEnqueue(new AggregationCommand(
            AggregationCommandKind.ScanOrphans,
            Provider: provider,
            MatchSeconds: MatchSeconds));
        TempData["Notice"] = $"Queued orphan scan against {provider}.";
        return RedirectToPage(new { P = 1 });
    }

    public async Task<IActionResult> OnPostKeepAsync(long id, int p, CancellationToken cancellationToken)
    {
        orphans.Keep(id);
        await Task.CompletedTask;
        return RedirectToPage(new { P = Math.Max(1, p) });
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, int p, CancellationToken cancellationToken)
    {
        await orphans.DeleteAsync(id, cancellationToken);
        return RedirectToPage(new { P = Math.Max(1, p) });
    }

    public IActionResult OnPostClearKeeps()
    {
        keepStore.Clear();
        TempData["Notice"] = "Cleared kept orphan marks. Run a scan again to re-list them.";
        return RedirectToPage(new { P = 1 });
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        LoadFormDefaults();
        Scan = scanStore.Get();
        Providers = orphans.ListProviders();
        KeptCount = keepStore.Count;

        var ids = Scan.OrphanIds;
        TotalOrphans = ids.Count;
        TotalPages = Math.Max(1, (int)Math.Ceiling(TotalOrphans / (double)PageSize));
        if (P < 1)
        {
            P = 1;
        }

        if (P > TotalPages)
        {
            P = TotalPages;
        }

        if (!Scan.Running && ids.Count > 0)
        {
            Items = await orphans.LoadReviewItemsAsync(ids, PageSize, (P - 1) * PageSize, cancellationToken);
            // Drop IDs that no longer exist (deleted outside this page).
            if (Items.Count < Math.Min(PageSize, TotalOrphans - (P - 1) * PageSize))
            {
                foreach (var missing in ids.Skip((P - 1) * PageSize).Take(PageSize)
                             .Where(id => Items.All(i => i.Orphan.Id != id)))
                {
                    scanStore.RemoveOrphan(missing);
                }

                Scan = scanStore.Get();
                ids = Scan.OrphanIds;
                TotalOrphans = ids.Count;
                TotalPages = Math.Max(1, (int)Math.Ceiling(TotalOrphans / (double)PageSize));
                Items = await orphans.LoadReviewItemsAsync(ids, PageSize, (P - 1) * PageSize, cancellationToken);
            }
        }
    }

    private void LoadFormDefaults()
    {
        if (string.IsNullOrWhiteSpace(Provider))
        {
            Provider = (scanStore.Get().Provider ?? aggregation.CurrentValue.ResolvedPrimaryScrobbleSource).ToString();
        }

        MatchSeconds ??= scanStore.Get().FinishedAt is not null
            ? scanStore.Get().MatchSeconds
            : aggregation.CurrentValue.CrossProviderMatchSeconds;
    }
}
