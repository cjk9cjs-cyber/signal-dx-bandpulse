using BandPulse.Geo;
using BandPulse.Log;
using BandPulse.Models;
using BandPulse.Ranking;
using BandPulse.Sources;

namespace BandPulse.Services;

public sealed class BandPulseEngine : IAsyncDisposable
{
    readonly SettingsStore _settingsStore = new();
    readonly WantedStore _wanted = new();
    readonly SpotCache _cache = new();
    readonly LogStore _log = new();
    readonly LogMatcher _matcher = new();
    readonly Dictionary<string, Spot> _spots = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SourceStatus> _status = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
    readonly PskReporterSource _psk;
    readonly NoaaSolarSource _noaa = new();
    readonly DxFeedSource _dx = new();
    CancellationTokenSource? _cts;
    DateTime _lastCacheSave = DateTime.MinValue;
    string? _bandAlertKey;

    public BandPulseEngine()
    {
        _psk = new PskReporterSource(_settingsStore);
        _psk.SpotReceived += OnSpot;
        _dx.SpotReceived += OnSpot;
        _psk.StatusChanged += OnStatus;
        _dx.StatusChanged += OnStatus;
        _noaa.StatusChanged += OnStatus;
        _noaa.Updated += s =>
        {
            Solar = s;
            Changed?.Invoke();
        };
        _matcher.Rebuild(_log.Snapshot());
    }

    public event Action? Changed;
    public event Action<string>? Alert;

    public AppSettings Settings { get; private set; } = new();
    public SolarSnapshot Solar { get; private set; } = new();
    public WantedStore Wanted => _wanted;
    public LogStore Log => _log;
    public LogMatcher Matcher => _matcher;
    public string LoadState { get; private set; } = "Starting";

    public IReadOnlyList<SourceStatus> Statuses
    {
        get { lock (_gate) return _status.Values.ToList(); }
    }

    public async Task StartAsync()
    {
        Settings = _settingsStore.Load();
        lock (_gate)
        {
            _spots.Clear();
            foreach (var spot in _cache.Load(TimeSpan.FromMinutes(60)))
                _spots[spot.Id] = spot;
        }
        LoadState = _spots.Count > 0 ? "Loaded cached spots" : "Waiting for spots";
        await RestartSourcesAsync().ConfigureAwait(false);
        Changed?.Invoke();
    }

    public async Task ApplySettingsAsync(AppSettings settings)
    {
        Settings = settings;
        _settingsStore.Save(settings);
        await RestartSourcesAsync().ConfigureAwait(false);
        Changed?.Invoke();
    }

    public void SaveSettings() => _settingsStore.Save(Settings);

    async Task RestartSourcesAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        LoadState = "Connecting";
        await _psk.StartAsync(Settings, _cts.Token).ConfigureAwait(false);
        await _noaa.StartAsync(Settings, _cts.Token).ConfigureAwait(false);
        await _dx.StartAsync(Settings, _cts.Token).ConfigureAwait(false);
    }

    void OnSpot(Spot spot)
    {
        lock (_gate)
        {
            if (spot.Source == SpotSourceKind.DxFeed)
            {
                string key = $"dxdedup:{spot.SenderCall}:{spot.Band}:{spot.Mode}";
                if (_spots.TryGetValue(key, out var existing) && spot.Utc <= existing.Utc)
                    return;
                spot.Id = key;
            }
            _spots[spot.Id] = spot;
            if (_spots.Count > 20000)
            {
                foreach (var old in _spots.Values.OrderBy(s => s.Utc).Take(2000).Select(s => s.Id).ToList())
                    _spots.Remove(old);
            }
        }

        if (DateTime.UtcNow - _lastCacheSave > TimeSpan.FromSeconds(20))
        {
            _lastCacheSave = DateTime.UtcNow;
            lock (_gate) _cache.Save(_spots.Values);
        }

        if (LoadState != "Live")
            LoadState = "Live";
        MaybeAlert(spot);
        Changed?.Invoke();
    }

    void MaybeAlert(Spot spot)
    {
        var enriched = EnrichOne(spot);
        if (Settings.WantedAlertEnabled && enriched.IsWanted)
            Alert?.Invoke("wanted");
        if (_matcher.HasLog && Settings.NewCountryAlertEnabled && enriched.LogMark == "New country")
            Alert?.Invoke("country");
        MaybeBandOpenAlert();
    }

    void MaybeBandOpenAlert()
    {
        if (!Settings.BandOpenAlertEnabled) return;
        string band = string.IsNullOrWhiteSpace(Settings.BandOpenAlertBand) ? "20m" : Settings.BandOpenAlertBand.Trim();
        var rank = Ranks().FirstOrDefault(r => r.Band.Equals(band, StringComparison.OrdinalIgnoreCase));
        if (rank is null || rank.UniqueStations < Settings.BandOpenAlertStations) return;
        string key = $"{band}:{rank.UniqueStations}";
        if (_bandAlertKey == key) return;
        _bandAlertKey = key;
        Alert?.Invoke("band");
    }

    void OnStatus(SourceStatus status)
    {
        lock (_gate) _status[status.Id] = status;
        RecomputeLoadState();
        Changed?.Invoke();
    }

    void RecomputeLoadState()
    {
        List<SourceStatus> copy;
        lock (_gate) copy = _status.Values.ToList();
        if (copy.Any(s => s.State == SourceState.Live))
            LoadState = "Live";
        else if (copy.Any(s => s.State == SourceState.Reconnecting))
            LoadState = "Reconnecting";
        else if (copy.Any(s => s.State == SourceState.Connecting))
            LoadState = "Connecting";
        else if (copy.Any(s => s.State == SourceState.Offline))
            LoadState = "Offline";
    }

    public IReadOnlyList<EnrichedSpot> Enriched()
    {
        List<Spot> copy;
        lock (_gate) copy = _spots.Values.ToList();
        return copy.Select(EnrichOne).ToList();
    }

    EnrichedSpot EnrichOne(Spot spot)
    {
        var e = SpotEnricher.Enrich(spot, Settings, _wanted);
        int? dxcc = spot.SenderDxcc ?? DxccCatalog.IdOf(e.Country);
        var (mark, needed) = _matcher.Classify(spot.SenderCall, spot.Band, spot.SenderGrid, e.Country, dxcc);
        return new EnrichedSpot
        {
            Spot = e.Spot,
            DisplayCall = e.DisplayCall,
            DisplayGrid = e.DisplayGrid,
            Country = e.Country,
            State = e.State,
            Continent = e.Continent,
            FlagKey = e.FlagKey,
            DistanceMiles = e.DistanceMiles,
            BearingDegrees = e.BearingDegrees,
            Approximate = e.Approximate,
            IsWanted = e.IsWanted,
            ReceiverNearby = e.ReceiverNearby,
            SenderNearby = e.SenderNearby,
            SpotterNearby = e.SpotterNearby,
            SameCountry = e.SameCountry,
            SameContinent = e.SameContinent,
            Dxcc = dxcc,
            LogMark = mark,
            Needed = needed
        };
    }

    public IReadOnlyList<BandRank> Ranks() =>
        BandRanker.Rank(Enriched(), Settings, DateTime.UtcNow, _matcher);

    public IReadOnlyList<EnrichedSpot> Detail(string band) =>
        BandRanker.Detail(Enriched(), Settings, band, DateTime.UtcNow, _matcher);

    public void ReloadLog()
    {
        _matcher.Rebuild(_log.Snapshot());
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        lock (_gate) _cache.Save(_spots.Values);
        await _psk.DisposeAsync().ConfigureAwait(false);
        await _dx.DisposeAsync().ConfigureAwait(false);
        _httpDispose();
    }

    void _httpDispose() { }
}
