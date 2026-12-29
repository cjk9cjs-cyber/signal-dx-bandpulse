using System.Net.Http.Headers;
using System.Security.Authentication;
using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Services;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace BandPulse.Sources;

public sealed class PskReporterSource : ISpotSource
{
    readonly SettingsStore _settingsStore;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    IMqttClient? _client;
    CancellationTokenSource? _cts;
    AppSettings _settings = new();
    int _spots;

    public PskReporterSource(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SignalDXBandPulse", "1.0"));
    }

    public string Id => "psk";
    public string Name => "PSK Reporter";
    public event Action<Spot>? SpotReceived;
    public event Action<SourceStatus>? StatusChanged;

    public async Task StartAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        _settings = settings;
        _spots = 0;
        if (!settings.PskReporterEnabled || !Maidenhead.IsValid(settings.MyGrid))
        {
            Report(SourceState.Off, settings.PskReporterEnabled ? "Set a home grid to start" : "Off");
            return;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        if (_client is not null)
        {
            try { await _client.DisconnectAsync().ConfigureAwait(false); } catch { /* ignore */ }
            _client.Dispose();
            _client = null;
        }
    }

    async Task RunAsync(CancellationToken ct)
    {
        await TryBootstrapAsync(ct).ConfigureAwait(false);

        int delayMs = 2000;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Report(SourceState.Connecting, "Connecting to mqtt.pskreporter.info");
                await ConnectAndListenAsync(ct).ConfigureAwait(false);
                delayMs = 2000;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Report(SourceState.Reconnecting, ex.Message);
                try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch { break; }
                delayMs = Math.Min(delayMs * 2, 120_000);
            }
        }
    }

    async Task ConnectAndListenAsync(CancellationToken ct)
    {
        var factory = new MqttFactory();
        _client = factory.CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += e =>
        {
            string json = e.ApplicationMessage.ConvertPayloadToString();
            var spot = PskMqttParser.TryParse(json);
            if (spot is not null)
            {
                Interlocked.Increment(ref _spots);
                SpotReceived?.Invoke(spot);
            }
            return Task.CompletedTask;
        };

        bool tls = true;
        try
        {
            await ConnectAsync(tls: true, ct).ConfigureAwait(false);
        }
        catch
        {
            tls = false;
            await ConnectAsync(tls: false, ct).ConfigureAwait(false);
        }

        var squares = Maidenhead.SquaresCovering(_settings.MyGrid, _settings.RadiusMiles);
        bool wholeFeed = DistanceUnits.UseWholeFeed(_settings.RadiusMiles, squares.Count);
        var filters = new List<MqttTopicFilter>();
        if (wholeFeed)
        {
            filters.Add(new MqttTopicFilterBuilder().WithTopic("pskr/filter/v2/#").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce).Build());
        }
        else
        {
            foreach (string square in squares)
            {
                filters.Add(new MqttTopicFilterBuilder().WithTopic($"pskr/filter/v2/+/+/+/+/{square}/#").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce).Build());
                filters.Add(new MqttTopicFilterBuilder().WithTopic($"pskr/filter/v2/+/+/+/+/+/{square}/#").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce).Build());
            }
        }

        if (filters.Count > 0)
            await _client.SubscribeAsync(new MqttClientSubscribeOptions { TopicFilters = filters }, ct).ConfigureAwait(false);

        string coverage = wholeFeed ? "whole feed" : $"{squares.Count} grids";
        Report(SourceState.Live, $"{(tls ? "TLS 1884" : "1883")} · {coverage} · {_spots} spots");

        int lastReported = _spots;
        while (!ct.IsCancellationRequested && _client.IsConnected)
        {
            await Task.Delay(2000, ct).ConfigureAwait(false);
            if (_spots == lastReported) continue;
            lastReported = _spots;
            Report(SourceState.Live, $"{(tls ? "TLS 1884" : "1883")} · {coverage} · {_spots} spots");
        }

        if (!ct.IsCancellationRequested)
            throw new IOException("MQTT disconnected");
    }

    async Task ConnectAsync(bool tls, CancellationToken ct)
    {
        string call = string.IsNullOrWhiteSpace(_settings.MyCall) ? "anon" : _settings.MyCall.Trim().ToUpperInvariant();
        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer("mqtt.pskreporter.info", tls ? 1884 : 1883)
            .WithClientId($"BandPulse-{call}-{Guid.NewGuid().ToString("N")[..8]}")
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(60))
            .WithCleanSession();
        if (tls)
        {
            builder.WithTls(o =>
            {
                o.UseTls = true;
                o.SslProtocol = SslProtocols.Tls12 | SslProtocols.Tls13;
            });
        }
        await _client!.ConnectAsync(builder.Build(), ct).ConfigureAwait(false);
    }

    async Task TryBootstrapAsync(CancellationToken ct)
    {
        var saved = _settingsStore.Load();
        if (!QueryThrottle.CanQuery(saved.LastPskQueryUtc, DateTime.UtcNow))
        {
            Report(SourceState.Connecting, "Using cached spots; HTTP query waits for the 5-minute limit");
            return;
        }

        string? square = Maidenhead.Square4(_settings.MyGrid);
        if (square is null) return;

        try
        {
            int seconds = -Math.Max(15, _settings.WindowMinutes) * 60;
            string url =
                $"https://retrieve.pskreporter.info/query?callsign={square}&modify=grid&rronly=1&noactive=1&flowStartSeconds={seconds}&appcontact=SignalDXBandPulse";
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            saved.LastPskQueryUtc = DateTime.UtcNow;
            _settings.LastPskQueryUtc = saved.LastPskQueryUtc;
            _settingsStore.Save(saved);
            if (!resp.IsSuccessStatusCode)
            {
                Report(SourceState.Connecting, $"HTTP bootstrap HTTP {(int)resp.StatusCode}");
                return;
            }
            string xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            foreach (var spot in PskHttpParser.Parse(xml))
            {
                Interlocked.Increment(ref _spots);
                SpotReceived?.Invoke(spot);
            }
        }
        catch (Exception ex)
        {
            Report(SourceState.Connecting, "HTTP bootstrap: " + ex.Message);
        }
    }

    void Report(SourceState state, string detail) =>
        StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = state, Detail = detail, SpotCount = _spots });

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
