namespace BandPulse.Models;

public enum SpotSourceKind
{
    PskReporter = 0,
    DxFeed = 1
}

/// <summary>
/// How a spot entered this session. Trend uses only live MQTT spots from this run.
/// HTTP bootstrap, cache, and DX feeds have different coverage and are excluded.
/// </summary>
public enum SpotArrival
{
    Unknown = 0,
    Mqtt = 1,
    HttpBootstrap = 2,
    Cache = 3,
    DxFeed = 4
}

public sealed class Spot
{
    public string Id { get; set; } = "";
    public SpotSourceKind Source { get; set; }
    public string SourceName { get; set; } = "PSK Reporter";
    public DateTime Utc { get; set; }
    public string Band { get; set; } = "";
    public string Mode { get; set; } = "";
    public long FrequencyHz { get; set; }
    public int? SnrDb { get; set; }
    public string SenderCall { get; set; } = "";
    public string SenderGrid { get; set; } = "";
    public string ReceiverCall { get; set; } = "";
    public string ReceiverGrid { get; set; } = "";
    public int? SenderDxcc { get; set; }
    public int? ReceiverDxcc { get; set; }
    public bool SenderApproximate { get; set; }
    public bool ReceiverApproximate { get; set; }
    public string Comment { get; set; } = "";
    public SpotArrival Arrival { get; set; }
}

public sealed class EnrichedSpot
{
    public required Spot Spot { get; init; }
    public string DisplayCall { get; init; } = "";
    public string DisplayGrid { get; init; } = "";
    public string Country { get; init; } = "";
    public string? State { get; init; }
    public string? Continent { get; init; }
    public string? FlagKey { get; init; }
    public double? DistanceMiles { get; init; }
    public double? BearingDegrees { get; init; }
    public bool Approximate { get; init; }
    public bool IsWanted { get; init; }
    public bool ReceiverNearby { get; init; }
    public bool SenderNearby { get; init; }
    public bool SpotterNearby { get; init; }
    public bool SameCountry { get; init; }
    public bool SameContinent { get; init; }
    public int? Dxcc { get; init; }
    public string LogMark { get; init; } = "";
    public bool Needed { get; init; }
}
