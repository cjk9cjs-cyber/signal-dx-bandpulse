using System.Net;
using BandPulse.Models;

namespace BandPulse.Sources;

/// <summary>
/// A local CW Skimmer is optional. When nothing is listening, the status
/// stays quiet and BandPulse checks again on a slow interval.
/// </summary>
public static class DxFeedLocal
{
    public const string Waiting = "waiting for CW Skimmer";
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(60);

    public static bool IsLocal(DxFeedServer server)
    {
        if (server is null) return false;
        if (!string.IsNullOrWhiteSpace(server.Name) &&
            server.Name.Contains("skimmer", StringComparison.OrdinalIgnoreCase))
            return true;
        string host = (server.Host ?? "").Trim();
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }
}