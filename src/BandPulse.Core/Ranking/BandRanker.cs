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
        LogMatcher? log = null,
        DateTime? liveCoverageStartUtc = null)
    {
        DateTime cutoff = utcNow.AddMinutes(-Math.Max(1, settings.WindowMinutes));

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
                Trend = BandTrend.Describe(spots, settings, band, utcNow, liveCoverageStartUtc, log),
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
            .ThenBy(s => s.DisplayCall, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Caps the table without pinning DX rows to the top. In the All view, if the
    /// newest rows would hide every DX spot, the newest DX spots keep a reserved
    /// place and the visible rows stay in time order.
    /// </summary>
    public static IReadOnlyList<EnrichedSpot> CapDetail(IReadOnlyList<EnrichedSpot> newestFirst, int cap, bool reserveDx)
    {
        if (cap < 1 || newestFirst.Count <= cap)
            return newestFirst;

        var newest = newestFirst.Take(cap).ToList();
        if (!reserveDx || newest.Any(s => s.Spot.Source == SpotSourceKind.DxFeed))
            return newest;

        var dx = newestFirst.Where(s => s.Spot.Source == SpotSourceKind.DxFeed).Take(Math.Min(25, cap / 4)).ToList();
        if (dx.Count == 0)
            return newest;

        var kept = newest
            .Where(s => s.Spot.Source != SpotSourceKind.DxFeed)
            .Take(cap - dx.Count)
            .Concat(dx)
            .OrderByDescending(s => s.Spot.Utc)
            .ThenBy(s => s.DisplayCall, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return kept;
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

    internal static bool TrendSpotOk(EnrichedSpot s, AppSettings settings, LogMatcher? log) =>
        s.Spot.Source == SpotSourceKind.PskReporter &&
        s.Spot.Arrival == SpotArrival.Mqtt &&
        ModeOk(s.Spot.Mode, settings.ModeFilter) &&
        ContinentOk(s, settings) &&
        PerspectiveOk(s, settings) &&
        NeededOk(s, settings, log);
}

/// <summary>
/// Band trend from live MQTT coverage only. HTTP bootstrap, cache, and DX feeds
/// are left out because their coverage is not the same as the live subscription.
/// </summary>
public static class BandTrend
{
    public const double CollectMinutes = 10;
    public const double DeadBand = 0.20;
    public const int MinAbsoluteChange = 3;

    public static string Describe(
        IEnumerable<EnrichedSpot> spots,
        AppSettings settings,
        string band,
        DateTime utcNow,
        DateTime? liveCoverageStartUtc,
        LogMatcher? log = null)
    {
        if (liveCoverageStartUtc is not DateTime liveStart)
            return "collecting";

        double covered = (utcNow - liveStart).TotalMinutes;
        if (covered < CollectMinutes)
            return "collecting";

        double span = Math.Min(Math.Max(1, settings.WindowMinutes), covered);
        double half = span / 2.0;
        DateTime earlierStart = utcNow.AddMinutes(-span);
        DateTime mid = utcNow.AddMinutes(-half);

        var live = spots.Where(s =>
            s.Spot.Band.Equals(band, StringComparison.OrdinalIgnoreCase) &&
            s.Spot.Utc >= earlierStart &&
            s.Spot.Utc >= liveStart &&
            BandRanker.TrendSpotOk(s, settings, log)).ToList();

        int earlier = live.Where(s => s.Spot.Utc < mid)
            .Select(s => s.Spot.SenderCall)
            .Where(c => c.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        int later = live.Where(s => s.Spot.Utc >= mid)
            .Select(s => s.Spot.SenderCall)
            .Where(c => c.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        int delta = later - earlier;
        if (Math.Abs(delta) < MinAbsoluteChange)
            return "steady";
        if (earlier == 0)
            return later >= MinAbsoluteChange ? "rising" : "steady";
        if (later > earlier * (1.0 + DeadBand))
            return "rising";
        if (later < earlier * (1.0 - DeadBand))
            return "falling";
        return "steady";
    }
}
