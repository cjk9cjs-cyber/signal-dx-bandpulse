namespace BandPulse.Geo;

public static class Maidenhead
{
    const double EarthRadiusMiles = 3958.7613;

    public static bool IsValid(string? grid)
    {
        if (string.IsNullOrWhiteSpace(grid)) return false;
        string g = grid.Trim().ToUpperInvariant();
        if (g.Length is not (4 or 6 or 8)) return false;
        if (g[0] is < 'A' or > 'R' || g[1] is < 'A' or > 'R') return false;
        if (!char.IsDigit(g[2]) || !char.IsDigit(g[3])) return false;
        if (g.Length >= 6 && (g[4] is < 'A' or > 'X' || g[5] is < 'A' or > 'X')) return false;
        if (g.Length == 8 && (!char.IsDigit(g[6]) || !char.IsDigit(g[7]))) return false;
        return true;
    }

    public static string? Square4(string? grid)
    {
        if (!IsValid(grid)) return null;
        return grid!.Trim().ToUpperInvariant()[..4];
    }

    public static bool TryGetLatLon(string? grid, out double latDeg, out double lonDeg)
    {
        latDeg = 0;
        lonDeg = 0;
        if (!IsValid(grid)) return false;

        string g = grid!.Trim().ToUpperInvariant();

        lonDeg = (g[0] - 'A') * 20.0 - 180.0;
        latDeg = (g[1] - 'A') * 10.0 - 90.0;
        lonDeg += (g[2] - '0') * 2.0;
        latDeg += (g[3] - '0') * 1.0;

        if (g.Length >= 6)
        {
            lonDeg += (g[4] - 'A') * (2.0 / 24.0);
            latDeg += (g[5] - 'A') * (1.0 / 24.0);
            lonDeg += 2.0 / 24.0 / 2.0;
            latDeg += 1.0 / 24.0 / 2.0;
        }
        else
        {
            lonDeg += 1.0;
            latDeg += 0.5;
        }

        if (g.Length == 8)
        {
            lonDeg -= 2.0 / 24.0 / 2.0;
            latDeg -= 1.0 / 24.0 / 2.0;
            lonDeg += (g[6] - '0') * (2.0 / 240.0);
            latDeg += (g[7] - '0') * (1.0 / 240.0);
            lonDeg += 2.0 / 240.0 / 2.0;
            latDeg += 1.0 / 240.0 / 2.0;
        }

        return latDeg is >= -90 and <= 90 && lonDeg is >= -180 and <= 180;
    }

    public static double? DistanceMiles(string? fromGrid, string? toGrid)
    {
        if (!TryGetLatLon(fromGrid, out double lat1, out double lon1)) return null;
        if (!TryGetLatLon(toGrid, out double lat2, out double lon2)) return null;
        return GreatCircleMiles(lat1, lon1, lat2, lon2);
    }

    public static double? BearingDegrees(string? fromGrid, string? toGrid)
    {
        if (!TryGetLatLon(fromGrid, out double lat1, out double lon1)) return null;
        if (!TryGetLatLon(toGrid, out double lat2, out double lon2)) return null;
        return BearingDegrees(lat1, lon1, lat2, lon2);
    }

    public static double GreatCircleMiles(double lat1Deg, double lon1Deg, double lat2Deg, double lon2Deg)
    {
        double lat1 = DegToRad(lat1Deg);
        double lat2 = DegToRad(lat2Deg);
        double dLat = DegToRad(lat2Deg - lat1Deg);
        double dLon = DegToRad(lon2Deg - lon1Deg);

        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(lat1) * Math.Cos(lat2) *
                   Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return EarthRadiusMiles * c;
    }

    public static double BearingDegrees(double lat1Deg, double lon1Deg, double lat2Deg, double lon2Deg)
    {
        double lat1 = DegToRad(lat1Deg);
        double lat2 = DegToRad(lat2Deg);
        double dLon = DegToRad(lon2Deg - lon1Deg);
        double y = Math.Sin(dLon) * Math.Cos(lat2);
        double x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
        double bearing = Math.Atan2(y, x) * 180.0 / Math.PI;
        return (bearing + 360.0) % 360.0;
    }

    public static string CompassPoint(double bearingDeg)
    {
        string[] points = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        int i = (int)Math.Round(bearingDeg / 45.0) % 8;
        return points[i];
    }

    /// <summary>
    /// 4-character Maidenhead squares whose area can fall inside the radius.
    /// A square is kept when its center is within radius plus the square's half-diagonal.
    /// </summary>
    public static IReadOnlyList<string> SquaresCovering(string? homeGrid, double radiusMiles)
    {
        if (!TryGetLatLon(homeGrid, out double homeLat, out double homeLon))
            return [];

        radiusMiles = Math.Max(1, radiusMiles);
        var squares = new List<string>();
        for (int lonField = 0; lonField < 18; lonField++)
        for (int latField = 0; latField < 18; latField++)
        for (int lonSquare = 0; lonSquare < 10; lonSquare++)
        for (int latSquare = 0; latSquare < 10; latSquare++)
        {
            string square = $"{(char)('A' + lonField)}{(char)('A' + latField)}{lonSquare}{latSquare}";
            if (!TryGetLatLon(square, out double lat, out double lon)) continue;
            double dist = GreatCircleMiles(homeLat, homeLon, lat, lon);
            if (dist <= radiusMiles + HalfDiagonalMiles(lat))
                squares.Add(square);
        }

        squares.Sort(StringComparer.Ordinal);
        return squares;
    }

    static double HalfDiagonalMiles(double latDeg)
    {
        double latMiles = 0.5 * 69.0;
        double lonMiles = 1.0 * 69.0 * Math.Max(0.15, Math.Cos(DegToRad(latDeg)));
        return Math.Sqrt(latMiles * latMiles + lonMiles * lonMiles);
    }

    static double DegToRad(double deg) => deg * Math.PI / 180.0;
}
