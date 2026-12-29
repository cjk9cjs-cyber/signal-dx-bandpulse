namespace BandPulse.Models;

public sealed class SolarSnapshot
{
    public double? KIndex { get; set; }
    public double? SolarFlux { get; set; }
    public DateTime? UpdatedUtc { get; set; }
    public string Status { get; set; } = "Solar data idle";
}
