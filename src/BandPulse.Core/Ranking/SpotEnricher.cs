using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Services;

namespace BandPulse.Ranking;

public static class SpotEnricher
{
    public static EnrichedSpot Enrich(Spot spot, AppSettings settings, WantedStore wanted)
    {
        bool dx = spot.Source == SpotSourceKind.DxFeed;
        string displayCall = dx ? spot.SenderCall : DisplayCall(spot, settings);
        string displayGrid = dx ? LocateSpotter(spot) : DisplayGrid(spot, settings);
        bool approximate = dx ? spot.ReceiverApproximate || string.IsNullOrWhiteSpace(CallGridDatabase.Lookup(spot.ReceiverCall))
            : false;

        if (dx)
        {
            // For DX feeds the useful location is the spotter.
            displayGrid = LocateSpotter(spot);
            approximate = spot.ReceiverApproximate;
        }

        var (country, state) = StationLocation.FromCallAndGrid(displayCall, displayGrid);
        country ??= "";
        double? miles = GridDistanceCache.DistanceMiles(settings.MyGrid, displayGrid);
        if (miles is null && approximate && PrefixLocation.TryGetLatLon(dx ? spot.ReceiverCall : displayCall, out double lat, out double lon, out _)
            && Maidenhead.TryGetLatLon(settings.MyGrid, out double hLat, out double hLon))
        {
            miles = Maidenhead.GreatCircleMiles(hLat, hLon, lat, lon);
        }

        double? bearing = GridDistanceCache.BearingDegrees(settings.MyGrid, displayGrid);
        if (bearing is null && approximate && PrefixLocation.TryGetLatLon(dx ? spot.ReceiverCall : displayCall, out double blat, out double blon, out _)
            && Maidenhead.TryGetLatLon(settings.MyGrid, out double bhLat, out double bhLon))
        {
            bearing = Maidenhead.BearingDegrees(bhLat, bhLon, blat, blon);
        }

        double? rxMiles = DistanceOrApprox(settings.MyGrid, spot.ReceiverGrid, spot.ReceiverCall, spot.ReceiverApproximate);
        double? txMiles = DistanceOrApprox(settings.MyGrid, spot.SenderGrid, spot.SenderCall, spot.SenderApproximate);
        bool rxApprox = string.IsNullOrWhiteSpace(spot.ReceiverGrid) && CallGridDatabase.Lookup(spot.ReceiverCall) is null;
        bool txApprox = string.IsNullOrWhiteSpace(spot.SenderGrid) && CallGridDatabase.Lookup(spot.SenderCall) is null;
        bool rxNear = Nearby(rxMiles, settings.RadiusMiles, rxApprox || spot.ReceiverApproximate);
        bool txNear = Nearby(txMiles, settings.RadiusMiles, txApprox || spot.SenderApproximate);

        string? homeCountry = StationLocation.FromCallAndGrid(settings.MyCall, settings.MyGrid).Country;
        if (homeCountry is null && UsState.FromGrid(settings.MyGrid) is not null)
            homeCountry = "USA";
        homeCountry ??= CallsignCountry.FromCall(settings.MyCall);
        if (string.IsNullOrWhiteSpace(settings.MyCall) && UsState.FromGrid(settings.MyGrid) is not null)
            homeCountry = "USA";

        string spotterCountry = StationLocation.FromCallAndGrid(spot.ReceiverCall, spot.ReceiverGrid).Country
                                ?? CallsignCountry.FromCall(spot.ReceiverCall) ?? "";
        string? homeCont = ContinentMap.FromCountry(homeCountry) ?? ContinentMap.FromCall(settings.MyCall);
        string? spotCont = ContinentMap.FromCountry(spotterCountry);

        return new EnrichedSpot
        {
            Spot = spot,
            DisplayCall = displayCall,
            DisplayGrid = displayGrid,
            Country = country,
            State = state,
            Continent = ContinentMap.FromCountry(country),
            FlagKey = CountryFlag.ToFlagImageKey(country, state),
            DistanceMiles = miles,
            BearingDegrees = bearing,
            Approximate = approximate || (dx && string.IsNullOrWhiteSpace(spot.ReceiverGrid) && CallGridDatabase.Lookup(spot.ReceiverCall) is null),
            IsWanted = wanted.Match(spot.SenderCall, StationLocation.FromCallAndGrid(spot.SenderCall, spot.SenderGrid).State,
                StationLocation.FromCallAndGrid(spot.SenderCall, spot.SenderGrid).Country) is not null,
            ReceiverNearby = rxNear,
            SenderNearby = txNear,
            SpotterNearby = rxNear,
            SameCountry = !string.IsNullOrWhiteSpace(homeCountry) &&
                          string.Equals(homeCountry, spotterCountry, StringComparison.OrdinalIgnoreCase),
            SameContinent = homeCont is not null && spotCont is not null &&
                            homeCont.Equals(spotCont, StringComparison.OrdinalIgnoreCase)
        };
    }

    static string DisplayCall(Spot spot, AppSettings settings) =>
        settings.Perspective == AreaPerspective.SentFromArea ? spot.ReceiverCall : spot.SenderCall;

    static string DisplayGrid(Spot spot, AppSettings settings) =>
        settings.Perspective == AreaPerspective.SentFromArea ? spot.ReceiverGrid : spot.SenderGrid;

    static string LocateSpotter(Spot spot)
    {
        if (!string.IsNullOrWhiteSpace(spot.ReceiverGrid)) return spot.ReceiverGrid;
        string? grid = CallGridDatabase.Lookup(spot.ReceiverCall);
        if (!string.IsNullOrWhiteSpace(grid))
        {
            spot.ReceiverGrid = grid;
            spot.ReceiverApproximate = false;
            return grid;
        }
        spot.ReceiverApproximate = true;
        return "";
    }

    /// <summary>
    /// Approximate prefix locations cover a whole call area or country, so a tight
    /// radius would hide every spotter whose grid is unknown. Widen that test.
    /// </summary>
    public static int NearbyLimitMiles(int radiusMiles, bool approximate) =>
        approximate ? Math.Max(radiusMiles, 1500) : radiusMiles;

    static bool Nearby(double? miles, int radiusMiles, bool approximate) =>
        miles is double m && m <= NearbyLimitMiles(radiusMiles, approximate);

    static double? DistanceOrApprox(string home, string grid, string call, bool approximate)
    {
        var miles = GridDistanceCache.DistanceMiles(home, grid);
        if (miles is not null) return miles;
        string? stored = CallGridDatabase.Lookup(call);
        miles = GridDistanceCache.DistanceMiles(home, stored);
        if (miles is not null) return miles;
        if (PrefixLocation.TryGetLatLon(call, out double lat, out double lon, out _)
            && Maidenhead.TryGetLatLon(home, out double hLat, out double hLon))
            return Maidenhead.GreatCircleMiles(hLat, hLon, lat, lon);
        return approximate ? null : miles;
    }
}
