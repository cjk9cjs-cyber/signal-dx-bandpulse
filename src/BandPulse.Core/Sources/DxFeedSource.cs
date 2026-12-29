using System.Net.Sockets;
using System.Text;
using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Sources;

public sealed class DxFeedSource : ISpotSource
{
    readonly List<Task> _workers = [];
    readonly Dictionary<string, int> _serverSpots = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _serverState = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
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
        lock (_gate)
        {
            _serverSpots.Clear();
            _serverState.Clear();
        }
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
        Report(SourceState.Connecting, $"{servers.Count} server(s)");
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
        int delayMs = 15_000;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(server, call, ct).ConfigureAwait(false);
                delayMs = 15_000;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (DxFeedLocal.IsLocal(server))
                {
                    SetServer(server.Name, DxFeedLocal.Waiting);
                    Report(OverallState(), Summary());
                    try { await Task.Delay(DxFeedLocal.RetryInterval, ct).ConfigureAwait(false); } catch { break; }
                    continue;
                }

                SetServer(server.Name, "reconnecting: " + ex.Message);
                Report(OverallState(), Summary());
                int waitMs = delayMs;
                var retry = System.Text.RegularExpressions.Regex.Match(ex.Message, @"retry in (\d+) seconds", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (retry.Success && int.TryParse(retry.Groups[1].Value, out int seconds))
                    waitMs = Math.Max(waitMs, Math.Min(seconds, 600) * 1000);
                try { await Task.Delay(waitMs, ct).ConfigureAwait(false); } catch { break; }
                delayMs = Math.Min(delayMs * 2, 300_000);
            }
        }
    }

    async Task ListenAsync(DxFeedServer server, string call, CancellationToken ct)
    {
        using var session = await DxFeedConnect.OpenAsync(server.Host, server.Port, ct).ConfigureAwait(false);
        var client = session.Client;
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        await using var writer = new StreamWriter(stream, Encoding.ASCII, 1024, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
        var prefetch = new Queue<char>(session.Prefetch.Select(b => (char)b));

        bool sentLogin = false;
        bool loggedIn = false;
        var startedUtc = DateTime.UtcNow;
        var deadline = startedUtc.AddSeconds(20);
        DateTime lastLineUtc = DateTime.UtcNow;
        DateTime lastKeepAliveUtc = DateTime.UtcNow;
        SetServer(server.Name, "connecting");
        Report(SourceState.Connecting, Summary());

        // Some feeds, including RBN, print the callsign prompt without a trailing newline.
        var prompt = new System.Text.StringBuilder();
        var one = new char[1];
        Task<int>? pendingChar = null;
        while (!loggedIn && !ct.IsCancellationRequested)
        {
            pendingChar ??= ReadCharAsync(reader, prefetch, one);
            var finishedPrompt = await Task.WhenAny(pendingChar, Task.Delay(500, ct)).ConfigureAwait(false);
            if (finishedPrompt == pendingChar)
            {
                int n = await pendingChar.ConfigureAwait(false);
                pendingChar = null;
                if (n == 0) throw new IOException("DX feed closed");
                prompt.Append(one[0]);
                string soFar = prompt.ToString();
                if (DxFeedLogin.IsRefused(soFar) || soFar.Contains("retry in", StringComparison.OrdinalIgnoreCase))
                    throw new IOException(soFar.Trim());
                bool lineDone = one[0] is '\n' or '\r';
                if (!sentLogin && (DxFeedLogin.LooksLikePrompt(soFar) || (lineDone && DateTime.UtcNow > deadline)))
                {
                    await writer.WriteLineAsync(call).ConfigureAwait(false);
                    sentLogin = true;
                    prompt.Clear();
                    SetServer(server.Name, "login sent");
                    Report(SourceState.Connecting, Summary());
                    continue;
                }
                if (sentLogin && lineDone)
                {
                    loggedIn = true;
                    if (DxFeedLogin.SupportsRecentSpots(server.Host, server.Name))
                        await writer.WriteLineAsync("sh/dx 50").ConfigureAwait(false);
                    SetServer(server.Name, "live");
                    Report(SourceState.Live, Summary());
                }
                else if (lineDone)
                {
                    prompt.Clear();
                }
            }
            else if (!sentLogin && DateTime.UtcNow - startedUtc > TimeSpan.FromSeconds(4))
            {
                await writer.WriteLineAsync(call).ConfigureAwait(false);
                sentLogin = true;
                SetServer(server.Name, "login sent");
                Report(SourceState.Connecting, Summary());
            }
            else if (sentLogin && DateTime.UtcNow - startedUtc > TimeSpan.FromSeconds(12))
            {
                loggedIn = true;
                if (DxFeedLogin.SupportsRecentSpots(server.Host, server.Name))
                    await writer.WriteLineAsync("sh/dx 50").ConfigureAwait(false);
                SetServer(server.Name, "live");
                Report(SourceState.Live, Summary());
            }
        }

        var lineBuf = new System.Text.StringBuilder();
        while (!ct.IsCancellationRequested)
        {
            pendingChar ??= ReadCharAsync(reader, prefetch, one);
            var finished = await Task.WhenAny(pendingChar, Task.Delay(TimeSpan.FromSeconds(45), ct)).ConfigureAwait(false);
            if (finished != pendingChar)
            {
                if (DateTime.UtcNow - lastLineUtc > TimeSpan.FromMinutes(4))
                    throw new IOException("DX feed idle");
                if (loggedIn && DateTime.UtcNow - lastKeepAliveUtc > TimeSpan.FromSeconds(90))
                {
                    lastKeepAliveUtc = DateTime.UtcNow;
                    if (DxFeedLogin.SupportsRecentSpots(server.Host, server.Name))
                        await writer.WriteLineAsync("sh/dx 15").ConfigureAwait(false);
                    else
                        await writer.WriteLineAsync("").ConfigureAwait(false);
                }
                continue;
            }

            int n = await pendingChar.ConfigureAwait(false);
            pendingChar = null;
            if (n == 0) throw new IOException("DX feed closed");
            if (one[0] is not ('\n' or '\r'))
            {
                lineBuf.Append(one[0]);
                continue;
            }
            if (lineBuf.Length == 0) continue;
            string line = lineBuf.ToString();
            lineBuf.Clear();
            lastLineUtc = DateTime.UtcNow;

            if (DxFeedLogin.IsRefused(line) || line.Contains("retry in", StringComparison.OrdinalIgnoreCase))
                throw new IOException(line.Trim());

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
            lock (_gate)
            {
                _serverSpots.TryGetValue(server.Name, out int count);
                _serverSpots[server.Name] = count + 1;
            }
            SpotReceived?.Invoke(spot);
            if (_spots == 1 || _spots % 25 == 0)
                Report(SourceState.Live, Summary());
        }
    }

    static Task<int> ReadCharAsync(StreamReader reader, Queue<char> prefetch, char[] one)
    {
        if (prefetch.Count > 0)
        {
            one[0] = prefetch.Dequeue();
            return Task.FromResult(1);
        }
        return reader.ReadAsync(one, 0, 1);
    }

    void SetServer(string name, string state)
    {
        lock (_gate) _serverState[name] = state;
    }

    string Summary()
    {
        lock (_gate)
        {
            var parts = _serverState.Select(p =>
            {
                _serverSpots.TryGetValue(p.Key, out int n);
                return $"{p.Key} {p.Value} ({n})";
            });
            return string.Join(" · ", parts) + $" · {_spots} spots";
        }
    }

    SourceState OverallState()
    {
        lock (_gate)
        {
            if (_serverState.Values.Any(state => state.StartsWith("live", StringComparison.OrdinalIgnoreCase)))
                return SourceState.Live;
            if (_serverState.Values.Any(state => state.StartsWith("reconnecting", StringComparison.OrdinalIgnoreCase)))
                return SourceState.Reconnecting;
            return SourceState.Connecting;
        }
    }

    void Report(SourceState state, string detail) =>
        StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = state, Detail = detail, SpotCount = _spots });

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
