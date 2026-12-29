using BandPulse.Models;

namespace BandPulse.Sources;

public interface ISpotSource : IAsyncDisposable
{
    string Id { get; }
    string Name { get; }
    event Action<Spot>? SpotReceived;
    event Action<SourceStatus>? StatusChanged;
    Task StartAsync(AppSettings settings, CancellationToken cancellationToken);
    Task StopAsync();
}

public interface ISolarSource
{
    string Id { get; }
    string Name { get; }
    event Action<SolarSnapshot>? Updated;
    event Action<SourceStatus>? StatusChanged;
    Task StartAsync(AppSettings settings, CancellationToken cancellationToken);
    Task StopAsync();
}
