using BandPulse.Band;
using BandPulse.Geo;
using BandPulse.Log;
using BandPulse.Models;

namespace BandPulse.Ranking;

public sealed class BandRank
{
    public string Band { get; set; } = "";
    public int UniqueStations { get; set; }
    public int SpotCount { get; set; }
    public int? TypicalSnr { get; set; }
    public int? TypicalMiles { get; set; }
    public int? MaxMiles { get; set; }
    public string Trend { get; set; } = "steady";
    public double BarFraction { get; set; }
    public bool IsTop { get; set; }
    public int DxFeedCount { get; set; }
    public int NeededCountries { get; set; }
}

public static class BandRanker
{
    public static IReadOnlyList<BandRank> Rank(
        IEnumerable<EnrichedSpot> spots,
        AppSettings settings,
        DateTime utcNow,
        LogMatcher? log = null)
    {
        DateTime cutoff = utcNow.AddMinutes(-Math.Max(1, settings.WindowMinutes));
        DateTime mid = utcNow.AddMinutes(-Math.Max(1, settings.WindowMinutes) / 2.0);

        var psk = spots.Where(s =>
            s.Spot.Source == SpotSourceKind.PskReporter &&
            s.Spot.Utc >= cutoff &&
            ModeOk(s.Spot.Mode, settings.ModeFilter) &&
            ContinentOk(s, settings) &&
            PerspectiveOk(s, settings) &&
            NeededOk(s, settings, log)).ToList();

        var dx = spots.Where(s =>
            s.Spot.Source == SpotSourceKind.DxFeed &&
            s.Spot.Utc >= cutoff &&
            ModeOk(s.Spot.Mode, settings.ModeFilter) &&
            DxScopeOk(s, settings)).ToList();

        var bands = psk.Select(s => s.Spot.Band)
            .Concat(dx.Select(s => s.Spot.Band))
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var ranks = new List<BandRank>();
        foreach (string band in bands)
        {
            var rows = psk.Where(s => s.Spot.Band.Equals(band, StringComparison.OrdinalIgnoreCase)).ToList();
            var stations = rows.Select(StationKey).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var earlier = rows.Where(s => s.Spot.Utc < mid).Select(StationKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var later = rows.Where(s => s.Spot.Utc >= mid).Select(StationKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var snrs = rows.Where(s => s.Spot.SnrDb is not null).Select(s => s.Spot.SnrDb!.Value).OrderBy(v => v).ToList();
            var miles = rows.Where(s => s.DistanceMiles is not null).Select(s => s.DistanceMiles!.Value).OrderBy(v => v).ToList();

            int needed = 0;
            if (log?.HasLog == true)
            {
                needed = rows.Where(s => s.Needed)
                    .Select(s => s.Dxcc?.ToString() ?? s.Country)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();
            }

            ranks.Add(new BandRank
            {
                Band = band,
                UniqueStations = stations.Count,
                SpotCount = rows.Count,
                TypicalSnr = Median(snrs),
                TypicalMiles = Median(miles.Select(m => (int)Math.Round(m)).ToList()),
                MaxMiles = miles.Count == 0 ? null : (int)Math.Round(miles[^1]),
                Trend = later > earlier * 1.15 ? "rising" : later < earlier * 0.85 ? "falling" : "steady",
                DxFeedCount = dx.Count(s => s.Spot.Band.Equals(band, StringComparison.OrdinalIgnoreCase)),
                NeededCountries = needed
            });
        }

        ranks = ranks
            .OrderByDescending(r => r.UniqueStations)
            .ThenByDescending(r => r.SpotCount)
            .ThenBy(r => Array.IndexOf(BandPlan.RankOrder, r.Band))
            .ToList();

        int top = ranks.FirstOrDefault()?.UniqueStations ?? 0;
        foreach (var rank in ranks)
        {
            rank.BarFraction = top <= 0 ? 0 : (double)rank.UniqueStations / top;
            rank.IsTop = ranks.Count > 0 && rank.UniqueStations == top && rank.UniqueStations > 0 && rank == ranks[0];
        }
        if (ranks.Count > 0 && ranks[0].UniqueStations > 0)
            ranks[0].IsTop = true;
        return ranks;
    }

    public static IReadOnlyList<EnrichedSpot> Detail(
        IEnumerable<EnrichedSpot> spots,
        AppSettings settings,
        string band,
        DateTime utcNow,
        LogMatcher? log = null)
    {
        DateTime cutoff = utcNow.AddMinutes(-Math.Max(1, settings.WindowMinutes));
        return spots.Where(s =>
                s.Spot.Utc >= cutoff &&
                s.Spot.Band.Equals(band, StringComparison.OrdinalIgnoreCase) &&
                ModeOk(s.Spot.Mode, settings.ModeFilter) &&
                (s.Spot.Source == SpotSourceKind.PskReporter
                    ? ContinentOk(s, settings) && PerspectiveOk(s, settings) && NeededOk(s, settings, log)
                    : DxScopeOk(s, settings)))
            .OrderByDescending(s => s.Spot.Utc)
            .ToList();
    }

    static string StationKey(EnrichedSpot s) =>
        s.Spot.Source == SpotSourceKind.PskReporter ? s.Spot.SenderCall : s.Spot.SenderCall;

    static bool ModeOk(string mode, string filter) =>
        string.IsNullOrWhiteSpace(filter) || filter.Equals("All", StringComparison.OrdinalIgnoreCase) ||
        mode.Equals(filter, StringComparison.OrdinalIgnoreCase);

    static bool ContinentOk(EnrichedSpot s, AppSettings settings) =>
        settings.BlockedContinents.Count == 0 ||
        !ContinentMap.IsBlocked(settings.BlockedContinents, s.Country);

    static bool PerspectiveOk(EnrichedSpot s, AppSettings settings) => settings.Perspective switch
    {
        AreaPerspective.SentFromArea => s.SenderNearby,
        AreaPerspective.Both => s.SenderNearby || s.ReceiverNearby,
        _ => s.ReceiverNearby
    };

    static bool DxScopeOk(EnrichedSpot s, AppSettings settings) => settings.DxFeedScope switch
    {
        DxFeedScope.SameCountry => s.SpotterNearby || s.SameCountry,
        DxFeedScope.SameContinent => s.SpotterNearby || s.SameContinent,
        _ => s.SpotterNearby
    };

    static bool NeededOk(EnrichedSpot s, AppSettings settings, LogMatcher? log) =>
        !settings.NeededOnly || log?.HasLog != true || s.Needed;

    static int? Median(List<int> values)
    {
        if (values.Count == 0) return null;
        return values[values.Count / 2];
    }
}
