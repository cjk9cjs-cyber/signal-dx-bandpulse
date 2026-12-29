using System.Globalization;
using System.Text.RegularExpressions;
using BandPulse.Band;
using BandPulse.Models;

namespace BandPulse.Sources;

public static class DxClusterParser
{
    static readonly Regex Line = new(
        @"^DX\s+de\s+(?<spotter>[A-Z0-9/\-#]+):\s+(?<freq>\d+(?:\.\d+)?)\s+(?<dx>[A-Z0-9/]+)\s+(?<rest>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Regex Db = new(@"\b(?<db>-?\d+)\s*dB\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Time = new(@"\b(?<hhmm>\d{4})Z\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex ModeToken = new(@"\b(?<mode>CW|RTTY|FT8|FT4|SSB|USB|LSB|PSK31|PSK|JS8|WSPR|FM|AM)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Spot? TryParse(string? line, DateTime utcNow, string sourceName = "DX Feeds")
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        string text = line.Trim();
        var match = Line.Match(text);
        if (!match.Success) return null;

        string spotter = NormalizeSpotter(match.Groups["spotter"].Value);
        string dx = match.Groups["dx"].Value.Trim().ToUpperInvariant();
        if (spotter.Length == 0 || dx.Length == 0) return null;
        if (IsBeacon(dx, match.Groups["rest"].Value)) return null;

        if (!double.TryParse(match.Groups["freq"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double khz))
            return null;

        string rest = match.Groups["rest"].Value;
        int? snr = null;
        var db = Db.Match(rest);
        if (db.Success && int.TryParse(db.Groups["db"].Value, out int dbVal))
            snr = dbVal;

        string mode = InferMode(rest, khz);
        DateTime utc = ParseTime(rest, utcNow);
        long hz = (long)Math.Round(khz * 1000.0);

        return new Spot
        {
            Id = $"dx:{sourceName}:{spotter}:{dx}:{hz}:{utc:yyyyMMddHHmm}",
            Source = SpotSourceKind.DxFeed,
            SourceName = sourceName,
            Utc = utc,
            Band = BandPlan.BandFromKhz(khz),
            Mode = mode,
            FrequencyHz = hz,
            SnrDb = snr,
            SenderCall = dx,
            ReceiverCall = spotter,
            Comment = rest.Trim(),
            Arrival = SpotArrival.DxFeed
        };
    }

    public static string NormalizeSpotter(string spotter)
    {
        string s = spotter.Trim().ToUpperInvariant();
        if (s.EndsWith("-#", StringComparison.Ordinal))
            s = s[..^2];
        else if (s.EndsWith('#'))
            s = s.TrimEnd('#');
        return s.TrimEnd('-');
    }

    public static bool IsBeacon(string dxCall, string comment)
    {
        string c = comment.ToUpperInvariant();
        if (c.Contains("BEACON") || c.Contains("BCN")) return true;
        string call = dxCall.ToUpperInvariant();
        return call.Contains("/B") || call.EndsWith("B") && call.Contains("NCDXF");
    }

    public static string InferMode(string comment, double freqKhz)
    {
        var mode = ModeToken.Match(comment ?? "");
        if (mode.Success) return BandPlan.NormalizeMode(mode.Groups["mode"].Value);

        // Common watering holes when the cluster comment has no mode.
        double mhz = freqKhz / 1000.0;
        if (IsNear(mhz, 1.840, 3.573, 5.357, 7.074, 10.136, 14.074, 18.100, 21.074, 24.915, 28.074, 50.313))
            return "FT8";
        if (IsNear(mhz, 3.575, 7.0475, 10.140, 14.080, 18.104, 21.140, 24.919, 28.180, 50.318))
            return "FT4";
        if (mhz is >= 1.8 and < 1.84 or >= 3.5 and < 3.6 or >= 7.0 and < 7.04 or >= 14.0 and < 14.07
            or >= 21.0 and < 21.07 or >= 28.0 and < 28.07)
            return "CW";
        return "UNK";
    }

    static bool IsNear(double mhz, params double[] dials) =>
        dials.Any(d => Math.Abs(mhz - d) < 0.004);

    static DateTime ParseTime(string rest, DateTime utcNow)
    {
        var m = Time.Match(rest ?? "");
        if (!m.Success) return utcNow;
        if (!int.TryParse(m.Groups["hhmm"].Value[..2], out int hh)) return utcNow;
        if (!int.TryParse(m.Groups["hhmm"].Value[2..], out int mm)) return utcNow;
        var stamp = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, hh, mm, 0, DateTimeKind.Utc);
        if (stamp > utcNow.AddMinutes(5)) stamp = stamp.AddDays(-1);
        return stamp;
    }
}
