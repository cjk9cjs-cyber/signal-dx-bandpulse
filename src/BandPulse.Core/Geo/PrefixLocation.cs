namespace BandPulse.Geo;

/// <summary>
/// Approximate station location from a callsign prefix when no grid is known.
/// Marked approximate by callers.
/// </summary>
public static class PrefixLocation
{
    static readonly Dictionary<string, (double Lat, double Lon)> Centroids = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USA"] = (39.8, -98.6),
        ["Alaska"] = (64.2, -152.5),
        ["Hawaii"] = (20.8, -156.3),
        ["Canada"] = (56.1, -106.3),
        ["Mexico"] = (23.6, -102.5),
        ["England"] = (52.4, -1.5),
        ["Scotland"] = (56.8, -4.2),
        ["Wales"] = (52.3, -3.7),
        ["Germany"] = (51.2, 10.4),
        ["France"] = (46.6, 2.4),
        ["Spain"] = (40.2, -3.7),
        ["Italy"] = (42.8, 12.6),
        ["Japan"] = (36.2, 138.3),
        ["Australia"] = (-25.3, 133.8),
        ["Brazil"] = (-14.2, -51.9),
        ["Argentina"] = (-38.4, -63.6),
        ["Russia"] = (61.5, 105.3),
        ["Asiatic Russia"] = (62.0, 100.0),
        ["China"] = (35.9, 104.2),
        ["South Africa"] = (-30.6, 22.9),
        ["India"] = (22.0, 79.0),
        ["New Zealand"] = (-41.0, 174.0),
        ["Netherlands"] = (52.1, 5.3),
        ["Belgium"] = (50.5, 4.5),
        ["Poland"] = (52.1, 19.4),
        ["Sweden"] = (62.0, 15.0),
        ["Norway"] = (64.0, 12.0),
        ["Finland"] = (64.0, 26.0),
        ["Ukraine"] = (49.0, 32.0),
        ["Puerto Rico"] = (18.2, -66.5)
    };

    // Coarse US call-area centers. Used only when a spotter has no grid.
    static readonly (double Lat, double Lon)[] UsCallAreas =
    [
        (41.6, -93.6),  // 0
        (42.4, -71.8),  // 1
        (40.8, -74.2),  // 2
        (39.9, -76.6),  // 3
        (33.7, -84.4),  // 4
        (32.8, -96.8),  // 5
        (36.8, -119.8), // 6
        (44.0, -114.0), // 7
        (40.4, -82.9),  // 8
        (41.9, -88.2)   // 9
    ];

    public static bool TryGetLatLon(string? callsign, out double lat, out double lon, out string? country)
    {
        lat = 0;
        lon = 0;
        country = CallsignCountry.FromCall(callsign);
        if (country is null) return false;
        if (country is "USA" && TryUsCallArea(callsign, out lat, out lon))
            return true;
        if (!Centroids.TryGetValue(country, out var pt))
        {
            // Fall back to a coarse continent center so distance filters still have something to work with.
            string? continent = ContinentMap.FromCountry(country);
            pt = continent switch
            {
                "NA" => (45, -100),
                "SA" => (-15, -60),
                "EU" => (50, 10),
                "AF" => (5, 20),
                "AS" => (35, 100),
                "OC" => (-25, 140),
                _ => (0, 0)
            };
            if (pt is (0, 0) && continent is null) return false;
        }
        lat = pt.Lat;
        lon = pt.Lon;
        return true;
    }

    public static bool TryUsCallArea(string? callsign, out double lat, out double lon)
    {
        lat = 0;
        lon = 0;
        string call = Callsign.Normalize(callsign);
        if (call.Length == 0) return false;
        int digit = -1;
        foreach (char c in call)
        {
            if (c is >= '0' and <= '9')
            {
                digit = c - '0';
                break;
            }
        }
        if (digit is < 0 or > 9) return false;
        (lat, lon) = UsCallAreas[digit];
        return true;
    }
}
