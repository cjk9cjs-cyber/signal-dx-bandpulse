using System.Text.Json;
using BandPulse.Models;

namespace BandPulse.Services;

public sealed class SpotCache
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    readonly string _path;

    public SpotCache(string? path = null) => _path = path ?? AppPaths.SpotCacheFile;

    public List<Spot> Load(TimeSpan maxAge)
    {
        if (!File.Exists(_path)) return [];
        try
        {
            var spots = JsonSerializer.Deserialize<List<Spot>>(File.ReadAllText(_path)) ?? [];
            DateTime cutoff = DateTime.UtcNow - maxAge;
            var keep = spots.Where(s => s.Utc >= cutoff).ToList();
            foreach (var spot in keep)
                spot.Arrival = SpotArrival.Cache;
            return keep;
        }
        catch
        {
            return [];
        }
    }

    public void Save(IEnumerable<Spot> spots)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            DateTime cutoff = DateTime.UtcNow.AddHours(-2);
            var keep = spots.Where(s => s.Utc >= cutoff).OrderBy(s => s.Utc).TakeLast(40000).ToList();
            File.WriteAllText(_path, JsonSerializer.Serialize(keep, JsonOptions));
        }
        catch
        {
            // Cache is best-effort.
        }
    }
}
