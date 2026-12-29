using System.Net.Http.Headers;
using System.Text.Json;
using BandPulse.Models;

namespace BandPulse.Sources;

public sealed class NoaaSolarSource : ISolarSource
{
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    CancellationTokenSource? _cts;

    public NoaaSolarSource()
    {
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SignalDXBandPulse", "1.0"));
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
            try
            {
                StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Connecting, Detail = "Fetching NOAA SWPC" });
                var snap = await FetchAsync(ct).ConfigureAwait(false);
                Updated?.Invoke(snap);
                StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Live, Detail = snap.Status });
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = SourceState.Offline, Detail = ex.Message });
            }

            try { await Task.Delay(TimeSpan.FromMinutes(10), ct).ConfigureAwait(false); }
            catch { break; }
        }
    }

    public async Task<SolarSnapshot> FetchAsync(CancellationToken ct = default)
    {
        double? kp = null;
        double? flux = null;

        using (var kResp = await _http.GetAsync("https://services.swpc.noaa.gov/json/planetary_k_index_1m.json", ct).ConfigureAwait(false))
        {
            kResp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await kResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var last = doc.RootElement.EnumerateArray().LastOrDefault();
            if (last.ValueKind == JsonValueKind.Object)
            {
                if (last.TryGetProperty("estimated_kp", out var ek) && ek.TryGetDouble(out double ekv)) kp = ekv;
                else if (last.TryGetProperty("kp_index", out var ki) && ki.TryGetDouble(out double kiv)) kp = kiv;
            }
        }

        using (var fResp = await _http.GetAsync("https://services.swpc.noaa.gov/json/f107_cm_flux.json", ct).ConfigureAwait(false))
        {
            fResp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await fResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            JsonElement chosen = default;
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (row.TryGetProperty("frequency", out var freq) && freq.TryGetDouble(out double f) && Math.Abs(f - 2800) < 1)
                {
                    chosen = row;
                    break;
                }
                chosen = row;
            }
            if (chosen.ValueKind == JsonValueKind.Object && chosen.TryGetProperty("flux", out var fluxEl) && fluxEl.TryGetDouble(out double fv))
                flux = fv;
        }

        return new SolarSnapshot
        {
            KIndex = kp,
            SolarFlux = flux,
            UpdatedUtc = DateTime.UtcNow,
            Status = $"K {kp:0.0} · SFI {flux:0}"
        };
    }
}
