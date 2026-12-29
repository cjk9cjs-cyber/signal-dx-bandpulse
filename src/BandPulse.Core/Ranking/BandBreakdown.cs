using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Ranking;

public sealed class BreakdownCount
{
    public string Name { get; init; } = "";
    public int Count { get; init; }
    public double Fraction { get; init; }
    public string Label => Count <= 0 ? Name : $"{Name}  {Count}";
}

/// <summary>
/// Counts for the selected-band panel: continents, compass directions,
/// top countries, and mode mix. Uses the same spots as the table.
/// </summary>
public sealed class BandBreakdown
{
    public static readonly string[] CompassOrder = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];

    public IReadOnlyList<BreakdownCount> Continents { get; init; } = [];
    public IReadOnlyList<BreakdownCount> Directions { get; init; } = [];
    public IReadOnlyList<BreakdownCount> Countries { get; init; } = [];
    public IReadOnlyList<BreakdownCount> Modes { get; init; } = [];

    public static BandBreakdown From(IEnumerable<EnrichedSpot> spots, int topCountries = 8)
    {
        var list = spots as IReadOnlyList<EnrichedSpot> ?? spots.ToList();
        int total = list.Count;
        int countryCap = Math.Max(1, topCountries);

        var continents = Rank(list.GroupBy(s => string.IsNullOrWhiteSpace(s.Continent) ? "?" : s.Continent!), total);
        var countries = Rank(
                list.GroupBy(s =>
                {
                    string name = CountryDisplay.Name(s.Country);
                    return string.IsNullOrWhiteSpace(name) ? "?" : name;
                }),
                total)
            .Take(countryCap)
            .ToList();
        var modes = Rank(
            list.GroupBy(s => string.IsNullOrWhiteSpace(s.Spot.Mode) ? "?" : s.Spot.Mode),
            total);

        var directionCounts = CompassOrder.ToDictionary(p => p, _ => 0, StringComparer.Ordinal);
        int withBearing = 0;
        foreach (var spot in list)
        {
            if (spot.BearingDegrees is not double bearing) continue;
            string point = Maidenhead.CompassPoint(bearing);
            if (!directionCounts.ContainsKey(point)) continue;
            directionCounts[point]++;
            withBearing++;
        }

        int directionTotal = Math.Max(1, withBearing);
        var directions = CompassOrder
            .Select(point => new BreakdownCount
            {
                Name = point,
                Count = directionCounts[point],
                Fraction = directionCounts[point] / (double)directionTotal
            })
            .ToList();

        return new BandBreakdown
        {
            Continents = continents,
            Directions = directions,
            Countries = countries,
            Modes = modes
        };
    }

    static List<BreakdownCount> Rank(IEnumerable<IGrouping<string, EnrichedSpot>> groups, int total)
    {
        int denom = Math.Max(1, total);
        return groups
            .Select(g => new BreakdownCount
            {
                Name = g.Key,
                Count = g.Count(),
                Fraction = g.Count() / (double)denom
            })
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
