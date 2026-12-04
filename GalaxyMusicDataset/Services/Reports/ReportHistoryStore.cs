using System.Text.Json;
using System.Text.Json.Serialization;

namespace GalaxyMusicDataset.Services.Reports;

public enum ReportSendStatus
{
    Sent,
    Failed,
    /// <summary>Nothing to report (no plays in the period); counted as done so it is not retried.</summary>
    Skipped
}

public sealed record ReportHistoryEntry(
    ReportKind Kind,
    string PeriodKey,
    ReportSendStatus Status,
    DateTimeOffset AtUtc,
    bool Manual,
    string? Recipients,
    string? Message);

/// <summary>Small JSON log of report sends so scheduled reports are sent once per period.</summary>
public sealed class ReportHistoryStore
{
    private const int MaxEntries = 100;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly object _gate = new();

    public ReportHistoryStore(IWebHostEnvironment env)
        : this(Path.Combine(env.ContentRootPath, "App_Data", "email-report-history.json"))
    {
    }

    public ReportHistoryStore(string path)
    {
        _path = path;
    }

    public IReadOnlyList<ReportHistoryEntry> List()
    {
        lock (_gate)
        {
            return Load().OrderByDescending(e => e.AtUtc).ToList();
        }
    }

    public void Add(ReportHistoryEntry entry)
    {
        lock (_gate)
        {
            var all = Load();
            all.Add(entry);
            var trimmed = all.OrderByDescending(e => e.AtUtc).Take(MaxEntries).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(trimmed, JsonOptions));
        }
    }

    /// <summary>True when a scheduled (non-manual) send already sent or intentionally skipped this period.</summary>
    public bool IsScheduledDone(ReportKind kind, string periodKey)
    {
        lock (_gate)
        {
            return Load().Any(e =>
                !e.Manual
                && e.Kind == kind
                && e.PeriodKey == periodKey
                && e.Status is ReportSendStatus.Sent or ReportSendStatus.Skipped);
        }
    }

    public DateTimeOffset? LastScheduledAttempt(ReportKind kind, string periodKey)
    {
        lock (_gate)
        {
            return Load()
                .Where(e => !e.Manual && e.Kind == kind && e.PeriodKey == periodKey)
                .Select(e => (DateTimeOffset?)e.AtUtc)
                .Max();
        }
    }

    private List<ReportHistoryEntry> Load()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<ReportHistoryEntry>>(File.ReadAllText(_path), JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
