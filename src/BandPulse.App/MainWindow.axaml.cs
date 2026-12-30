using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BandPulse.Audio;
using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Qrz;
using BandPulse.Ranking;
using BandPulse.Services;
using BandPulse.Solar;

namespace BandPulse;

public partial class MainWindow : Window
{
    readonly BandPulseEngine _engine = new();
    readonly IAlertPlayer _alerts = new AlertPlayer();
    readonly UpdateCheckService _updater = new();
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _uiRefresh = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer _conditionsRefresh = new() { Interval = TimeSpan.FromMinutes(3) };
    readonly DispatcherTimer _columnSave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DispatcherTimer _windowSave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DispatcherTimer _panelSave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly Dictionary<string, double> _columnBaseWidths = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, BandRowUi> _bandRows = new(StringComparer.OrdinalIgnoreCase);
    readonly ObservableCollection<SpotRow> _spotRows = [];
    ReleaseUpdateInfo? _availableUpdate;
    string? _selectedBand;
    string? _selectedSpotKey;
    string? _sortKey;
    bool _sortDescending;
    Point? _headerPress;
    bool _ready;
    bool _loadingControls;
    bool _uiDirty;
    bool _checkingUpdates;
    bool _downloadingUpdate;
    bool _applyingColumns;
    bool _applyingWindow;
    bool _applyingBreakdown;
    double _normalLeft;
    double _normalTop;
    double _normalWidth = 1440;
    double _normalHeight = 920;
    bool _haveNormalBounds;
    WindowState _seenWindowState = WindowState.Normal;
    bool _refreshing;
    bool _refreshAgain;
    BandView? _lastView;
    string? _statusNote;
    DateTime _statusNoteUntil;
    readonly Dictionary<DataGridColumn, string> _columnKeys = [];
    readonly TaskCompletionSource _startupReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event Action<string, double>? StartupStatus;
    public Task StartupReady => _startupReady.Task;

    public MainWindow()
    {
        InitializeComponent();
        ApplySavedWindowPlacement();
        UnitBox.ItemsSource = new[] { "mi", "km" };
        UnitBox.SelectionChanged += UnitBox_OnSelectionChanged;
        WindowBox.ItemsSource = new[] { "15 min", "30 min", "60 min" };
        ModeBox.ItemsSource = new[] { "All", "FT8", "FT4", "CW", "RTTY", "SSB", "WSPR", "JS8", "PSK" };
        PerspectiveBox.ItemsSource = new[] { "Heard in my area", "Sent from my area", "Both" };
        SourceFilterBox.ItemsSource = new[] { "All", "PSK Reporter", "DX Feeds" };
        SourceFilterBox.SelectedIndex = 0;
        SourceFilterBox.SelectionChanged += (_, _) =>
        {
            if (!_ready) return;
            _sortKey = null;
            _sortDescending = false;
            UpdateSortHeaders();
            RequestRefresh();
        };
        _clock.Tick += (_, _) => UtcClock.Text = DateTime.UtcNow.ToString("HH:mm:ss");
        _clock.Start();
        Opened += async (_, _) =>
        {
            await Dispatcher.UIThread.InvokeAsync(ApplySavedWindowPlacement);
            await StartAsync();
        };
        PositionChanged += (_, _) => NoteWindowChanged();
        Resized += (_, e) =>
        {
            NoteWindowChanged();
            ApplyLiveLayout(e.ClientSize.Width, e.ClientSize.Height);
            Dispatcher.UIThread.Post(() => ApplyLiveLayout(ClientSize.Width, ClientSize.Height));
        };
        SizeChanged += (_, e) => ApplyLiveLayout(e.NewSize.Width, e.NewSize.Height);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
            {
                NoteWindowChanged();
                ApplyLiveLayout(ClientSize.Width, ClientSize.Height);
            }
        };
        Closing += (_, _) => SaveBeforeClose();
        Closed += async (_, _) =>
        {
            _uiRefresh.Stop();
            _conditionsRefresh.Stop();
            _clock.Stop();
            await _engine.DisposeAsync();
        };
        _engine.Changed += () => Dispatcher.UIThread.Post(() =>
        {
            _uiDirty = true;
            if (_ready) UpdateConditions();
        });
        _columnSave.Tick += (_, _) =>
        {
            _columnSave.Stop();
            SaveSpotColumns();
        };
        _windowSave.Tick += (_, _) =>
        {
            _windowSave.Stop();
            SaveWindowPlacement();
        };
        _panelSave.Tick += (_, _) =>
        {
            _panelSave.Stop();
            SaveBreakdownPanelWidth();
        };
        SpotGrid.SizeChanged += (_, _) => StretchLastSpotColumn();
        BreakdownPanel.SizeChanged += (_, _) =>
        {
            StretchLastSpotColumn();
            if (!_ready) return;
            _panelSave.Stop();
            _panelSave.Start();
        };
        _uiRefresh.Tick += (_, _) =>
        {
            if (!_ready || !_uiDirty) return;
            _uiDirty = false;
            RequestRefresh();
        };
        _uiRefresh.Start();
        _conditionsRefresh.Tick += (_, _) =>
        {
            if (_ready) UpdateConditions();
        };
        _conditionsRefresh.Start();
        ConfigureSpotColumns();
        SpotGrid.ItemsSource = _spotRows;
        SpotGrid.SelectionChanged += (_, _) =>
        {
            if (SpotGrid.SelectedItem is SpotRow row)
                _selectedSpotKey = row.Key;
        };
        _engine.Alert += kind => Dispatcher.UIThread.Post(() => _alerts.PlayWanted());
        SpotGrid.LoadingRow += (_, e) =>
        {
            if (e.Row.DataContext is SpotRow row && row.Wanted)
            {
                e.Row.Background = Brush("WantedRowBrush");
                e.Row.FontWeight = FontWeight.SemiBold;
            }
            else
            {
                e.Row.Background = Brushes.Transparent;
                e.Row.FontWeight = FontWeight.Normal;
            }
        };
    }

    async Task StartAsync()
    {
        try
        {
            await _engine.StartAsync(text => ReportStartup(text, text switch
            {
                "Loading settings..." => 0.45,
                "Loading cached spots..." => 0.6,
                "Connecting to sources..." => 0.8,
                _ => 0.7
            }));
            ApplySavedWindowPlacement();
            LoadControls();
            ApplySpotColumns(_engine.Settings.SpotColumns);
            ApplyLogColumnVisibility();
            ApplyLiveLayout(ClientSize.Width, ClientSize.Height);
            StretchLastSpotColumn();
            _ready = true;
            _uiDirty = false;
            RequestRefresh();
            ReportStartup("Ready", 1);
            if (_engine.Settings.CheckForUpdatesOnStartup)
                _ = CheckForUpdatesAfterStartupDelayAsync();
        }
        finally
        {
            _startupReady.TrySetResult();
        }
    }

    public async Task PromptForGridIfNeededAsync()
    {
        if (!Maidenhead.IsValid(_engine.Settings.MyGrid))
            await PromptGridAsync();
    }

    void ReportStartup(string text, double progress) => StartupStatus?.Invoke(text, progress);

    async Task CheckForUpdatesAfterStartupDelayAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            if (!_engine.Settings.CheckForUpdatesOnStartup) return;
            await CheckForUpdatesAsync(userInitiated: false);
        }
        catch
        {
            // Silent on startup — never interrupt operating.
        }
    }

    public async Task CheckForUpdatesAsync(bool userInitiated)
    {
        if (_checkingUpdates || _downloadingUpdate) return;
        _checkingUpdates = true;
        if (userInitiated)
            StatusText.Text = "Checking GitHub Releases…";

        try
        {
            var result = await _updater.CheckLatestAsync(AppInfo.Version);
            if (!result.Ok)
            {
                if (userInitiated)
                    StatusText.Text = result.Message;
                return;
            }

            if (result.UpdateAvailable && result.Release is not null)
            {
                _availableUpdate = result.Release;
                string ver = UpdateCheckService.FormatVersion(result.Release.Version);
                UpdateBadge.Content = $"Update {ver}";
                UpdateBadge.IsVisible = true;
                StatusText.Text = $"Update available: BandPulse {ver} (click Update or Settings → About)";
            }
            else
            {
                _availableUpdate = null;
                UpdateBadge.IsVisible = false;
                if (userInitiated)
                    StatusText.Text = result.Message;
            }
        }
        finally
        {
            _checkingUpdates = false;
        }
    }

    public ReleaseUpdateInfo? AvailableUpdate => _availableUpdate;

    async void UpdateBadge_OnClick(object? sender, RoutedEventArgs e) => await InstallUpdateAsync();

    public async Task InstallUpdateAsync()
    {
        if (_availableUpdate is null || _downloadingUpdate) return;
        var release = _availableUpdate;
        string ver = UpdateCheckService.FormatVersion(release.Version);

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || string.IsNullOrWhiteSpace(release.InstallerUrl))
        {
            OpenExternalUrl(string.IsNullOrWhiteSpace(release.HtmlUrl) ? AppInfo.ReleasesUrl : release.HtmlUrl);
            StatusText.Text = $"Opened BandPulse {ver} release page in browser.";
            return;
        }

        string sizeNote = release.InstallerSizeBytes > 0
            ? $" ({release.InstallerSizeBytes / (1024.0 * 1024.0):0.1} MB)"
            : "";
        bool confirm = await ConfirmAsync(
            $"Download and install Signal DX BandPulse {ver}{sizeNote}?\n\n" +
            $"Current version: {AppInfo.Version}\n" +
            "BandPulse will verify the SHA-256 digest, launch the Windows Setup installer, and close so your settings are preserved.");
        if (!confirm) return;

        _downloadingUpdate = true;
        StatusText.Text = $"Downloading BandPulse {ver}…";
        try
        {
            var progress = new Progress<double>(p =>
            {
                StatusText.Text = $"Downloading BandPulse {ver}… {Math.Clamp(p * 100.0, 0, 100):0}%";
            });
            string installerPath = await _updater.DownloadInstallerAsync(release, progress);
            StatusText.Text = $"Verified {Path.GetFileName(installerPath)} — launching installer…";
            try
            {
                Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                StatusText.Text = "Update canceled at Windows UAC prompt.";
                return;
            }

            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Update failed: {ex.Message}";
            bool fallback = await ConfirmAsync(
                $"Could not complete the automatic update:\n\n{ex.Message}\n\nOpen the GitHub Releases page in your browser instead?");
            if (fallback)
                OpenExternalUrl(string.IsNullOrWhiteSpace(release.HtmlUrl) ? AppInfo.ReleasesUrl : release.HtmlUrl);
        }
        finally
        {
            _downloadingUpdate = false;
        }
    }

    async Task<bool> ConfirmAsync(string message, string title = "Update Signal DX BandPulse")
    {
        var dialog = new Window
        {
            Title = title,
            Width = 520,
            Height = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("BgBrush")
        };
        var yes = new Button { Content = "Yes", MinWidth = 80 };
        var no = new Button { Content = "No", MinWidth = 80 };
        bool accepted = false;
        yes.Click += (_, _) => { accepted = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();
        dialog.Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(16),
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    [DockPanel.DockProperty] = Dock.Bottom,
                    Children = { yes, no }
                },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
            }
        };
        await dialog.ShowDialog(this);
        return accepted;
    }

    static void OpenExternalUrl(string url) => ExternalBrowser.Open(url);

    void LoadControls()
    {
        _loadingControls = true;
        var s = _engine.Settings;
        GridBox.Text = s.MyGrid;
        LoadRadiusControls(s);
        WindowBox.SelectedItem = $"{s.WindowMinutes} min";
        ModeBox.SelectedItem = string.IsNullOrWhiteSpace(s.ModeFilter) ? "All" : s.ModeFilter;
        PerspectiveBox.SelectedIndex = (int)s.Perspective;
        NeededOnlyBox.IsChecked = s.NeededOnly;
        NeededOnlyBox.IsVisible = _engine.Log.HasLog;
        _loadingControls = false;
    }

    async Task PromptGridAsync()
    {
        var dialog = new SetupWindow();
        var result = await dialog.ShowDialog<AppSettings?>(this);
        if (result is null) return;
        _engine.Settings.MyGrid = result.MyGrid;
        _engine.Settings.MyCall = result.MyCall;
        _engine.Settings.DistanceUnit = result.DistanceUnit;
        _engine.Settings.RadiusMiles = result.RadiusMiles;
        await _engine.ApplySettingsAsync(_engine.Settings);
        LoadControls();
    }

    async void Apply_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = _engine.Settings;
        string grid = (GridBox.Text ?? "").Trim().ToUpperInvariant();
        if (!Maidenhead.IsValid(grid))
        {
            StatusText.Text = "Enter a 4, 6, or 8 character Maidenhead grid.";
            return;
        }
        s.MyGrid = grid;
        s.DistanceUnit = DistanceUnits.Normalize(UnitBox.SelectedItem?.ToString());
        if (int.TryParse(RadiusBox.SelectedItem?.ToString(), out int radius))
            s.RadiusMiles = DistanceUnits.RadiusMilesFromChoice(radius, s.DistanceUnit);
        if (TryParseTimeChoice(WindowBox.SelectedItem?.ToString(), out int window)) s.WindowMinutes = window;
        s.ModeFilter = ModeBox.SelectedItem?.ToString() ?? "All";
        s.Perspective = (AreaPerspective)Math.Max(0, PerspectiveBox.SelectedIndex);
        s.NeededOnly = NeededOnlyBox.IsChecked == true;
        await _engine.ApplySettingsAsync(s);
        Refresh();
    }

    async void Settings_OnClick(object? sender, RoutedEventArgs e)
    {
        var win = new SettingsWindow(_engine, this);
        await win.ShowDialog(this);
        ThemeService.Apply(_engine.Settings.UiTheme);
        LoadControls();
        ApplyLogColumnVisibility();
        Refresh();
    }

    async void Log_OnClick(object? sender, RoutedEventArgs e)
    {
        var win = new LogWindow(_engine, this);
        await win.ShowDialog(this);
        ApplyLogColumnVisibility();
        LoadControls();
        Refresh();
    }

    public void NoteLogChanged(string message)
    {
        _statusNote = message;
        _statusNoteUntil = DateTime.UtcNow.AddSeconds(12);
        ApplyLogColumnVisibility();
        LoadControls();
        Refresh();
        StatusText.Text = message;
    }

    public Task<bool> ConfirmClearLogAsync() =>
        ConfirmAsync(
            "Clear the imported log? BandPulse will forget the imported records. Your original ADIF file is not changed.",
            "Clear imported log");

    void Howto_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TryOpenBundledDoc("BandPulse-HOWTO.pdf") || TryOpenBundledDoc("HOWTO.md"))
        {
            StatusText.Text = "Opened how-to guide";
            return;
        }
        StatusText.Text = "How-to guide was not found next to the program.";
    }

    static bool TryOpenBundledDoc(string fileName)
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "Docs", fileName),
            Path.Combine(baseDir, fileName)
        ];
        foreach (string path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    void Refresh() => RequestRefresh();

    async void RequestRefresh()
    {
        if (!_ready) return;
        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                string? band = _selectedBand;
                string sourceFilter = SourceFilterBox.SelectedItem?.ToString() ?? "All";
                var view = await Task.Run(() => _engine.BuildView(band, sourceFilter));
                ApplyView(view);
            }
            while (_refreshAgain);
        }
        finally
        {
            _refreshing = false;
        }
    }

    void ApplyView(BandView view)
    {
        _lastView = view;
        var ranks = view.Ranks;
        double bandScroll = BandScroll.Offset.Y;
        SyncBandRows(ranks);
        BandScroll.Offset = new Vector(BandScroll.Offset.X, bandScroll);

        _selectedBand = view.SelectedBand;
        ShowDetail(view);

        UpdateConditions();

        string status = $"{_engine.LoadState}  ·  {_engine.Settings.MyGrid}  ·  {DistanceUnits.FormatRadius(_engine.Settings.RadiusMiles, _engine.Settings.DistanceUnit)}  ·  {view.Enriched.Count} spots";
        if (_statusNote is not null && DateTime.UtcNow < _statusNoteUntil)
            status = _statusNote;
        else
            _statusNote = null;
        if (StatusText.Text != status) StatusText.Text = status;

        string sources = string.Join("   ", _engine.Statuses.Select(s =>
            string.IsNullOrWhiteSpace(s.Detail) ? $"{s.Name}: {s.State}" : $"{s.Name}: {s.State} ({s.Detail})"));
        if (SourceText.Text != sources)
        {
            SourceText.Text = sources;
            ToolTip.SetTip(SourceText, sources);
        }
        if (_statusNote is null && !string.IsNullOrWhiteSpace(view.DxNote) && StatusText.Text != status + "  ·  " + view.DxNote)
            StatusText.Text = status + "  ·  " + view.DxNote;
        NeededOnlyBox.IsVisible = _engine.Log.HasLog;
    }

    void UpdateConditions()
    {
        bool noaa = _engine.Settings.NoaaEnabled;
        double? k = noaa ? _engine.Solar.KIndex : null;
        double? sfi = noaa ? _engine.Solar.SolarFlux : null;
        bool waiting = noaa && _engine.Solar.LastCheckedUtc is null && !_engine.Solar.HasReading;

        if (!noaa)
        {
            KText.Text = "";
            SfiText.Text = "";
            KText.IsVisible = false;
            SfiText.IsVisible = false;
        }
        else
        {
            KText.IsVisible = true;
            SfiText.IsVisible = true;
            if (waiting)
            {
                KText.Text = "K …";
                SfiText.Text = "SFI …";
                PaintCondition(KText, ConditionTone.Waiting, SolarTip("K index", "waiting", null));
                PaintCondition(SfiText, ConditionTone.Waiting, SolarTip("SFI", "waiting", null));
            }
            else
            {
                KText.Text = k is null ? "K —" : $"K {k:0.0}";
                SfiText.Text = sfi is null ? "SFI —" : $"SFI {sfi:0}";
                PaintCondition(KText, SolarConditions.KTone(k),
                    k is null ? SolarTip("K index", "unavailable", _engine.Solar.KObservedUtc)
                              : SolarTip("K index", SolarConditions.KWord(k), _engine.Solar.KObservedUtc));
                PaintCondition(SfiText, SolarConditions.SfiTone(sfi),
                    sfi is null ? SolarTip("SFI", "unavailable", _engine.Solar.SfiObservedUtc)
                                : SolarTip("SFI", SolarConditions.SfiWord(sfi), _engine.Solar.SfiObservedUtc));
            }
        }

        var local = LocalConditions.Estimate(_engine.Settings.MyGrid, DateTime.UtcNow, sfi, k);
        if (local is null)
        {
            SunStateText.Text = "";
            SetEstimate(EstLowText, "80–40", BandOutlook.Waiting, "Enter a valid grid to estimate local conditions.");
            SetEstimate(EstMidText, "30–20", BandOutlook.Waiting, "Enter a valid grid to estimate local conditions.");
            SetEstimate(EstHighText, "17–15", BandOutlook.Waiting, "Enter a valid grid to estimate local conditions.");
            SetEstimate(EstTopText, "12–10", BandOutlook.Waiting, "Enter a valid grid to estimate local conditions.");
            return;
        }

        string rise = local.SunriseUtc is null ? "—" : local.SunriseUtc.Value.ToString("HH:mm");
        string set = local.SunsetUtc is null ? "—" : local.SunsetUtc.Value.ToString("HH:mm");
        SunStateText.Text = $"{local.StateWord}   rise {rise}   set {set} UTC";
        ToolTip.SetTip(SunStateText, $"Sun elevation {local.SunElevationDeg:0.0}° at {_engine.Settings.MyGrid}. Sunrise and sunset are UTC for this grid.");

        string solarNote = sfi is null || k is null
            ? "Waiting for NOAA SFI and K index."
            : $"Estimate from SFI {sfi:0}, K {k:0.0}, sun elevation {local.SunElevationDeg:0.0}°, and geomagnetic latitude {local.GeomagneticLatitude:0}°.";
        SetEstimate(EstLowText, "80–40", local.LowBands, $"80–40m {LocalConditions.Word(local.LowBands)}. {solarNote}");
        SetEstimate(EstMidText, "30–20", local.MidBands, $"30–20m {LocalConditions.Word(local.MidBands)}. {solarNote}");
        SetEstimate(EstHighText, "17–15", local.HighBands, $"17–15m {LocalConditions.Word(local.HighBands)}. {solarNote}");
        SetEstimate(EstTopText, "12–10", local.TopBands, $"12–10m {LocalConditions.Word(local.TopBands)}. {solarNote}");
    }

    void SetEstimate(TextBlock block, string label, BandOutlook outlook, string tip)
    {
        block.Text = $"{label} {LocalConditions.Word(outlook)}";
        PaintCondition(block, LocalConditions.Tone(outlook), tip);
    }

    string SolarTip(string name, string word, DateTime? observedUtc)
    {
        string observed = observedUtc is DateTime stamp
            ? stamp.ToUniversalTime().ToString("yyyy-MM-dd HH:mm") + " UTC"
            : "unknown";
        string checkedAt = _engine.Solar.LastCheckedUtc is DateTime check
            ? check.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss") + " UTC"
            : "not yet";
        return $"{name} {word}. NOAA observation {observed}. Last checked {checkedAt}.";
    }

    static void PaintCondition(TextBlock block, ConditionTone tone, string tip)
    {
        block.Foreground = Brush(tone switch
        {
            ConditionTone.Good => "GoodBrush",
            ConditionTone.Fair => "CqBrush",
            ConditionTone.Poor => "WantedBrush",
            _ => "MutedBrush"
        });
        ToolTip.SetTip(block, tip);
    }

    void SyncBandRows(IReadOnlyList<BandRank> ranks)
    {
        if (ranks.Count == 0)
        {
            if (BandList.Children.Count != 1 || BandList.Children[0] is not TextBlock)
            {
                BandList.Children.Clear();
                _bandRows.Clear();
                BandList.Children.Add(new TextBlock
                {
                    Text = EmptyMessage(),
                    Foreground = Brush("MutedBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else if (BandList.Children[0] is TextBlock empty)
            {
                empty.Text = EmptyMessage();
            }
            return;
        }

        if (BandList.Children.Count > 0 && BandList.Children[0] is TextBlock)
        {
            BandList.Children.Clear();
            _bandRows.Clear();
        }

        var keep = new HashSet<string>(ranks.Select(r => r.Band), StringComparer.OrdinalIgnoreCase);
        foreach (string stale in _bandRows.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            BandList.Children.Remove(_bandRows[stale].Root);
            _bandRows.Remove(stale);
        }

        for (int i = 0; i < ranks.Count; i++)
        {
            var rank = ranks[i];
            if (!_bandRows.TryGetValue(rank.Band, out var row))
            {
                row = CreateBandRow(rank.Band);
                _bandRows[rank.Band] = row;
            }
            UpdateBandRow(row, rank);
            int current = BandList.Children.IndexOf(row.Root);
            if (current != i)
            {
                if (current >= 0) BandList.Children.RemoveAt(current);
                BandList.Children.Insert(i, row.Root);
            }
        }
    }

    string EmptyMessage()
    {
        if (!Maidenhead.IsValid(_engine.Settings.MyGrid))
            return "Set your home grid to start watching band activity.";
        return _engine.LoadState switch
        {
            "Connecting" => "Connecting to live sources…",
            "Catching up" => "Catching up with live spots…",
            "Reconnecting" => "Reconnecting to live sources…",
            "Offline" => "Sources are offline. BandPulse will keep trying.",
            _ => "No spots in this window yet. Ranking fills in as reports arrive."
        };
    }

    BandRowUi CreateBandRow(string band)
    {
        var title = new TextBlock
        {
            FontFamily = UiFont(),
            FontWeight = FontWeight.Bold,
            Width = 90
        };
        var stats = new TextBlock
        {
            FontFamily = UiFont(),
            Foreground = Brush("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var distance = new TextBlock
        {
            FontFamily = UiFont(),
            Foreground = Brush("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        ToolTip.SetTip(distance, "Median and farthest distance from your grid to the stations on this band");
        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 1,
            Height = 10,
            Margin = new Thickness(0, 4, 0, 0)
        };
        ToolTip.SetTip(bar, "Unique stations relative to the top band");
        var panel = new StackPanel();
        var head = new DockPanel();
        head.Children.Add(title);
        var statsRow = new StackPanel { Orientation = Orientation.Horizontal };
        statsRow.Children.Add(stats);
        statsRow.Children.Add(distance);
        head.Children.Add(statsRow);
        panel.Children.Add(head);
        panel.Children.Add(bar);
        var border = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Child = panel,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        border.PointerPressed += (_, _) =>
        {
            _selectedBand = band;
            if (_lastView is not null)
            {
                foreach (var rank in _lastView.Ranks)
                {
                    if (_bandRows.TryGetValue(rank.Band, out var existing))
                        UpdateBandRow(existing, rank);
                }
            }
            RequestRefresh();
        };
        return new BandRowUi(border, title, stats, distance, bar);
    }

    void UpdateBandRow(BandRowUi row, BandRank rank)
    {
        string unit = DistanceUnits.Normalize(_engine.Settings.DistanceUnit);
        row.Title.Text = rank.IsTop ? $"{rank.Band}   TOP" : rank.Band;
        row.Title.Foreground = rank.IsTop ? Brush("CqBrush") : Brush("AccentBrush");
        row.Stats.Text = $"{rank.UniqueStations:N0} stn    {rank.SpotCount:N0} spots    SNR {Fmt(rank.TypicalSnr)}    {rank.Trend}" +
                         (rank.DxFeedCount > 0 ? $"    DX Feeds {rank.DxFeedCount:N0}" : "") +
                         (_engine.Log.HasLog ? $"    needed {rank.NeededCountries:N0}" : "");
        row.Distance.Text = $"dist {FmtDist(rank.TypicalMiles)}/{FmtDist(rank.MaxMiles)} {unit}";
        bool selected = rank.Band.Equals(_selectedBand, StringComparison.OrdinalIgnoreCase);
        row.Bar.Value = rank.BarFraction;
        row.Bar.Foreground = Brush(selected ? "SelectedBarBrush" : "AccentBrush");
        row.Root.Background = Brush(selected ? "SelectedBrush" : rank.IsTop ? "PanelAltBrush" : "FieldBrush");
        row.Root.BorderBrush = Brush(selected ? "SelectedBarBrush" : "BorderBrush");
    }

    void ConfigureSpotColumns()
    {
        string[] keys = ["Utc", "Call", "Grid", "Flag", "Snr", "Miles", "Bearing", "Mode", "Source", "Log"];
        for (int i = 0; i < SpotGrid.Columns.Count && i < keys.Length; i++)
        {
            var column = SpotGrid.Columns[i];
            _columnKeys[column] = keys[i];
            _columnBaseWidths[keys[i]] = column.Width.IsAbsolute ? column.Width.Value : SpotColumnLayout.DefaultWidth(keys[i]);
            column.CanUserResize = true;
            column.CanUserReorder = true;
            column.MinWidth = SpotColumnLayout.MinWidth;
            column.PropertyChanged += SpotColumn_OnPropertyChanged;
            if (keys[i] == "Log")
            {
                var header = new TextBlock { Text = "Log" };
                ToolTip.SetTip(header, "Shows worked, new band, new grid, or new country after an ADIF log is imported. Hidden until a log is imported.");
                column.Header = header;
            }
        }
        SpotGrid.AddHandler(ContextRequestedEvent, SpotGrid_OnContextRequested, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        SpotGrid.AddHandler(PointerPressedEvent, SpotGrid_OnHeaderPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        SpotGrid.AddHandler(PointerReleasedEvent, SpotGrid_OnHeaderReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    void SpotColumn_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_applyingColumns || !_ready) return;
        if (e.Property.Name is not ("Width" or "IsVisible" or "DisplayIndex"))
            return;
        if (e.Property.Name == "Width" && sender is DataGridColumn resized &&
            _columnKeys.TryGetValue(resized, out string? resizedKey) &&
            resized.Width.IsAbsolute)
        {
            _columnBaseWidths[resizedKey] = SafeColumnWidth(resizedKey, resized.Width.Value);
        }
        QueueSaveSpotColumns();
        StretchLastSpotColumn();
    }

    void ApplySpotColumns(IEnumerable<SpotColumnSetting>? saved)
    {
        var layout = SpotColumnLayout.Normalize(saved);
        _applyingColumns = true;
        try
        {
            foreach (var setting in layout)
            {
                var column = ColumnFor(setting.Key);
                if (column is null) continue;
                double width = SafeColumnWidth(setting.Key, setting.Width);
                column.Width = new DataGridLength(width);
                column.IsVisible = setting.Visible;
                _columnBaseWidths[setting.Key] = width;
            }
            foreach (var setting in layout)
            {
                var column = ColumnFor(setting.Key);
                if (column is null) continue;
                column.DisplayIndex = Math.Clamp(setting.Order, 0, SpotGrid.Columns.Count - 1);
            }
        }
        finally
        {
            _applyingColumns = false;
        }
        StretchLastSpotColumn();
    }

    void QueueSaveSpotColumns()
    {
        if (!_ready || _applyingColumns) return;
        _columnSave.Stop();
        _columnSave.Start();
    }

    void FlushSpotColumns()
    {
        _columnSave.Stop();
        if (_ready) SaveSpotColumns();
    }

    void SaveSpotColumns()
    {
        CaptureWindowPlacementIntoSettings();
        _engine.Settings.SpotColumns = CaptureSpotColumns();
        _engine.SaveSettings();
    }

    void ApplySavedWindowPlacement()
    {
        var settings = _ready ? _engine.Settings : new SettingsStore().Load();
        var screens = CurrentScreens();
        WindowPlacement? saved = null;
        if (settings.WindowLeft is double left && settings.WindowTop is double top &&
            settings.WindowWidth is double width && settings.WindowHeight is double height)
        {
            double scale = CurrentScale();
            saved = new WindowPlacement
            {
                Left = left,
                Top = top,
                Width = width * scale,
                Height = height * scale,
                Maximized = settings.WindowMaximized
            };
        }

        double fitScale = CurrentScale();
        var fitted = WindowPlacementGuard.Fit(saved, screens, 1440 * fitScale, 920 * fitScale, MinWidth * fitScale, MinHeight * fitScale);
        _applyingWindow = true;
        try
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowState = WindowState.Normal;
            Width = fitted.Width / fitScale;
            Height = fitted.Height / fitScale;
            var point = new PixelPoint((int)Math.Round(fitted.Left), (int)Math.Round(fitted.Top));
            Position = point;
            _normalLeft = point.X;
            _normalTop = point.Y;
            _normalWidth = Width;
            _normalHeight = Height;
            _haveNormalBounds = true;
            if (fitted.Maximized)
                WindowState = WindowState.Maximized;
            _seenWindowState = WindowState;
        }
        finally
        {
            _applyingWindow = false;
        }
    }

    void NoteWindowChanged()
    {
        if (_applyingWindow) return;
        bool leftMaximized = _seenWindowState == WindowState.Maximized && WindowState == WindowState.Normal;
        _seenWindowState = WindowState;
        if (leftMaximized && _haveNormalBounds)
        {
            _applyingWindow = true;
            try
            {
                Position = new PixelPoint((int)Math.Round(_normalLeft), (int)Math.Round(_normalTop));
                Width = _normalWidth;
                Height = _normalHeight;
            }
            finally
            {
                _applyingWindow = false;
            }
        }
        else
        {
            RememberNormalBounds();
        }
        if (!_ready) return;
        CaptureWindowPlacementIntoSettings();
        _windowSave.Stop();
        _windowSave.Start();
    }

    void FlushWindowPlacement()
    {
        _windowSave.Stop();
        if (_ready) SaveWindowPlacement();
    }

    void SaveWindowPlacement()
    {
        if (!_ready) return;
        CaptureWindowPlacementIntoSettings();
        _engine.SaveSettings();
    }

    void RememberNormalBounds()
    {
        if (WindowState != WindowState.Normal) return;
        if (Width < MinWidth || Height < MinHeight) return;
        if (FillsAScreen() || IsMaximizedFrame()) return;
        _normalLeft = Position.X;
        _normalTop = Position.Y;
        _normalWidth = Width;
        _normalHeight = Height;
        _haveNormalBounds = true;
    }

    bool FillsAScreen()
    {
        double scale = CurrentScale();
        double widthPx = Width * scale;
        double heightPx = Height * scale;
        foreach (var screen in CurrentScreens())
        {
            if (widthPx >= screen.Width * 0.9 && heightPx >= screen.Height * 0.9)
                return true;
        }
        return false;
    }

    bool IsMaximizedFrame()
    {
        foreach (var screen in CurrentScreens())
        {
            bool overhang = Position.X < screen.X - 1 || Position.Y < screen.Y - 1;
            bool nearEdge = Position.X > screen.X - 32 && Position.Y > screen.Y - 32;
            if (overhang && nearEdge)
                return true;
        }
        return false;
    }

    void CaptureWindowPlacementIntoSettings()
    {
        RememberNormalBounds();
        if (!_haveNormalBounds) return;
        _engine.Settings.WindowLeft = _normalLeft;
        _engine.Settings.WindowTop = _normalTop;
        _engine.Settings.WindowWidth = _normalWidth;
        _engine.Settings.WindowHeight = _normalHeight;
        _engine.Settings.WindowMaximized = WindowState == WindowState.Maximized;
    }

    List<ScreenRect> CurrentScreens()
    {
        var screens = new List<ScreenRect>();
        var all = Screens?.All;
        if (all is null || all.Count == 0)
            return screens;

        var primary = Screens?.Primary;
        if (primary is not null)
            screens.Add(ToRect(primary.WorkingArea));
        foreach (var screen in all)
        {
            if (primary is not null && screen.Equals(primary)) continue;
            screens.Add(ToRect(screen.WorkingArea));
        }
        return screens;
    }

    double CurrentScale()
    {
        try
        {
            var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
            double scale = screen?.Scaling ?? 1;
            return scale <= 0 || double.IsNaN(scale) ? 1 : scale;
        }
        catch (ObjectDisposedException)
        {
            return 1;
        }
    }

    void SaveBeforeClose()
    {
        try
        {
            FlushSpotColumns();
            FlushWindowPlacement();
            FlushBreakdownPanelWidth();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "SaveBeforeClose");
        }
    }

    static ScreenRect ToRect(PixelRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    void ApplyLogColumnVisibility()
    {
        var column = ColumnFor("Log");
        if (column is null) return;
        _applyingColumns = true;
        try
        {
            if (!_engine.Log.HasLog)
                column.IsVisible = false;
            else
                column.IsVisible = _engine.Settings.LogColumnVisible ?? true;
        }
        finally
        {
            _applyingColumns = false;
        }
        StretchLastSpotColumn();
    }

    List<SpotColumnSetting> CaptureSpotColumns()
    {
        var captured = new List<SpotColumnSetting>();
        foreach (var column in SpotGrid.Columns)
        {
            if (!_columnKeys.TryGetValue(column, out string? key)) continue;
            double width = SafeColumnWidth(key, _columnBaseWidths.TryGetValue(key, out double baseWidth)
                ? baseWidth
                : column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth);
            bool visible = column.IsVisible;
            if (key == "Log" && !_engine.Log.HasLog)
                visible = _engine.Settings.LogColumnVisible ?? true;
            captured.Add(new SpotColumnSetting
            {
                Key = key,
                Width = width,
                Order = column.DisplayIndex,
                Visible = visible
            });
        }
        return SpotColumnLayout.Normalize(captured);
    }

    void SpotGrid_OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Source is not Visual visual) return;
        if (visual is not DataGridColumnHeader && visual.FindAncestorOfType<DataGridColumnHeader>() is null)
        {
            var row = visual.FindAncestorOfType<DataGridRow>();
            if (row?.DataContext is SpotRow spot)
            {
                ShowSpotMenu(spot);
                e.Handled = true;
            }
            return;
        }

        var headerVisual = visual as DataGridColumnHeader ?? visual.FindAncestorOfType<DataGridColumnHeader>();
        var clicked = ColumnFromHeader(headerVisual);
        var menu = new ContextMenu();
        if (clicked is not null && _columnKeys.TryGetValue(clicked, out string? clickedKey))
        {
            var left = new MenuItem { Header = "Move left", IsEnabled = CanMoveColumn(clicked, -1) };
            var right = new MenuItem { Header = "Move right", IsEnabled = CanMoveColumn(clicked, 1) };
            left.Click += (_, _) => MoveSpotColumn(clickedKey, -1);
            right.Click += (_, _) => MoveSpotColumn(clickedKey, 1);
            menu.Items.Add(left);
            menu.Items.Add(right);
            menu.Items.Add(new Separator());
        }
        foreach (var setting in CaptureSpotColumns())
        {
            var column = ColumnFor(setting.Key);
            if (column is null) continue;
            string header = column.Header as string ?? (column.Header as TextBlock)?.Text ?? setting.Key;
            if (setting.Key == "Miles") header = "Distance";
            if (setting.Key == "Log" && !_engine.Log.HasLog) continue;
            var item = new MenuItem
            {
                Header = header,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = column.IsVisible,
                StaysOpenOnClick = true
            };
            string key = setting.Key;
            item.Click += (_, _) => ToggleSpotColumn(key, item.IsChecked == true);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = "Reset columns" };
        reset.Click += (_, _) =>
        {
            ApplySpotColumns(null);
            _engine.Settings.LogColumnVisible = null;
            ApplyLogColumnVisibility();
            StretchLastSpotColumn();
            FlushSpotColumns();
        };
        menu.Items.Add(reset);
        // Avalonia only opens a context menu on the control it is attached to.
        if (headerVisual is not null)
        {
            headerVisual.ContextMenu = menu;
            menu.Open(headerVisual);
        }
        else
        {
            SpotGrid.ContextMenu = menu;
            menu.Open(SpotGrid);
        }
        e.Handled = true;
    }

    DataGridColumn? ColumnFromHeader(DataGridColumnHeader? header)
    {
        if (header is null) return null;
        string text = header.Content as string ?? (header.Content as TextBlock)?.Text ?? header.Content?.ToString() ?? "";
        foreach (var column in SpotGrid.Columns)
        {
            string headerText = column.Header as string ?? (column.Header as TextBlock)?.Text ?? "";
            if (headerText.Length > 0 && headerText.Equals(text, StringComparison.OrdinalIgnoreCase))
                return column;
            if (_columnKeys.TryGetValue(column, out string? key) && key.Equals("Miles", StringComparison.OrdinalIgnoreCase) &&
                (text.Equals("mi", StringComparison.OrdinalIgnoreCase) || text.Equals("km", StringComparison.OrdinalIgnoreCase)))
                return column;
        }
        return null;
    }

    bool CanMoveColumn(DataGridColumn column, int delta) => NeighborVisibleColumn(column, delta) is not null;

    DataGridColumn? NeighborVisibleColumn(DataGridColumn column, int delta)
    {
        var visible = SpotGrid.Columns.Where(c => c.IsVisible).OrderBy(c => c.DisplayIndex).ToList();
        int index = visible.IndexOf(column);
        int next = index + delta;
        if (index < 0 || next < 0 || next >= visible.Count) return null;
        return visible[next];
    }

    void MoveSpotColumn(string key, int delta)
    {
        var column = ColumnFor(key);
        var neighbor = column is null ? null : NeighborVisibleColumn(column, delta);
        if (column is null || neighbor is null) return;
        column.DisplayIndex = neighbor.DisplayIndex;
        QueueSaveSpotColumns();
        StretchLastSpotColumn();
    }

    void ToggleSpotColumn(string key, bool visible)
    {
        var column = ColumnFor(key);
        if (column is null) return;
        if (!visible && SpotGrid.Columns.Count(c => c.IsVisible && c != column) == 0)
            return;
        column.IsVisible = visible;
        if (key == "Log" && _engine.Log.HasLog)
            _engine.Settings.LogColumnVisible = visible;
        QueueSaveSpotColumns();
        StretchLastSpotColumn();
    }

    DataGridColumn? ColumnFor(string key)
    {
        foreach (var pair in _columnKeys)
        {
            if (pair.Value.Equals(key, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        }
        return null;
    }

    void ShowDetail(BandView view)
    {
        string? band = view.SelectedBand;
        if (string.IsNullOrWhiteSpace(band))
        {
            _spotRows.Clear();
            ShowBreakdown(null);
            return;
        }

        DetailTitle.Text = view.DetailTotal > view.Detail.Count
            ? $"{band} SPOTS  ·  showing {view.Detail.Count} of {view.DetailTotal}"
            : $"{band} SPOTS";
        var detail = view.Detail;
        var next = detail.Select(s => new SpotRow
        {
            Key = $"{s.Spot.Id}|{s.DisplayCall}|{s.Spot.Utc:O}",
            Utc = s.Spot.Utc,
            UtcText = s.Spot.Utc.ToString("HH:mm:ss"),
            Call = s.DisplayCall + (s.Approximate ? " ~" : ""),
            Grid = s.DisplayGrid,
            Flag = FlagImages.Get(s.FlagKey),
            Country = CountryDisplay.Name(s.Country, s.State),
            CountryTip = CountryDisplay.Name(s.Country, s.State),
            Snr = s.Spot.SnrDb?.ToString() ?? "",
            SnrValue = s.Spot.SnrDb,
            Miles = DistanceUnits.FormatDistance(s.DistanceMiles, _engine.Settings.DistanceUnit),
            MilesValue = s.DistanceMiles,
            Bearing = s.BearingDegrees is double b ? Math.Round(b).ToString() : "",
            BearingValue = s.BearingDegrees,
            Mode = s.Spot.Mode,
            Source = s.Spot.SourceName,
            LogMark = _engine.Log.HasLog ? s.LogMark : "",
            Wanted = s.IsWanted
        }).ToList();

        var scroll = SpotGrid.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        Vector offset = scroll?.Offset ?? default;
        string? selected = _selectedSpotKey ?? (SpotGrid.SelectedItem as SpotRow)?.Key;

        SyncSpotRows(SortSpotRows(next));

        if (!string.IsNullOrWhiteSpace(selected))
        {
            var match = _spotRows.FirstOrDefault(r => r.Key == selected);
            if (match is not null) SpotGrid.SelectedItem = match;
        }
        if (scroll is not null)
            scroll.Offset = offset;

        ShowBreakdown(detail);
        StretchLastSpotColumn();
    }

    void ShowBreakdown(IReadOnlyList<EnrichedSpot>? detail)
    {
        if (detail is null || detail.Count == 0)
        {
            BreakdownText.Text = "";
            return;
        }

        var continents = detail.GroupBy(s => s.Continent ?? "?")
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key}: {g.Count()}");
        var dirs = detail.Where(s => s.BearingDegrees is not null)
            .GroupBy(s => Maidenhead.CompassPoint(s.BearingDegrees!.Value))
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key}: {g.Count()}");
        string breakdown = "Continents\n" + string.Join("\n", continents) + "\n\nDirections\n" + string.Join("\n", dirs);
        if (BreakdownText.Text != breakdown) BreakdownText.Text = breakdown;
    }

    void DetailsToggle_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_applyingBreakdown || !_ready) return;
        _engine.Settings.BreakdownPanelOpen = DetailsToggle.IsChecked == true;
        _engine.SaveSettings();
        ApplyBreakdownLayout();
        StretchLastSpotColumn();
    }

    void ApplyLiveLayout(double width, double height)
    {
        ApplyBreakdownLayout(width);
        ApplyMainRowSplit(height);
        ApplyStatusWidths(width);
    }

    void ApplyBreakdownLayout(double? widthOverride = null)
    {
        double windowWidth = widthOverride is > 0 ? widthOverride.Value : (ClientSize.Width > 0 ? ClientSize.Width : (Bounds.Width > 0 ? Bounds.Width : Width));
        bool open = BreakdownPanelLayout.IsOpen(_engine.Settings.BreakdownPanelOpen, windowWidth);
        double width = BreakdownPanelLayout.ClampWidth(_engine.Settings.BreakdownPanelWidth);
        _applyingBreakdown = true;
        try
        {
            DetailsToggle.IsChecked = open;
            BreakdownPanel.IsVisible = open;
            BreakdownSplitter.IsVisible = open;
            DetailSplitGrid.ColumnDefinitions[1].Width = new GridLength(open ? 4 : 0);
            DetailSplitGrid.ColumnDefinitions[2].Width = new GridLength(open ? width : 0);
        }
        finally
        {
            _applyingBreakdown = false;
        }
    }

    void ApplyStatusWidths(double? widthOverride = null)
    {
        double width = widthOverride is > 0 ? widthOverride.Value : (ClientSize.Width > 0 ? ClientSize.Width : (Bounds.Width > 0 ? Bounds.Width : Width));
        double half = Math.Max(140, (width - 36) / 2);
        StatusText.MaxWidth = half;
        SourceText.MaxWidth = half;
    }

    void ApplyMainRowSplit(double? heightOverride = null)
    {
        double height = heightOverride is > 0 ? heightOverride.Value : (ClientSize.Height > 0 ? ClientSize.Height : (Bounds.Height > 0 ? Bounds.Height : Height));
        bool preferSpots = BreakdownPanelLayout.PreferSpotsHeight(height);
        MainSplitGrid.RowDefinitions[0].Height = new GridLength(preferSpots ? 1.15 : 2, GridUnitType.Star);
        MainSplitGrid.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);
    }

    void FlushBreakdownPanelWidth()
    {
        _panelSave.Stop();
        if (_ready) SaveBreakdownPanelWidth();
    }

    void SaveBreakdownPanelWidth()
    {
        if (!_ready || !BreakdownPanel.IsVisible) return;
        double width = BreakdownPanel.Bounds.Width;
        if (width < BreakdownPanelLayout.MinWidth || width > BreakdownPanelLayout.MaxWidth) return;
        _engine.Settings.BreakdownPanelWidth = Math.Round(width);
        _engine.SaveSettings();
    }

    static double SafeColumnWidth(string key, double width)
    {
        if (double.IsNaN(width) || double.IsInfinity(width) || width < SpotColumnLayout.MinWidth)
            return SpotColumnLayout.DefaultWidth(key);
        return Math.Min(width, SpotColumnLayout.MaxWidth);
    }

    void StretchLastSpotColumn()
    {
        if (SpotGrid.Bounds.Width < 40) return;
        var visible = SpotGrid.Columns
            .Where(c => c.IsVisible)
            .OrderBy(c => c.DisplayIndex)
            .ToList();
        if (visible.Count == 0) return;

        _applyingColumns = true;
        try
        {
            foreach (var column in visible)
            {
                if (!_columnKeys.TryGetValue(column, out string? key)) continue;
                double baseWidth = SafeColumnWidth(key, _columnBaseWidths.TryGetValue(key, out double saved)
                    ? saved
                    : column.Width.IsAbsolute ? column.Width.Value : SpotColumnLayout.DefaultWidth(key));
                column.Width = new DataGridLength(baseWidth);
            }

            var last = visible[^1];
            if (!_columnKeys.TryGetValue(last, out string? lastKey)) return;
            double lastBase = SafeColumnWidth(lastKey, _columnBaseWidths.TryGetValue(lastKey, out double savedLast)
                ? savedLast
                : last.Width.IsAbsolute ? last.Width.Value : SpotColumnLayout.DefaultWidth(lastKey));
            double otherWidth = visible.Take(visible.Count - 1).Sum(column =>
                column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth);
            double stretched = SpotColumnLayout.StretchedWidth(lastBase, otherWidth, SpotGrid.Bounds.Width);
            last.MinWidth = SpotColumnLayout.MinWidth;
            last.Width = new DataGridLength(SafeColumnWidth(lastKey, stretched));
        }
        finally
        {
            _applyingColumns = false;
        }
    }

    void SyncSpotRows(List<SpotRow> next)
    {
        // Rebuild in the requested order. All defaults to the mixed feed order.
        // A header sort is reapplied on each refresh and cleared by the next click.
        _spotRows.Clear();
        foreach (var row in next)
            _spotRows.Add(row);
    }

    List<SpotRow> SortSpotRows(List<SpotRow> rows) =>
        SpotTableSort.Apply(rows, _sortKey, _sortDescending, SortValue);

    IComparable? SortValue(SpotRow row) => _sortKey switch
    {
        "Utc" => row.Utc,
        "Call" => row.Call,
        "Grid" => row.Grid,
        "Flag" => row.Country,
        "Snr" => row.SnrValue,
        "Miles" => row.MilesValue,
        "Bearing" => row.BearingValue,
        "Mode" => row.Mode,
        "Source" => row.Source,
        "Log" => row.LogMark,
        _ => null
    };

    void SpotGrid_OnHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && HeaderFrom(visual) is not null)
            _headerPress = e.GetPosition(SpotGrid);
    }

    void SpotGrid_OnHeaderReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_headerPress is not Point start || e.Source is not Visual visual) return;
        _headerPress = null;
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var header = HeaderFrom(visual);
        if (header is null) return;
        var end = e.GetPosition(SpotGrid);
        if (Math.Abs(end.X - start.X) > 4 || Math.Abs(end.Y - start.Y) > 4) return;
        var column = ColumnFromHeader(header);
        if (column is null || !_columnKeys.TryGetValue(column, out string? key)) return;
        (_sortKey, _sortDescending) = SpotTableSort.Next(_sortKey, _sortDescending, key);
        UpdateSortHeaders();
        if (_lastView is not null) ShowDetail(_lastView);
    }

    static DataGridColumnHeader? HeaderFrom(Visual visual) =>
        visual as DataGridColumnHeader ?? visual.FindAncestorOfType<DataGridColumnHeader>();

    void UpdateSortHeaders()
    {
        foreach (var pair in _columnKeys)
        {
            string title = pair.Value switch
            {
                "Flag" => "Country",
                "Snr" => "dB",
                "Miles" => DistanceUnits.ColumnHeader(_engine.Settings.DistanceUnit),
                "Bearing" => "Brg",
                _ => pair.Value
            };
            if (pair.Value == "Utc") title = "UTC";
            if (_sortKey == pair.Value)
                title += _sortDescending ? " ▼" : " ▲";
            if (pair.Value == "Log")
            {
                var header = new TextBlock { Text = title };
                ToolTip.SetTip(header, "Shows worked, new band, new grid, or new country after an ADIF log is imported. Hidden until a log is imported.");
                pair.Key.Header = header;
            }
            else
            {
                pair.Key.Header = title;
            }
        }
    }

    void LoadRadiusControls(AppSettings s)
    {
        string unit = DistanceUnits.Normalize(s.DistanceUnit);
        UnitBox.SelectedItem = unit;
        var choices = DistanceUnits.Choices(unit).Select(v => v.ToString()).ToArray();
        RadiusBox.ItemsSource = choices;
        int shown = DistanceUnits.DisplayRadius(s.RadiusMiles, unit);
        int index = Array.IndexOf(choices, shown.ToString());
        RadiusBox.SelectedIndex = index < 0 ? 1 : index;
        foreach (var column in SpotGrid.Columns)
        {
            if (column is DataGridTextColumn text && text.Binding is Avalonia.Data.Binding binding && binding.Path == "Miles")
                text.Header = DistanceUnits.ColumnHeader(unit);
        }
    }

    async void UnitBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loadingControls) return;
        var s = _engine.Settings;
        string unit = DistanceUnits.Normalize(UnitBox.SelectedItem?.ToString());
        if (unit == DistanceUnits.Normalize(s.DistanceUnit)) return;
        s.DistanceUnit = unit;
        LoadRadiusControls(s);
        await _engine.ApplySettingsAsync(s);
        Refresh();
    }

    string FmtDist(int? miles) =>
        miles is int m ? Math.Round(DistanceUnits.ToDisplay(m, _engine.Settings.DistanceUnit)).ToString("N0") : "—";

    static bool TryParseTimeChoice(string? text, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string digits = new string(text.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out minutes) && minutes > 0;
    }

    static string Fmt(int? v) => v?.ToString() ?? "—";

    static IBrush Brush(string key) =>
        Avalonia.Application.Current?.Resources[key] as IBrush ?? Brushes.White;

    static FontFamily UiFont() =>
        Avalonia.Application.Current?.Resources["UiFont"] as FontFamily
        ?? new FontFamily("Cascadia Mono, Consolas, Courier New");

    void SpotGrid_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SpotGrid.SelectedItem is not SpotRow row) return;
        if (_engine.HasQrzLogin)
            ShowQrzDetails(row.Call);
        else
            OpenQrzPage(row.Call);
    }

    void ShowSpotMenu(SpotRow spot)
    {
        var menu = new ContextMenu();
        var details = new MenuItem { Header = "QRZ details" };
        details.Click += (_, _) => ShowQrzDetails(spot.Call);
        var browser = new MenuItem { Header = "Open QRZ in browser" };
        browser.Click += (_, _) => OpenQrzPage(spot.Call);
        menu.Items.Add(details);
        menu.Items.Add(browser);
        SpotGrid.ContextMenu = menu;
        menu.Open(SpotGrid);
    }

    void ShowQrzDetails(string? displayCall)
    {
        var window = new QrzDetailsWindow(_engine, displayCall ?? "");
        window.Show(this);
    }

    void OpenQrzPage(string? displayCall)
    {
        string url = QrzPage.BrowserUrl(displayCall);
        if (!ExternalBrowser.Open(url))
            StatusText.Text = "Could not open the QRZ page in the browser.";
        else
            StatusText.Text = "Opened " + url;
    }
}

sealed class BandRowUi(Border root, TextBlock title, TextBlock stats, TextBlock distance, ProgressBar bar)
{
    public Border Root { get; } = root;
    public TextBlock Title { get; } = title;
    public TextBlock Stats { get; } = stats;
    public TextBlock Distance { get; } = distance;
    public ProgressBar Bar { get; } = bar;
}

public sealed class SpotRow
{
    public string Key { get; set; } = "";
    public DateTime Utc { get; set; }
    public string UtcText { get; set; } = "";
    public string Call { get; set; } = "";
    public string Grid { get; set; } = "";
    public Bitmap? Flag { get; set; }
    public string Country { get; set; } = "";
    public string CountryTip { get; set; } = "";
    public string Snr { get; set; } = "";
    public int? SnrValue { get; set; }
    public string Miles { get; set; } = "";
    public double? MilesValue { get; set; }
    public string Bearing { get; set; } = "";
    public double? BearingValue { get; set; }
    public string Mode { get; set; } = "";
    public string Source { get; set; } = "";
    public string LogMark { get; set; } = "";
    public bool Wanted { get; set; }

    public bool SameDisplay(SpotRow other) =>
        UtcText == other.UtcText && Call == other.Call && Grid == other.Grid &&
        Country == other.Country &&
        Snr == other.Snr && Miles == other.Miles && Bearing == other.Bearing &&
        Mode == other.Mode && Source == other.Source && LogMark == other.LogMark &&
        Wanted == other.Wanted;
}
