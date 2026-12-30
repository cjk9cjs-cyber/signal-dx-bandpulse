using System.Net.Http.Headers;
using System.Text.Json;
using BandPulse.Models;
using BandPulse.Services;
using BandPulse.Solar;

namespace BandPulse.Sources;

public sealed class NoaaSolarSource : ISolarSource
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    readonly string _cachePath;
    CancellationTokenSource? _cts;
    SolarSnapshot? _lastGood;

    public NoaaSolarSource(string? cachePath = null)
    {
        _cachePath = cachePath ?? AppPaths.SolarCacheFile;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SignalDXBandPulse", "1.0.2"));
    }

    public string Id => "noaa";
    public string Name => "NOAA SWPC";
    public event Action<SolarSnapshot>? Updated;
    public event Action<SourceStatus>? StatusChanged;

    public Task StartAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        _ = StopAsync();
        if (!settings.NoaaEnabled)
        {
            StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Off, Detail = "Off" });
            return Task.CompletedTask;
        }

        _lastGood = LoadCache();
        if (_lastGood is { HasReading: true })
        {
            var cached = _lastGood.Clone();
            cached.Status = FormatStatus(cached, "cached");
            Updated?.Invoke(cached);
            StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Connecting, Detail = cached.Status });
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = Task.Run(() => LoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        return Task.CompletedTask;
    }

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool ok = false;
            try
            {
                StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Connecting, Detail = "Fetching NOAA SWPC" });
                var snap = await FetchAsync(ct).ConfigureAwait(false);
                ok = snap.HasReading && snap.UpdatedUtc is not null &&
                     snap.LastCheckedUtc is not null &&
                     snap.UpdatedUtc == snap.LastCheckedUtc;
                Updated?.Invoke(snap);
                StatusChanged?.Invoke(new SourceStatus
                {
                    Id = Id,
                    Name = Name,
                    State = snap.HasReading ? SourceState.Live : SourceState.Offline,
                    Detail = snap.Status
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var fallback = FailureSnapshot(ex.Message);
                Updated?.Invoke(fallback);
                StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Offline, Detail = fallback.Status });
            }

            try { await Task.Delay(ok ? RefreshInterval : RetryInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task<SolarSnapshot> FetchAsync(CancellationToken ct = default)
    {
        DateTime checkedUtc = DateTime.UtcNow;
        SolarReading? k = null;
        SolarReading? flux = null;
        string? kError = null;
        string? fluxError = null;

        try
        {
            using var kResp = await _http.GetAsync("https://services.swpc.noaa.gov/json/planetary_k_index_1m.json", ct).ConfigureAwait(false);
            kResp.EnsureSuccessStatusCode();
            k = NoaaSolarParser.ParseKIndexReading(await kResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (k is null) kError = "K index unavailable";
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { kError = ex.Message; }

        try
        {
            using var fResp = await _http.GetAsync("https://services.swpc.noaa.gov/json/f107_cm_flux.json", ct).ConfigureAwait(false);
            fResp.EnsureSuccessStatusCode();
            flux = NoaaSolarParser.ParseSolarFluxReading(await fResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (flux is null) fluxError = "SFI unavailable";
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { fluxError = ex.Message; }

        var snap = _lastGood?.Clone() ?? LoadCache() ?? new SolarSnapshot();
        snap.LastCheckedUtc = checkedUtc;

        bool gotFresh = false;
        if (k is SolarReading kReading)
        {
            snap.KIndex = kReading.Value;
            snap.KObservedUtc = kReading.ObservedUtc;
            gotFresh = true;
        }
        if (flux is SolarReading fluxReading)
        {
            snap.SolarFlux = fluxReading.Value;
            snap.SfiObservedUtc = fluxReading.ObservedUtc;
            gotFresh = true;
        }

        if (gotFresh)
        {
            snap.UpdatedUtc = checkedUtc;
            snap.Status = FormatStatus(snap, kError is null && fluxError is null ? null : "partial");
            _lastGood = snap.Clone();
            SaveCache(_lastGood);
            return snap;
        }

        if (snap.HasReading)
        {
            snap.Status = FormatStatus(snap, "last good");
            return snap;
        }

        snap.Status = "NOAA unavailable";
        if (!string.IsNullOrWhiteSpace(kError) || !string.IsNullOrWhiteSpace(fluxError))
            snap.Status = $"NOAA unavailable ({kError ?? fluxError})";
        return snap;
    }

    SolarSnapshot FailureSnapshot(string message)
    {
        var snap = _lastGood?.Clone() ?? LoadCache() ?? new SolarSnapshot();
        snap.LastCheckedUtc = DateTime.UtcNow;
        snap.Status = snap.HasReading ? FormatStatus(snap, "last good") : $"NOAA unavailable ({message})";
        return snap;
    }

    static string FormatStatus(SolarSnapshot snap, string? note)
    {
        string core = $"K {snap.KIndex:0.0} · SFI {snap.SolarFlux:0}";
        return string.IsNullOrWhiteSpace(note) ? core : $"{core} · {note}";
    }

    SolarSnapshot? LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return null;
            var snap = JsonSerializer.Deserialize<SolarSnapshot>(File.ReadAllText(_cachePath));
            return snap is { HasReading: true } ? snap : null;
        }
        catch
        {
            return null;
        }
    }

    void SaveCache(SolarSnapshot snap)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(snap, JsonOptions));
        }
        catch
        {
            // Cache I/O must never take down the solar loop.
        }
    }
}
