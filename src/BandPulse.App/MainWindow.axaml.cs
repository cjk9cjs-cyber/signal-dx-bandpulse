using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BandPulse.Audio;
using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Ranking;
using BandPulse.Services;

namespace BandPulse;

public partial class MainWindow : Window
{
    readonly BandPulseEngine _engine = new();
    readonly IAlertPlayer _alerts = new AlertPlayer();
    readonly UpdateCheckService _updater = new();
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _uiRefresh = new() { Interval = TimeSpan.FromSeconds(3) };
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

    public MainWindow()
    {
        InitializeComponent();
        UnitBox.ItemsSource = new[] { "mi", "km" };
        UnitBox.SelectionChanged += UnitBox_OnSelectionChanged;
        WindowBox.ItemsSource = new[] { "15", "30", "60" };
        ModeBox.ItemsSource = new[] { "All", "FT8", "FT4", "CW", "RTTY", "SSB", "WSPR", "JS8", "PSK" };
        PerspectiveBox.ItemsSource = new[] { "Heard in my area", "Sent from my area", "Both" };
        _clock.Tick += (_, _) => UtcClock.Text = DateTime.UtcNow.ToString("HH:mm:ss");
        _clock.Start();
        Opened += async (_, _) => await StartAsync();
        Closed += async (_, _) =>
        {
            _uiRefresh.Stop();
            _clock.Stop();
            await _engine.DisposeAsync();
        };
        _engine.Changed += () => _uiDirty = true;
        _uiRefresh.Tick += (_, _) =>
        {
            if (!_ready || !_uiDirty) return;
            _uiDirty = false;
            Refresh();
        };
        _uiRefresh.Start();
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
        if (!Maidenhead.IsValid(_engine.Settings.MyGrid))
            await PromptGridAsync();
        _ready = true;
        _uiDirty = false;
        Refresh();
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

    async Task<bool> ConfirmAsync(string message)
    {
        var dialog = new Window
        {
            Title = "Update Signal DX BandPulse",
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

    static void OpenExternalUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    void LoadControls()
    {
        _loadingControls = true;
        var s = _engine.Settings;
        GridBox.Text = s.MyGrid;
        LoadRadiusControls(s);
        WindowBox.SelectedItem = s.WindowMinutes.ToString();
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
        if (int.TryParse(WindowBox.SelectedItem?.ToString(), out int window)) s.WindowMinutes = window;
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
        Refresh();
    }

    void Howto_OnClick(object? sender, RoutedEventArgs e)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Docs", "HOWTO.md");
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "HOWTO.md");
        if (File.Exists(path))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch { /* ignore */ }
        }
    }

    void Refresh()
    {
        var enriched = _engine.Enriched();
        var ranks = BandRanker.Rank(enriched, _engine.Settings, DateTime.UtcNow, _engine.Matcher);
        double bandScroll = BandScroll.Offset.Y;
        SyncBandRows(ranks);
        BandScroll.Offset = new Vector(BandScroll.Offset.X, bandScroll);

        if (_selectedBand is null && ranks.Count > 0)
            _selectedBand = ranks[0].Band;
        else if (_selectedBand is not null && ranks.All(r => !r.Band.Equals(_selectedBand, StringComparison.OrdinalIgnoreCase)))
            _selectedBand = ranks.Count > 0 ? ranks[0].Band : null;
        ShowDetail(_selectedBand, enriched);

        string solar = _engine.Settings.NoaaEnabled
            ? (_engine.Solar.UpdatedUtc is null ? "NOAA …" : $"K {_engine.Solar.KIndex:0.0}   SFI {_engine.Solar.SolarFlux:0}")
            : "";
        if (SolarText.Text != solar) SolarText.Text = solar;

        string status = $"{_engine.LoadState}  ·  {_engine.Settings.MyGrid}  ·  {DistanceUnits.FormatRadius(_engine.Settings.RadiusMiles, _engine.Settings.DistanceUnit)}  ·  {enriched.Count} spots";
        if (StatusText.Text != status) StatusText.Text = status;

        string sources = string.Join("   ", _engine.Statuses.Select(s => $"{s.Name}: {s.State}"));
        if (SourceText.Text != sources) SourceText.Text = sources;
        NeededOnlyBox.IsVisible = _engine.Log.HasLog;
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
            FontWeight = FontWeight.Bold,
            Width = 90
        };
        var stats = new TextBlock
        {
            Foreground = Brush("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 1,
            Height = 10,
            Margin = new Thickness(0, 4, 0, 0)
        };
        var panel = new StackPanel();
        var head = new DockPanel();
        head.Children.Add(title);
        head.Children.Add(stats);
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
            ShowDetail(band, _engine.Enriched());
        };
        return new BandRowUi(border, title, stats, bar);
    }

    void UpdateBandRow(BandRowUi row, BandRank rank)
    {
        row.Title.Text = rank.IsTop ? $"{rank.Band}   TOP" : rank.Band;
        row.Title.Foreground = rank.IsTop ? Brush("CqBrush") : Brush("AccentBrush");
        row.Stats.Text = $"{rank.UniqueStations} stn   {rank.SpotCount} spots   SNR {Fmt(rank.TypicalSnr)}   {FmtDist(rank.TypicalMiles)}/{FmtDist(rank.MaxMiles)} {DistanceUnits.Normalize(_engine.Settings.DistanceUnit)}   {rank.Trend}" +
                         (rank.DxFeedCount > 0 ? $"   DX Feeds {rank.DxFeedCount}" : "") +
                         (_engine.Log.HasLog ? $"   needed {rank.NeededCountries}" : "");
        row.Bar.Value = rank.BarFraction;
        row.Bar.Foreground = rank.IsTop ? Brush("CqBrush") : Brush("AccentBrush");
        row.Root.Background = rank.IsTop ? Brush("PanelAltBrush") : Brush("FieldBrush");
        row.Root.BorderBrush = rank.IsTop ? Brush("CqBrush") : Brush("BorderBrush");
    }

    void ShowDetail(string? band, IReadOnlyList<EnrichedSpot> enriched)
    {
        if (string.IsNullOrWhiteSpace(band))
        {
            _spotRows.Clear();
            BreakdownText.Text = "";
            return;
        }

        DetailTitle.Text = $"{band} SPOTS";
        var detail = BandRanker.Detail(enriched, _engine.Settings, band, DateTime.UtcNow, _engine.Matcher);
        var next = detail.Select(s => new SpotRow
        {
            Key = $"{s.Spot.Id}|{s.DisplayCall}|{s.Spot.Utc:O}",
            UtcText = s.Spot.Utc.ToString("HH:mm:ss"),
            Call = s.DisplayCall + (s.Approximate ? " ~" : ""),
            Grid = s.DisplayGrid,
            Flag = FlagImages.Get(s.FlagKey),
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
        miles is int m ? Math.Round(DistanceUnits.ToDisplay(m, _engine.Settings.DistanceUnit)).ToString() : "—";

    static string Fmt(int? v) => v?.ToString() ?? "—";

    static IBrush Brush(string key) =>
        Avalonia.Application.Current?.Resources[key] as IBrush ?? Brushes.White;
}

sealed class BandRowUi(Border root, TextBlock title, TextBlock stats, ProgressBar bar)
{
    public Border Root { get; } = root;
    public TextBlock Title { get; } = title;
    public TextBlock Stats { get; } = stats;
    public ProgressBar Bar { get; } = bar;
}

public sealed class SpotRow
{
    public string Key { get; set; } = "";
    public string UtcText { get; set; } = "";
    public string Call { get; set; } = "";
    public string Grid { get; set; } = "";
    public Bitmap? Flag { get; set; }
    public string Snr { get; set; } = "";
    public string Miles { get; set; } = "";
    public string Bearing { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Source { get; set; } = "";
    public string LogMark { get; set; } = "";
    public bool Wanted { get; set; }

    public bool SameDisplay(SpotRow other) =>
        UtcText == other.UtcText && Call == other.Call && Grid == other.Grid &&
        Snr == other.Snr && Miles == other.Miles && Bearing == other.Bearing &&
        Mode == other.Mode && Source == other.Source && LogMark == other.LogMark &&
        Wanted == other.Wanted;
}
