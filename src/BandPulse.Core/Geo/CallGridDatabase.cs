using BandPulse.Data;

namespace BandPulse.Geo;

/// <summary>
/// Callsign → Maidenhead grid. The public tree does not ship CALL3.TXT, so lookups
/// return null and callers fall back to a decoded grid or a prefix approximation.
/// </summary>
public static class CallGridDatabase
{
    static readonly Lazy<Dictionary<string, string>> Grids = new(Load);

    public static string? PreferredGrid(string? callsign, string? decodedGrid)
    {
        string? stored = Lookup(callsign);
        if (stored is { Length: 6 }) return stored;
        if (!string.IsNullOrWhiteSpace(decodedGrid)) return decodedGrid;
        return stored;
    }

    public static string? Lookup(string? callsign)
    {
        string call = Callsign.Normalize(callsign);
        if (call.Length == 0) return null;
        return Grids.Value.TryGetValue(call, out var grid) ? grid : null;
    }

    static Dictionary<string, string> Load()
    {
        var grids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in BundledData.Lines("CALL3.TXT"))
        {
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;

            var parts = line.Split(',');
            if (parts.Length < 2) continue;

            string call = parts[0].Trim().ToUpperInvariant();
            string grid = parts[1].Trim().ToUpperInvariant();
            if (call.Length == 0 || grid.Length is not (4 or 6)) continue;

            if (!grids.TryGetValue(call, out var existing) || grid.Length > existing.Length)
                grids[call] = grid;
        }
        return grids;
    }
}
