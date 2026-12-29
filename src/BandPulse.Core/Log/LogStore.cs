using System.Text.Json;

namespace BandPulse.Log;

public sealed class LogStore
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    readonly string _path;
    readonly object _gate = new();
    ImportedLog _log = new();

    public LogStore(string? path = null)
    {
        _path = path ?? Services.AppPaths.LogFile;
        Load();
    }

    public int Count { get { lock (_gate) return _log.Records.Count; } }
    public DateTime? LastImportUtc { get { lock (_gate) return _log.LastImportUtc; } }
    public bool HasLog => Count > 0;

    public IReadOnlyList<AdifRecord> Snapshot()
    {
        lock (_gate) return _log.Records.ToList();
    }

    public int ImportFiles(IEnumerable<string> paths)
    {
        int added = 0;
        lock (_gate)
        {
            var keys = new HashSet<string>(_log.Records.Select(r => r.DedupKey), StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                if (!File.Exists(path)) continue;
                foreach (var rec in AdifParser.Parse(File.ReadAllText(path)))
                {
                    if (!keys.Add(rec.DedupKey)) continue;
                    _log.Records.Add(rec);
                    added++;
                }
            }
            if (added > 0 || paths.Any())
                _log.LastImportUtc = DateTime.UtcNow;
            SaveLocked();
        }
        return added;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _log = new ImportedLog();
            SaveLocked();
        }
    }

    void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            _log = JsonSerializer.Deserialize<ImportedLog>(File.ReadAllText(_path)) ?? new ImportedLog();
            _log.Records ??= [];
        }
        catch
        {
            _log = new ImportedLog();
        }
    }

    void SaveLocked()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(_log, JsonOptions));
    }
}
