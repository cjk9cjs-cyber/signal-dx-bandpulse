using System.Text.Json;
using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Services;

public sealed class WantedStore
{
    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    readonly string _path;
    readonly List<WantedEntry> _items = [];
    readonly object _gate = new();

    public WantedStore(string? path = null)
    {
        _path = path ?? AppPaths.WantedFile;
        Load();
    }

    public IReadOnlyList<WantedEntry> Snapshot()
    {
        lock (_gate) return _items.Select(Clone).ToList();
    }

    public bool HasItems
    {
        get { lock (_gate) return _items.Count > 0; }
    }

    public bool Add(WantedEntry entry)
    {
        string norm = entry.Normalize();
        if (norm.Length == 0) return false;
        entry.Value = norm;
        lock (_gate)
        {
            if (_items.Any(e => e.Kind == entry.Kind &&
                                string.Equals(e.Normalize(), norm, StringComparison.OrdinalIgnoreCase)))
                return false;
            _items.Add(Clone(entry));
            SaveLocked();
            return true;
        }
    }

    public bool Remove(WantedEntry entry)
    {
        lock (_gate)
        {
            string norm = entry.Normalize();
            int removed = _items.RemoveAll(e =>
                e.Kind == entry.Kind &&
                string.Equals(e.Normalize(), norm, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) return false;
            SaveLocked();
            return true;
        }
    }

    public string? Match(string? call, string? state, string? country)
    {
        string c = (call ?? "").Trim();
        string st = (state ?? "").Trim();
        string co = (country ?? "").Trim();
        string? iso = CountryFlag.ToIso(co, st);

        lock (_gate)
        {
            foreach (var e in _items)
            {
                string v = e.Normalize();
                if (v.Length == 0) continue;
                switch (e.Kind)
                {
                    case WantedKind.Call:
                        if (c.Length > 0 && string.Equals(c, v, StringComparison.OrdinalIgnoreCase))
                            return $"call {v}";
                        break;
                    case WantedKind.State:
                        if (st.Length > 0 && string.Equals(st, v, StringComparison.OrdinalIgnoreCase))
                            return $"state {v}";
                        break;
                    case WantedKind.Country:
                        if (co.Length > 0 && co.Equals(v, StringComparison.OrdinalIgnoreCase))
                            return $"country {v}";
                        string? wantedIso = CountryFlag.ResolveIso(v);
                        if (wantedIso is not null && iso is not null &&
                            wantedIso.Equals(iso, StringComparison.OrdinalIgnoreCase))
                            return $"country {v}";
                        break;
                }
            }
        }
        return null;
    }

    void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            var list = JsonSerializer.Deserialize<List<WantedEntry>>(File.ReadAllText(_path), JsonOpts);
            if (list is null) return;
            lock (_gate)
            {
                _items.Clear();
                foreach (var e in list)
                {
                    if (e is null) continue;
                    e.Value = e.Normalize();
                    if (e.Value.Length == 0) continue;
                    _items.Add(e);
                }
            }
        }
        catch
        {
            // keep empty
        }
    }

    void SaveLocked()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(_items.Select(Clone).ToList(), JsonOpts));
    }

    static WantedEntry Clone(WantedEntry e) => new() { Kind = e.Kind, Value = e.Value ?? "" };
}
