using BandPulse.Geo;
using BandPulse.Log;
using BandPulse.Models;
using BandPulse.Qrz;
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
    readonly AlertMemory _alerts = new();
    readonly Dictionary<string, Spot> _spots = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SourceStatus> _status = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
    readonly PskReporterSource _psk;
    readonly NoaaSolarSource _noaa = new();
    readonly DxFeedSource _dx = new();
    readonly QrzXmlClient _qrz = new();
    readonly QrzSecretStore _qrzSecrets = new();
    readonly QrzGridFillQueue _qrzGrids = new();
    CancellationTokenSource? _cts;
    CancellationTokenSource? _qrzCts;
    Task? _qrzGridLoop;
    DateTime _lastCacheSave = DateTime.MinValue;
    DateTime _lastTrimUtc = DateTime.MinValue;
    int _cacheSaveBusy;
    int _changedPending;
    string? _bandAlertKey;
    DateTime? _liveCoverageStartUtc;
    readonly Dictionary<string, EnrichedSpot> _enriched = new(StringComparer.OrdinalIgnoreCase);
    string _enrichKey = "";
    public const int MaxTableRows = 400;
    public const int MaxStoredSpots = 40000;

    public BandPulseEngine()
    {
        _psk = new PskReporterSource(_settingsStore);
        _psk.SpotsReceived += OnSpots;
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
    public QrzXmlClient Qrz => _qrz;
    public QrzSecretStore QrzSecrets => _qrzSecrets;
    public bool HasQrzLogin =>
        !string.IsNullOrWhiteSpace(Settings.QrzUsername) && _qrzSecrets.HasPassword;
    public string LoadState { get; private set; } = "Starting";
    public DateTime? LiveCoverageStartUtc => _liveCoverageStartUtc;

    public IReadOnlyList<SourceStatus> Statuses
    {
        get { lock (_gate) return _status.Values.ToList(); }
    }

    public async Task StartAsync(Action<string>? status = null)
    {
        status?.Invoke("Loading settings...");
        Settings = _settingsStore.Load();
        status?.Invoke("Loading cached spots...");
        lock (_gate)
        {
            _spots.Clear();
            foreach (var spot in _cache.Load(TimeSpan.FromMinutes(60)))
            {
                spot.Arrival = SpotArrival.Cache;
                _spots[spot.Id] = spot;
            }
        }
        LoadState = _spots.Count > 0 ? "Loaded cached spots" : "Waiting for spots";
        RememberExistingAlerts();
        status?.Invoke("Connecting to sources...");
        await RestartSourcesAsync().ConfigureAwait(false);
        StartQrzGridLoop();
        QueueMissingDxGrids();
        Changed?.Invoke();
    }

    public async Task ApplySettingsAsync(AppSettings settings)
    {
        Settings = settings;
        _settingsStore.Save(settings);
        _qrz.ClearSession();
        await RestartSourcesAsync().ConfigureAwait(false);
        StartQrzGridLoop();
        QueueMissingDxGrids();
        Changed?.Invoke();
    }

    public void SaveSettings() => _settingsStore.Save(Settings);

    async Task RestartSourcesAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _liveCoverageStartUtc = null;
        LoadState = "Connecting";
        await _psk.StartAsync(Settings, _cts.Token).ConfigureAwait(false);
        await _noaa.StartAsync(Settings, _cts.Token).ConfigureAwait(false);
        await _dx.StartAsync(Settings, _cts.Token).ConfigureAwait(false);
    }

    void OnSpot(Spot spot) => OnSpots([spot]);

    void OnSpots(IReadOnlyList<Spot> spots)
    {
        if (spots.Count == 0) return;

        var accepted = new List<Spot>(spots.Count);
        lock (_gate)
        {
            foreach (var spot in spots)
            {
                if (InsertLocked(spot))
                    accepted.Add(spot);
            }
            TrimLocked();
        }

        foreach (var spot in accepted)
        {
            QueueDxGridFill(spot);
            MaybeAlert(spot);
        }

        QueueCacheSave();
        QueueChanged();
    }

    bool InsertLocked(Spot spot)
    {
        if (spot.Source == SpotSourceKind.DxFeed)
        {
            string key = $"dxdedup:{spot.SenderCall}:{spot.Band}:{spot.Mode}";
            if (_spots.TryGetValue(key, out var existing) && spot.Utc < existing.Utc)
                return false;
            if (_spots.TryGetValue(key, out existing) &&
                spot.Utc == existing.Utc &&
                string.Equals(spot.ReceiverCall, existing.ReceiverCall, StringComparison.OrdinalIgnoreCase) &&
                spot.FrequencyHz == existing.FrequencyHz)
                return false;
            spot.Id = key;
            foreach (string stale in _spots.Values
                .Where(s => s.Source == SpotSourceKind.DxFeed
                    && s.Id != key
                    && s.SourceName.Equals(spot.SourceName, StringComparison.OrdinalIgnoreCase)
                    && s.SenderCall.Equals(spot.SenderCall, StringComparison.OrdinalIgnoreCase)
                    && s.Band.Equals(spot.Band, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Id)
                .ToList())
            {
                _spots.Remove(stale);
                _enriched.Remove(stale);
            }
        }

        bool isNew = !_spots.ContainsKey(spot.Id);
        _spots[spot.Id] = spot;
        _enriched.Remove(spot.Id);
        return isNew;
    }

    void QueueChanged()
    {
        if (Interlocked.CompareExchange(ref _changedPending, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(200).ConfigureAwait(false); }
            catch { /* ignore */ }
            Interlocked.Exchange(ref _changedPending, 0);
            Changed?.Invoke();
        });
    }

    void MaybeAlert(Spot spot)
    {
        bool wanted = Settings.WantedAlertEnabled && _wanted.HasItems;
        bool country = _matcher.HasLog && Settings.NewCountryAlertEnabled;
        if (!wanted && !country)
        {
            MaybeBandOpenAlert();
            return;
        }

        var enriched = EnrichOne(spot);
        if (Settings.WantedAlertEnabled && enriched.IsWanted &&
            _alerts.TryWanted(spot.SenderCall, spot.Band))
            Alert?.Invoke("wanted");
        if (_matcher.HasLog && Settings.NewCountryAlertEnabled && enriched.LogMark == "New country" &&
            _alerts.TryCountry(CountryAlertKey(enriched), spot.Band))
            Alert?.Invoke("country");
        MaybeBandOpenAlert();
    }

    void RememberExistingAlerts()
    {
        List<Spot> copy;
        lock (_gate) copy = _spots.Values.ToList();
        foreach (var spot in copy)
        {
            var enriched = EnrichOne(spot);
            if (enriched.IsWanted)
                _alerts.RememberWanted(spot.SenderCall, spot.Band);
            if (enriched.LogMark == "New country")
                _alerts.RememberCountry(CountryAlertKey(enriched), spot.Band);
        }
    }

    static string CountryAlertKey(EnrichedSpot enriched) =>
        enriched.Dxcc is int dxcc ? dxcc.ToString() : enriched.Country;

    DateTime _lastBandAlertCheckUtc = DateTime.MinValue;

    void MaybeBandOpenAlert()
    {
        if (!Settings.BandOpenAlertEnabled) return;
        if (DateTime.UtcNow - _lastBandAlertCheckUtc < TimeSpan.FromSeconds(3)) return;
        _lastBandAlertCheckUtc = DateTime.UtcNow;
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
        if (status.Id == "psk" && status.State is SourceState.Live or SourceState.CatchingUp)
            _liveCoverageStartUtc ??= DateTime.UtcNow;
        if (status.Id == "psk" && status.State is SourceState.Reconnecting or SourceState.Off)
            _liveCoverageStartUtc = null;
        RecomputeLoadState();
        Changed?.Invoke();
    }

    void RecomputeLoadState()
    {
        List<SourceStatus> copy;
        lock (_gate) copy = _status.Values.ToList();
        var psk = copy.FirstOrDefault(s => s.Id == "psk");
        if (psk?.State == SourceState.CatchingUp)
            LoadState = "Catching up";
        else if (copy.Any(s => s.State == SourceState.Live))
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
        lock (_gate)
        {
            EnsureEnrichKeyLocked();
            copy = _spots.Values.ToList();
        }

        var result = new List<EnrichedSpot>(copy.Count);
        foreach (var spot in copy)
        {
            EnrichedSpot? cached;
            lock (_gate) _enriched.TryGetValue(spot.Id, out cached);
            if (cached is not null && ReferenceEquals(cached.Spot, spot))
            {
                result.Add(cached);
                continue;
            }
            var enriched = EnrichOne(spot);
            lock (_gate) _enriched[spot.Id] = enriched;
            result.Add(enriched);
        }
        return result;
    }

    public BandView BuildView(string? band, string? sourceFilter)
    {
        var enriched = Enriched();
        var ranks = BandRanker.Rank(enriched, Settings, DateTime.UtcNow, _matcher, _liveCoverageStartUtc);
        string? selected = band;
        if (string.IsNullOrWhiteSpace(selected) && ranks.Count > 0)
            selected = ranks[0].Band;
        else if (!string.IsNullOrWhiteSpace(selected) && ranks.All(r => !r.Band.Equals(selected, StringComparison.OrdinalIgnoreCase)))
            selected = ranks.Count > 0 ? ranks[0].Band : null;

        IReadOnlyList<EnrichedSpot> detail = [];
        int detailTotal = 0;
        if (!string.IsNullOrWhiteSpace(selected))
        {
            var rows = BandRanker.Detail(enriched, Settings, selected, DateTime.UtcNow, _matcher);
            if (string.Equals(sourceFilter, "PSK Reporter", StringComparison.OrdinalIgnoreCase))
                rows = rows.Where(s => s.Spot.Source == SpotSourceKind.PskReporter).ToList();
            else if (string.Equals(sourceFilter, "DX Feeds", StringComparison.OrdinalIgnoreCase))
                rows = rows.Where(s => s.Spot.Source == SpotSourceKind.DxFeed).ToList();
            rows = BandRanker.CollapseDuplicateDxStations(rows).ToList();
            detailTotal = rows.Count;
            bool reserveDx = string.IsNullOrWhiteSpace(sourceFilter) ||
                             sourceFilter.Equals("All", StringComparison.OrdinalIgnoreCase);
            detail = BandRanker.CapDetail(rows, MaxTableRows, reserveDx);
        }

        return new BandView
        {
            Enriched = enriched,
            Ranks = ranks,
            Detail = detail,
            DetailTotal = detailTotal,
            SelectedBand = selected,
            DxNote = DxFeedNote(enriched)
        };
    }

    void EnsureEnrichKeyLocked()
    {
        string key = $"{Settings.MyGrid}|{Settings.MyCall}|{Settings.RadiusMiles}|{Settings.Perspective}|{Settings.DistanceUnit}";
        if (key == _enrichKey) return;
        _enrichKey = key;
        _enriched.Clear();
        GridDistanceCache.Clear();
    }

    void TrimLocked()
    {
        DateTime now = DateTime.UtcNow;
        if (_spots.Count <= MaxStoredSpots && now - _lastTrimUtc < TimeSpan.FromSeconds(5))
            return;
        _lastTrimUtc = now;
        DateTime keepAfter = now.AddMinutes(-Math.Max(60, Settings.WindowMinutes + 5));
        if (_spots.Count > 8000)
        {
            foreach (var old in _spots.Values.Where(s => s.Utc < keepAfter).Select(s => s.Id).ToList())
            {
                _spots.Remove(old);
                _enriched.Remove(old);
            }
        }
        if (_spots.Count > MaxStoredSpots)
        {
            foreach (var old in _spots.Values.OrderBy(s => s.Utc).Take(_spots.Count - MaxStoredSpots).Select(s => s.Id).ToList())
            {
                _spots.Remove(old);
                _enriched.Remove(old);
            }
        }
    }

    void QueueCacheSave()
    {
        if (DateTime.UtcNow - _lastCacheSave < TimeSpan.FromSeconds(20)) return;
        if (Interlocked.CompareExchange(ref _cacheSaveBusy, 1, 0) != 0) return;
        _lastCacheSave = DateTime.UtcNow;
        _ = Task.Run(() =>
        {
            try
            {
                List<Spot> copy;
                lock (_gate) copy = _spots.Values.ToList();
                _cache.Save(copy);
            }
            finally
            {
                Interlocked.Exchange(ref _cacheSaveBusy, 0);
            }
        });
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
        BandRanker.Rank(Enriched(), Settings, DateTime.UtcNow, _matcher, _liveCoverageStartUtc);

    public string DxFeedNote(IReadOnlyList<EnrichedSpot> enriched)
    {
        if (!Settings.DxFeedsEnabled) return "";
        var dx = Statuses.FirstOrDefault(s => s.Id == "dx");
        int received = dx?.SpotCount ?? 0;
        DateTime cutoff = DateTime.UtcNow.AddMinutes(-Math.Max(1, Settings.WindowMinutes));
        int shown = enriched.Count(s => s.Spot.Source == SpotSourceKind.DxFeed && s.Spot.Utc >= cutoff);
        if (dx is null) return "DX Feeds starting";
        if (dx.State == SourceState.Off) return "DX Feeds: " + dx.Detail;
        if (received == 0) return $"DX Feeds {dx.State}: {dx.Detail}. No cluster spots yet.";
        if (shown == 0)
            return $"DX Feeds {dx.State}: {received} spots received, none match the current scope, window, or mode. Approximate spotter locations use a wider nearby test.";
        return $"DX Feeds {dx.State}: {received} spots, {shown} in this window. {dx.Detail}";
    }

    public IReadOnlyList<EnrichedSpot> Detail(string band) =>
        BandRanker.Detail(Enriched(), Settings, band, DateTime.UtcNow, _matcher);

    public void ReloadLog()
    {
        _matcher.Rebuild(_log.Snapshot());
        _alerts.ClearCountries();
        RememberExistingAlerts();
        Changed?.Invoke();
    }

    internal void IngestForTest(Spot spot) => OnSpot(spot);

    void StartQrzGridLoop()
    {
        if (_qrzGridLoop is { IsCompleted: false }) return;
        _qrzCts ??= new CancellationTokenSource();
        _qrzGridLoop = Task.Run(() => RunQrzGridFillAsync(_qrzCts.Token));
    }

    void QueueMissingDxGrids()
    {
        if (!Settings.QrzFillDxGrids || !HasQrzLogin) return;
        List<Spot> copy;
        lock (_gate) copy = _spots.Values.Where(s => s.Source == SpotSourceKind.DxFeed).ToList();
        foreach (var spot in copy)
            QueueDxGridFill(spot);
    }

    void QueueDxGridFill(Spot spot)
    {
        if (!Settings.QrzFillDxGrids || !HasQrzLogin) return;
        if (spot.Source != SpotSourceKind.DxFeed) return;
        if (string.IsNullOrWhiteSpace(spot.SenderGrid))
            _qrzGrids.Enqueue(spot.SenderCall);
        if (string.IsNullOrWhiteSpace(spot.ReceiverGrid))
            _qrzGrids.Enqueue(spot.ReceiverCall);
    }

    async Task RunQrzGridFillAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!Settings.QrzFillDxGrids || !HasQrzLogin ||
                    !_qrzGrids.TryTake(DateTime.UtcNow, out string call))
                {
                    await Task.Delay(400, ct).ConfigureAwait(false);
                    continue;
                }

                string? password = _qrzSecrets.Load();
                var result = await _qrz.LookupAsync(call, Settings.QrzUsername, password ?? "", ct).ConfigureAwait(false);
                _qrzGrids.MarkFinished(call);
                if (result is { Ok: true, Record: not null } && !string.IsNullOrWhiteSpace(result.Record.Grid))
                    ApplyQrzGrid(call, result.Record.Grid);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(1000, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    void ApplyQrzGrid(string call, string grid)
    {
        string normalized = QrzPage.NormalizeCall(call);
        bool changed = false;
        lock (_gate)
        {
            foreach (var spot in _spots.Values)
            {
                if (spot.Source != SpotSourceKind.DxFeed) continue;
                if (string.IsNullOrWhiteSpace(spot.SenderGrid) &&
                    QrzPage.NormalizeCall(spot.SenderCall).Equals(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    spot.SenderGrid = grid;
                    spot.SenderApproximate = false;
                    _enriched.Remove(spot.Id);
                    changed = true;
                }
                if (string.IsNullOrWhiteSpace(spot.ReceiverGrid) &&
                    QrzPage.NormalizeCall(spot.ReceiverCall).Equals(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    spot.ReceiverGrid = grid;
                    spot.ReceiverApproximate = false;
                    _enriched.Remove(spot.Id);
                    changed = true;
                }
            }
        }
        if (changed) Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        _qrzCts?.Cancel();
        List<Spot> copy;
        lock (_gate) copy = _spots.Values.ToList();
        _cache.Save(copy);
        await _psk.DisposeAsync().ConfigureAwait(false);
        await _dx.DisposeAsync().ConfigureAwait(false);
        _httpDispose();
    }

    void _httpDispose() { }
}
