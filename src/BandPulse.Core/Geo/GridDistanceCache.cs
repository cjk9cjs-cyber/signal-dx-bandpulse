using System.Collections.Concurrent;

namespace BandPulse.Geo;

/// <summary>
/// Caches Maidenhead distance and bearing lookups. Spot ingest asks for the same
/// home grid and station grids over and over, so the great-circle math runs once.
/// </summary>
public static class GridDistanceCache
{
    static readonly ConcurrentDictionary<string, double?> Distances = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string, double?> Bearings = new(StringComparer.Ordinal);

    public static double? DistanceMiles(string? fromGrid, string? toGrid)
    {
        if (string.IsNullOrWhiteSpace(fromGrid) || string.IsNullOrWhiteSpace(toGrid))
            return Maidenhead.DistanceMiles(fromGrid, toGrid);
        string key = Key(fromGrid, toGrid);
        return Distances.GetOrAdd(key, _ => Maidenhead.DistanceMiles(fromGrid, toGrid));
    }

    public static double? BearingDegrees(string? fromGrid, string? toGrid)
    {
        if (string.IsNullOrWhiteSpace(fromGrid) || string.IsNullOrWhiteSpace(toGrid))
            return Maidenhead.BearingDegrees(fromGrid, toGrid);
        string key = Key(fromGrid, toGrid);
        return Bearings.GetOrAdd(key, _ => Maidenhead.BearingDegrees(fromGrid, toGrid));
    }

    public static void Clear()
    {
        Distances.Clear();
        Bearings.Clear();
    }

    static string Key(string fromGrid, string toGrid) =>
        fromGrid.Trim().ToUpperInvariant() + ">" + toGrid.Trim().ToUpperInvariant();
}
