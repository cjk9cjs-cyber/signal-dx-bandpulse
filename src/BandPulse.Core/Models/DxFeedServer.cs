namespace BandPulse.Models;

public sealed class DxFeedServer
{
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 7300;
    public bool Enabled { get; set; }

    public string Display => $"{Name}  {Host}:{Port}";

    public static List<DxFeedServer> Defaults() =>
    [
        new() { Name = "Reverse Beacon Network", Host = "telnet.reversebeacon.net", Port = 7000, Enabled = false },
        new() { Name = "NC7J DX Cluster", Host = "dxc.nc7j.com", Port = 7373, Enabled = false },
        new() { Name = "Local CW Skimmer", Host = "127.0.0.1", Port = 7300, Enabled = false }
    ];
}
