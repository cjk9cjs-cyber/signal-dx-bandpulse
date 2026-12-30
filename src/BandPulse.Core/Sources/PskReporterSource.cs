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
    const int SubscribeBatchSize = 80;
    const int TopicsPerClient = 800;

    readonly SettingsStore _settingsStore;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    readonly SpotIngestQueue _ingest = new();
    readonly List<IMqttClient> _clients = [];
    CancellationTokenSource? _cts;
    Task? _processor;
    AppSettings _settings = new();
    int _spots;
    string _coverage = "";
    string _link = "";
    bool _mqttLive;

    public PskReporterSource(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SignalDXBandPulse", "1.0.2"));
    }

    public string Id => "psk";
    public string Name => "PSK Reporter";
    public event Action<Spot>? SpotReceived;
    public event Action<IReadOnlyList<Spot>>? SpotsReceived;
    public event Action<SourceStatus>? StatusChanged;

    public async Task StartAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        _settings = settings;
        _spots = 0;
        _ingest.Clear();
        _mqttLive = false;
        _coverage = "";
        _link = "";
        if (!settings.PskReporterEnabled || !Maidenhead.IsValid(settings.MyGrid))
        {
            Report(SourceState.Off, settings.PskReporterEnabled ? "Set a home grid to start" : "Off");
            return;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _processor = Task.Run(() => ProcessLoopAsync(_cts.Token));
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        await DisconnectClientsAsync().ConfigureAwait(false);

        if (_processor is not null)
        {
            try { await _processor.ConfigureAwait(false); } catch { /* ignore */ }
            _processor = null;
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
                _mqttLive = false;
                Report(SourceState.Reconnecting, ex.Message);
                try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch { break; }
                delayMs = Math.Min(delayMs * 2, 120_000);
            }
        }
    }

    async Task ConnectAndListenAsync(CancellationToken ct)
    {
        await DisconnectClientsAsync().ConfigureAwait(false);

        var topics = PskMqttTopics.ForSettings(_settings);
        var shards = Shard(topics, TopicsPerClient);
        bool tls = true;
        int subscribed = 0;

        for (int i = 0; i < shards.Count; i++)
        {
            var client = CreateClient();
            try
            {
                await ConnectAsync(client, tls: true, ct).ConfigureAwait(false);
            }
            catch
            {
                if (i == 0)
                {
                    tls = false;
                    await ConnectAsync(client, tls: false, ct).ConfigureAwait(false);
                }
                else
                {
                    client.Dispose();
                    throw;
                }
            }

            _clients.Add(client);
            await SubscribeInBatchesAsync(client, shards[i], ct).ConfigureAwait(false);
            subscribed += shards[i].Count;
            Report(SourceState.Connecting, $"Subscribing {subscribed}/{topics.Count} topics");
        }

        _link = tls ? "TLS 1884" : "1883";
        _coverage = PskMqttTopics.CoverageLabel(_settings);
        if (shards.Count > 1)
            _coverage += $" · {shards.Count} links";
        _mqttLive = true;
        ReportCurrent();

        while (!ct.IsCancellationRequested && _clients.Count > 0 && _clients.All(c => c.IsConnected))
        {
            await Task.Delay(2000, ct).ConfigureAwait(false);
            ReportCurrent();
        }

        _mqttLive = false;
        if (!ct.IsCancellationRequested)
            throw new IOException("MQTT disconnected");
    }

    IMqttClient CreateClient()
    {
        var factory = new MqttFactory();
        var client = factory.CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            string json = e.ApplicationMessage.ConvertPayloadToString();
            var spot = PskMqttParser.TryParse(json);
            if (spot is not null)
                _ingest.Enqueue(spot);
            return Task.CompletedTask;
        };
        return client;
    }

    async Task SubscribeInBatchesAsync(IMqttClient client, IReadOnlyList<string> topics, CancellationToken ct)
    {
        for (int i = 0; i < topics.Count; i += SubscribeBatchSize)
        {
            var filters = new List<MqttTopicFilter>();
            int end = Math.Min(i + SubscribeBatchSize, topics.Count);
            for (int t = i; t < end; t++)
            {
                filters.Add(new MqttTopicFilterBuilder()
                    .WithTopic(topics[t])
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
                    .Build());
            }

            await client.SubscribeAsync(new MqttClientSubscribeOptions { TopicFilters = filters }, ct)
                .ConfigureAwait(false);
        }
    }

    async Task ConnectAsync(IMqttClient client, bool tls, CancellationToken ct)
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
        await client.ConnectAsync(builder.Build(), ct).ConfigureAwait(false);
    }

    async Task ProcessLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var batch = _ingest.DrainBatch(DateTime.UtcNow);
                if (batch.Count == 0)
                {
                    await Task.Delay(20, ct).ConfigureAwait(false);
                    continue;
                }

                Interlocked.Add(ref _spots, batch.Count);
                if (SpotsReceived is not null)
                    SpotsReceived.Invoke(batch);
                else
                {
                    foreach (var spot in batch)
                        SpotReceived?.Invoke(spot);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(50, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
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
                _ingest.Enqueue(spot);
        }
        catch (Exception ex)
        {
            Report(SourceState.Connecting, "HTTP bootstrap: " + ex.Message);
        }
    }

    async Task DisconnectClientsAsync()
    {
        foreach (var client in _clients)
        {
            try { await client.DisconnectAsync().ConfigureAwait(false); } catch { /* ignore */ }
            client.Dispose();
        }
        _clients.Clear();
    }

    void ReportCurrent()
    {
        if (!_mqttLive) return;
        bool catchingUp = _ingest.IsCatchingUp(DateTime.UtcNow);
        string detail = $"{_link} · {_coverage} · {_spots} spots";
        if (catchingUp)
        {
            string lag = _ingest.NewestProcessedUtc is DateTime newest
                ? $"{Math.Max(0, (int)(DateTime.UtcNow - newest).TotalSeconds)}s behind"
                : "starting";
            detail += $" · catching up ({lag}, queue {_ingest.Count})";
            Report(SourceState.CatchingUp, detail);
            return;
        }

        Report(SourceState.Live, detail);
    }

    void Report(SourceState state, string detail) =>
        StatusChanged?.Invoke(new SourceStatus { Id = Id, Name = Name, State = state, Detail = detail, SpotCount = _spots });

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    public static List<IReadOnlyList<string>> Shard(IReadOnlyList<string> topics, int size)
    {
        var shards = new List<IReadOnlyList<string>>();
        if (topics.Count == 0) return shards;
        for (int i = 0; i < topics.Count; i += size)
            shards.Add(topics.Skip(i).Take(size).ToList());
        return shards;
    }
}
