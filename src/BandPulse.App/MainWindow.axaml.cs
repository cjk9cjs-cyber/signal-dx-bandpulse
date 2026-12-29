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
    readonly Dictionary<string, BandRowUi> _bandRows = new(StringComparer.OrdinalIgnoreCase);
    readonly ObservableCollection<SpotRow> _spotRows = [];
    ReleaseUpdateInfo? _availableUpdate;
    string? _selectedBand;
    string? _selectedSpotKey;
    bool _ready;
    bool _loadingControls;
    bool _uiDirty;
    bool _checkingUpdates;
    bool _downloadingUpdate;
    bool _applyingColumns;
    bool _refreshing;
    bool _refreshAgain;
    BandView? _lastView;
    string? _statusNote;
    DateTime _statusNoteUntil;
    readonly Dictionary<DataGridColumn, string> _columnKeys = [];

    public MainWindow()
    {
        InitializeComponent();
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
            RequestRefresh();
        };
        _clock.Tick += (_, _) => UtcClock.Text = DateTime.UtcNow.ToString("HH:mm:ss");
        _clock.Start();
        Opened += async (_, _) => await StartAsync();
        Closed += async (_, _) =>
        {
            _uiRefresh.Stop();
            _conditionsRefresh.Stop();
            _clock.Stop();
            await _engine.DisposeAsync();
        };
        _engine.Changed += () => _uiDirty = true;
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
        await _engine.StartAsync();
        LoadControls();
        ApplySpotColumns(_engine.Settings.SpotColumns);
        ApplyLogColumnVisibility();
        if (!Maidenhead.IsValid(_engine.Settings.MyGrid))
            await PromptGridAsync();
        _ready = true;
        _uiDirty = false;
        RequestRefresh();
        if (_engine.Settings.CheckForUpdatesOnStartup)
            _ = CheckForUpdatesAfterStartupDelayAsync();
    }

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
        if (SourceText.Text != sources) SourceText.Text = sources;
        if (_statusNote is null && !string.IsNullOrWhiteSpace(view.DxNote) && StatusText.Text != status + "  ·  " + view.DxNote)
            StatusText.Text = status + "  ·  " + view.DxNote;
        NeededOnlyBox.IsVisible = _engine.Log.HasLog;
    }

    void UpdateConditions()
    {
        bool noaa = _engine.Settings.NoaaEnabled;
        double? k = noaa ? _engine.Solar.KIndex : null;
        double? sfi = noaa ? _engine.Solar.SolarFlux : null;
        bool waiting = noaa && _engine.Solar.UpdatedUtc is null;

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
                PaintCondition(KText, ConditionTone.Waiting, "K index waiting for NOAA");
                PaintCondition(SfiText, ConditionTone.Waiting, "SFI waiting for NOAA");
            }
            else
            {
                KText.Text = k is null ? "K —" : $"K {k:0.0}";
                SfiText.Text = sfi is null ? "SFI —" : $"SFI {sfi:0}";
                PaintCondition(KText, SolarConditions.KTone(k), k is null ? "K index unavailable" : $"K index {SolarConditions.KWord(k)}");
                PaintCondition(SfiText, SolarConditions.SfiTone(sfi), sfi is null ? "SFI unavailable" : $"SFI {SolarConditions.SfiWord(sfi)}");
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
    }

    void SpotColumn_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_applyingColumns || !_ready) return;
        if (e.Property.Name is not ("Width" or "IsVisible" or "DisplayIndex"))
            return;
        SaveSpotColumns();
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
                column.Width = new DataGridLength(setting.Width);
                column.IsVisible = setting.Visible;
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
    }

    void SaveSpotColumns()
    {
        _engine.Settings.SpotColumns = CaptureSpotColumns();
        _engine.SaveSettings();
    }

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
    }

    List<SpotColumnSetting> CaptureSpotColumns()
    {
        var captured = new List<SpotColumnSetting>();
        foreach (var column in SpotGrid.Columns)
        {
            if (!_columnKeys.TryGetValue(column, out string? key)) continue;
            double width = column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth;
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
            SaveSpotColumns();
        };
        menu.Items.Add(reset);
        SpotGrid.ContextMenu = menu;
        if (headerVisual is not null)
            menu.Open(headerVisual);
        else
            menu.Open(SpotGrid);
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

    bool CanMoveColumn(DataGridColumn column, int delta)
    {
        int next = column.DisplayIndex + delta;
        return next >= 0 && next < SpotGrid.Columns.Count;
    }

    void MoveSpotColumn(string key, int delta)
    {
        var column = ColumnFor(key);
        if (column is null || !CanMoveColumn(column, delta)) return;
        column.DisplayIndex = column.DisplayIndex + delta;
        SaveSpotColumns();
    }

    void ToggleSpotColumn(string key, bool visible)
    {
        var column = ColumnFor(key);
        if (column is null) return;
        if (!visible && SpotGrid.Columns.Count(c => c.IsVisible && c != column) == 0)
            return;
        column.IsVisible = visible;
        if (key == "Log" && _engine.Log.HasLog)
        {
            _engine.Settings.LogColumnVisible = visible;
            _engine.SaveSettings();
        }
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
            BreakdownText.Text = "";
            return;
        }

        DetailTitle.Text = view.DetailTotal > view.Detail.Count
            ? $"{band} SPOTS  ·  showing {view.Detail.Count} of {view.DetailTotal}"
            : $"{band} SPOTS";
        var detail = view.Detail;
        var next = detail.Select(s => new SpotRow
        {
            Key = $"{s.Spot.Id}|{s.DisplayCall}|{s.Spot.Utc:O}",
            UtcText = s.Spot.Utc.ToString("HH:mm:ss"),
            Call = s.DisplayCall + (s.Approximate ? " ~" : ""),
            Grid = s.DisplayGrid,
            Flag = FlagImages.Get(s.FlagKey),
            Country = CountryDisplay.Name(s.Country, s.State),
            CountryTip = CountryDisplay.Name(s.Country, s.State),
            Snr = s.Spot.SnrDb?.ToString() ?? "",
            Miles = DistanceUnits.FormatDistance(s.DistanceMiles, _engine.Settings.DistanceUnit),
            Bearing = s.BearingDegrees is double b ? Math.Round(b).ToString() : "",
            Mode = s.Spot.Mode,
            Source = s.Spot.SourceName,
            LogMark = _engine.Log.HasLog ? s.LogMark : "",
            Wanted = s.IsWanted
        }).ToList();

        var scroll = SpotGrid.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        Vector offset = scroll?.Offset ?? default;
        string? selected = _selectedSpotKey ?? (SpotGrid.SelectedItem as SpotRow)?.Key;

        SyncSpotRows(next);

        if (!string.IsNullOrWhiteSpace(selected))
        {
            var match = _spotRows.FirstOrDefault(r => r.Key == selected);
            if (match is not null) SpotGrid.SelectedItem = match;
        }
        if (scroll is not null)
            scroll.Offset = offset;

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

    void SyncSpotRows(List<SpotRow> next)
    {
        if (next.Count > 80 || _spotRows.Count > 80)
        {
            _spotRows.Clear();
            foreach (var row in next)
                _spotRows.Add(row);
            return;
        }

        int i = 0;
        while (i < next.Count)
        {
            if (i < _spotRows.Count && _spotRows[i].Key == next[i].Key)
            {
                if (!_spotRows[i].SameDisplay(next[i]))
                    _spotRows[i] = next[i];
            }
            else if (i < _spotRows.Count)
            {
                int existing = -1;
                for (int j = i + 1; j < _spotRows.Count; j++)
                {
                    if (_spotRows[j].Key == next[i].Key) { existing = j; break; }
                }
                if (existing >= 0)
                    _spotRows.Move(existing, i);
                else
                    _spotRows.Insert(i, next[i]);
            }
            else
            {
                _spotRows.Add(next[i]);
            }
            i++;
        }
        while (_spotRows.Count > next.Count)
            _spotRows.RemoveAt(_spotRows.Count - 1);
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
    public string UtcText { get; set; } = "";
    public string Call { get; set; } = "";
    public string Grid { get; set; } = "";
    public Bitmap? Flag { get; set; }
    public string Country { get; set; } = "";
    public string CountryTip { get; set; } = "";
    public string Snr { get; set; } = "";
    public string Miles { get; set; } = "";
    public string Bearing { get; set; } = "";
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
