namespace BandPulse.Band;

public sealed record BandInfo(string Name, double LowMhz, double HighMhz);

/// <summary>Amateur bands used to label spots and rank activity.</summary>
public static class BandPlan
{
    public static IReadOnlyList<BandInfo> Bands { get; } =
    [
        new("2190m", 0.135, 0.138),
        new("630m", 0.472, 0.479),
        new("160m", 1.8, 2.0),
        new("80m", 3.5, 4.0),
        new("60m", 5.0, 5.5),
        new("40m", 7.0, 7.3),
        new("30m", 10.1, 10.15),
        new("20m", 14.0, 14.35),
        new("17m", 18.068, 18.168),
        new("15m", 21.0, 21.45),
        new("12m", 24.89, 24.99),
        new("10m", 28.0, 29.7),
        new("6m", 50.0, 54.0),
        new("4m", 70.0, 71.0),
        new("2m", 144.0, 148.0),
        new("1.25m", 222.0, 225.0),
        new("70cm", 420.0, 450.0),
        new("33cm", 902.0, 928.0),
        new("23cm", 1240.0, 1300.0),
    ];

    public static readonly string[] RankOrder =
    [
        "160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m",
        "6m", "4m", "2m", "1.25m", "70cm", "33cm", "23cm", "630m", "2190m"
    ];

    public static string BandFromHz(long hz) => BandFromMhz(hz / 1_000_000.0);

    public static string BandFromKhz(double khz) => BandFromMhz(khz / 1000.0);

    public static string BandFromMhz(double mhz)
    {
        foreach (var band in Bands)
        {
            if (mhz >= band.LowMhz && mhz < band.HighMhz)
                return band.Name;
        }
        return mhz > 0 ? $"{mhz:0.###}" : "";
    }

    public static string NormalizeBand(string? band, long frequencyHz = 0)
    {
        if (!string.IsNullOrWhiteSpace(band))
        {
            string b = band.Trim().ToLowerInvariant();
            if (b.EndsWith("m", StringComparison.Ordinal) || b.EndsWith("cm", StringComparison.Ordinal))
                return b;
        }
        return frequencyHz > 0 ? BandFromHz(frequencyHz) : (band ?? "").Trim();
    }

    public static string NormalizeMode(string? mode)
    {
        string m = (mode ?? "").Trim().ToUpperInvariant();
        return m switch
        {
            "USB" or "LSB" or "SSB" => "SSB",
            "CW" or "CW-R" => "CW",
            "FT8" => "FT8",
            "FT4" => "FT4",
            "WSPR" or "WSPR-2" or "WSPR2" => "WSPR",
            "RTTY" => "RTTY",
            "PSK" or "PSK31" or "BPSK31" => "PSK",
            "JS8" or "JS8CALL" => "JS8",
            "" => "UNK",
            _ => m
        };
    }
}
