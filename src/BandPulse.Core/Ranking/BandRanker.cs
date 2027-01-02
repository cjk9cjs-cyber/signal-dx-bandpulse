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
    /// Keeps the newest DX spot for each feed, station, and band.
    /// </summary>
    public static IReadOnlyList<EnrichedSpot> CollapseDuplicateDxStations(IReadOnlyList<EnrichedSpot> spots)
    {
        var kept = new List<EnrichedSpot>(spots.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spot in spots.OrderByDescending(s => s.Spot.Utc).ThenBy(s => s.DisplayCall, StringComparer.OrdinalIgnoreCase))
        {
            if (spot.Spot.Source == SpotSourceKind.DxFeed)
            {
                string key = $"{FeedKey(spot)}|{spot.Spot.SenderCall}|{spot.Spot.Band}";
                if (!seen.Add(key)) continue;
            }
            kept.Add(spot);
        }
        return kept;
    }

    /// <summary>
    /// Caps the table. A single-source filter stays newest first. The All view
    /// gives each active feed a fair share, hands unused rows to the others,
    /// and mixes the feeds so the top of the table is a blend.
    /// </summary>
    public static IReadOnlyList<EnrichedSpot> CapDetail(IReadOnlyList<EnrichedSpot> newestFirst, int cap, bool reserveDx)
    {
        if (cap < 1) return [];
        if (!reserveDx)
            return newestFirst.Count <= cap ? newestFirst : newestFirst.Take(cap).ToList();
        return BalanceFeeds(newestFirst, cap);
    }

    public static IReadOnlyList<EnrichedSpot> BalanceFeeds(IReadOnlyList<EnrichedSpot> newestFirst, int cap)
    {
        if (cap < 1 || newestFirst.Count == 0) return [];

        var groups = newestFirst
            .GroupBy(FeedKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(s => s.Spot.Utc).ThenBy(s => s.DisplayCall, StringComparer.OrdinalIgnoreCase).ToList())
            .OrderByDescending(g => g[0].Spot.Utc)
            .ThenBy(g => FeedKey(g[0]), StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count == 1)
            return groups[0].Take(cap).ToList();

        int[] quota = FairShares(groups.Select(g => g.Count).ToList(), cap);
        var selected = new List<EnrichedSpot>[groups.Count];
        for (int i = 0; i < groups.Count; i++)
            selected[i] = groups[i].Take(quota[i]).ToList();

        var mixed = new List<EnrichedSpot>(Math.Min(cap, newestFirst.Count));
        var index = new int[selected.Length];
        while (mixed.Count < cap)
        {
            bool any = false;
            for (int i = 0; i < selected.Length && mixed.Count < cap; i++)
            {
                if (index[i] >= selected[i].Count) continue;
                mixed.Add(selected[i][index[i]++]);
                any = true;
            }
            if (!any) break;
        }
        return mixed;
    }

    static int[] FairShares(IReadOnlyList<int> available, int cap)
    {
        int n = available.Count;
        var quota = new int[n];
        int share = cap / n;
        int remaining = cap;
        for (int i = 0; i < n; i++)
        {
            quota[i] = Math.Min(available[i], share);
            remaining -= quota[i];
        }

        while (remaining > 0)
        {
            bool any = false;
            for (int i = 0; i < n && remaining > 0; i++)
            {
                if (quota[i] >= available[i]) continue;
                quota[i]++;
                remaining--;
                any = true;
            }
            if (!any) break;
        }
        return quota;
    }

    static string FeedKey(EnrichedSpot spot) =>
        string.IsNullOrWhiteSpace(spot.Spot.SourceName) ? spot.Spot.Source.ToString() : spot.Spot.SourceName;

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
        if (covered < CollectMinutesFor(settings.WindowMinutes))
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

    /// <summary>
    /// Longer windows wait for the usual 10 minutes of live coverage.
    /// A 5 or 10 minute window only waits until that shorter window is covered.
    /// </summary>
    public static double CollectMinutesFor(int windowMinutes) =>
        Math.Min(CollectMinutes, Math.Max(1, windowMinutes));
}
