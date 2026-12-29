namespace BandPulse.Models;

public sealed class SolarSnapshot
{
    public double? KIndex { get; set; }
    public double? SolarFlux { get; set; }
    public DateTime? KObservedUtc { get; set; }
    public DateTime? SfiObservedUtc { get; set; }
    public DateTime? UpdatedUtc { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
    public string Status { get; set; } = "Solar data idle";

    public bool HasReading => KIndex is not null || SolarFlux is not null;

    public SolarSnapshot Clone() => new()
    {
        KIndex = KIndex,
        SolarFlux = SolarFlux,
        KObservedUtc = KObservedUtc,
        SfiObservedUtc = SfiObservedUtc,
        UpdatedUtc = UpdatedUtc,
        LastCheckedUtc = LastCheckedUtc,
        Status = Status
    };
}
