using System.Text.Json;

namespace GalaxyMusicDataset.Services.Aggregation;

/// <summary>
/// Persists scrobble IDs the admin marked as "keep" during orphan review so they
/// stay hidden on later scans until the scrobble is deleted or keeps are cleared.
/// </summary>
public sealed class OrphanKeepStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;
    private readonly object _gate = new();
    private HashSet<long> _kept = [];

    public OrphanKeepStore(IWebHostEnvironment env)
        : this(Path.Combine(env.ContentRootPath, "App_Data", "orphan-keeps.json"))
    {
    }

    public OrphanKeepStore(string path)
    {
        _path = path;
        Load();
    }

    public IReadOnlySet<long> All()
    {
        lock (_gate)
        {
            return _kept.ToHashSet();
        }
    }

    public bool Contains(long scrobbleId)
    {
        lock (_gate)
        {
            return _kept.Contains(scrobbleId);
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _kept.Count;
            }
        }
    }

    public void Keep(long scrobbleId)
    {
        lock (_gate)
        {
            if (!_kept.Add(scrobbleId))
            {
                return;
            }

            SaveUnlocked();
        }
    }

    public void Remove(long scrobbleId)
    {
        lock (_gate)
        {
            if (!_kept.Remove(scrobbleId))
            {
                return;
            }

            SaveUnlocked();
        }
    }

    public void RemoveMany(IEnumerable<long> scrobbleIds)
    {
        lock (_gate)
        {
            var changed = false;
            foreach (var id in scrobbleIds)
            {
                changed |= _kept.Remove(id);
            }

            if (changed)
            {
                SaveUnlocked();
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_kept.Count == 0)
            {
                return;
            }

            _kept.Clear();
            SaveUnlocked();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            var json = File.ReadAllText(_path);
            var file = JsonSerializer.Deserialize<OrphanKeepFile>(json, JsonOptions);
            _kept = file?.ScrobbleIds?.ToHashSet() ?? [];
        }
        catch
        {
            _kept = [];
        }
    }

    private void SaveUnlocked()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var payload = new OrphanKeepFile
        {
            UpdatedAt = DateTimeOffset.UtcNow,
            ScrobbleIds = _kept.OrderBy(id => id).ToList()
        };
        File.WriteAllText(_path, JsonSerializer.Serialize(payload, JsonOptions));
    }

    private sealed class OrphanKeepFile
    {
        public DateTimeOffset? UpdatedAt { get; set; }
        public List<long> ScrobbleIds { get; set; } = [];
    }
}
