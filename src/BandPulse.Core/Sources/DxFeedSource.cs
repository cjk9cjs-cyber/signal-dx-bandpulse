using System.Net.Sockets;
using System.Text;
using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Sources;

public sealed class DxFeedSource : ISpotSource
{
    readonly List<Task> _workers = [];
    CancellationTokenSource? _cts;
    int _spots;

    public string Id => "dx";
    public string Name => "DX Feeds";
    public event Action<Spot>? SpotReceived;
    public event Action<SourceStatus>? StatusChanged;

    public Task StartAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        _ = StopAsync();
        _spots = 0;
        string call = (settings.MyCall ?? "").Trim().ToUpperInvariant();
        var servers = settings.DxFeedServers?.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Host)).ToList() ?? [];
        if (!settings.DxFeedsEnabled || call.Length < 3 || servers.Count == 0)
        {
            string why = !settings.DxFeedsEnabled ? "Off" : call.Length < 3 ? "Set a callsign to log in" : "No servers enabled";
            StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Off, Detail = why });
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        foreach (var server in servers)
            _workers.Add(Task.Run(() => RunServerAsync(server, call, _cts.Token)));
        StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Connecting, Detail = $"{servers.Count} server(s)" });
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { await Task.WhenAll(_workers).ConfigureAwait(false); } catch { /* ignore */ }
        _workers.Clear();
    }

    async Task RunServerAsync(DxFeedServer server, string call, CancellationToken ct)
    {
        int delayMs = 3000;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(server, call, ct).ConfigureAwait(false);
                delayMs = 3000;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                StatusChanged?.Invoke(new SourceStatus
                {
                    Id = Id, Name = Name, State = SourceState.Reconnecting,
                    Detail = $"{server.Name}: {ex.Message}", SpotCount = _spots
                });
                try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch { break; }
                delayMs = Math.Min(delayMs * 2, 120_000);
            }
        }
    }

    async Task ListenAsync(DxFeedServer server, string call, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(server.Host, server.Port, ct).ConfigureAwait(false);
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        await using var writer = new StreamWriter(stream, Encoding.ASCII, 1024, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };

        bool loggedIn = false;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!ct.IsCancellationRequested)
        {
            string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) throw new IOException("DX feed closed");

            if (!loggedIn)
            {
                if (LooksLikeLoginPrompt(line) || DateTime.UtcNow > deadline)
                {
                    await writer.WriteLineAsync(call).ConfigureAwait(false);
                    loggedIn = true;
                    StatusChanged?.Invoke(new SourceStatus
                    {
                        Id = Id, Name = Name, State = SourceState.Live,
                        Detail = $"{server.Name} logged in", SpotCount = _spots
                    });
                }
                continue;
            }

            var spot = DxClusterParser.TryParse(line, DateTime.UtcNow, server.Name);
            if (spot is null) continue;
            string? grid = CallGridDatabase.Lookup(spot.ReceiverCall);
            if (!string.IsNullOrWhiteSpace(grid))
            {
                spot.ReceiverGrid = grid;
                spot.ReceiverApproximate = false;
            }
            else
            {
                spot.ReceiverApproximate = true;
            }
            Interlocked.Increment(ref _spots);
            SpotReceived?.Invoke(spot);
        }
    }

    static bool LooksLikeLoginPrompt(string line)
    {
        string t = line.ToLowerInvariant();
        return t.Contains("login") || t.Contains("call") || t.Contains("callsign") || t.EndsWith(":") || t.Contains("please enter");
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
