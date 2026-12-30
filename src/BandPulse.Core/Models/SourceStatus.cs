namespace BandPulse.Models;

public enum SourceState
{
    Off,
    Connecting,
    Live,
    CatchingUp,
    Reconnecting,
    Offline,
    Error
}

public sealed class SourceStatus
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public SourceState State { get; set; } = SourceState.Off;
    public string Detail { get; set; } = "";
    public int SpotCount { get; set; }
}
