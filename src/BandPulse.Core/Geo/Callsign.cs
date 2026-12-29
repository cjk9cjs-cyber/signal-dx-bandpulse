namespace BandPulse.Geo;

public static class Callsign
{
    public static string Normalize(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return "";
        string c = callsign.Trim().ToUpperInvariant();
        int slash = c.IndexOf('/');
        if (slash > 0)
        {
            string left = c[..slash];
            string right = c[(slash + 1)..];
            if (right is "P" or "M" or "QRP" or "A" or "B" or "MM" or "AM")
                return left;
        }
        return c;
    }
}
