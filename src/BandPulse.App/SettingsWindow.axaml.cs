using Avalonia.Controls;
using Avalonia.Interactivity;
using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Qrz;
using BandPulse.Services;

namespace BandPulse;

public partial class SettingsWindow : Window
{
    readonly BandPulseEngine _engine;
    readonly MainWindow? _owner;
    readonly List<DxFeedServer> _servers;

    public SettingsWindow() : this(new BandPulseEngine(), null) { }

    public SettingsWindow(BandPulseEngine engine, MainWindow? owner = null)
    {
        _engine = engine;
        _owner = owner;
        _servers = engine.Settings.DxFeedServers.Select(s => new DxFeedServer
        {
            Name = s.Name, Host = s.Host, Port = s.Port, Enabled = s.Enabled
        }).ToList();
        InitializeComponent();
        Load();
    }

    void Load()
    {
        var s = _engine.Settings;
        GridBox.Text = s.MyGrid;
        CallBox.Text = s.MyCall;
        UnitBox.ItemsSource = new[] { "mi", "km" };
        UnitBox.SelectedItem = DistanceUnits.Normalize(s.DistanceUnit);
        UnitBox.SelectionChanged -= UnitBox_OnSelectionChanged;
        UnitBox.SelectionChanged += UnitBox_OnSelectionChanged;
        LoadRadiusChoices(s.DistanceUnit, s.RadiusMiles);
        BandAlertBox.IsChecked = s.BandOpenAlertEnabled;
        BandAlertBandBox.Text = s.BandOpenAlertBand;
        BandAlertCountBox.Text = s.BandOpenAlertStations.ToString();
        ThemeBox.ItemsSource = new[] { "Dark", "Light" };
        ThemeBox.SelectedItem = s.UiTheme;
        WantedAlertBox.IsChecked = s.WantedAlertEnabled;
        CountryAlertBox.IsChecked = s.NewCountryAlertEnabled;
        CountryAlertBox.IsVisible = _engine.Log.HasLog;
        PskBox.IsChecked = s.PskReporterEnabled;
        NoaaBox.IsChecked = s.NoaaEnabled;
        DxBox.IsChecked = s.DxFeedsEnabled;
        DxScopeBox.ItemsSource = new[] { "Nearby spotter", "Same country", "Same continent" };
        DxScopeBox.SelectedIndex = (int)s.DxFeedScope;
        DxStatus.Text = string.Join("\n", _engine.Statuses.Where(x => x.Id is "psk" or "noaa" or "dx").Select(x => $"{x.Name}: {x.State} — {x.Detail}"));
        RenderServers();
        QrzUserBox.Text = s.QrzUsername;
        QrzPasswordBox.Text = "";
        QrzPasswordBox.Watermark = _engine.QrzSecrets.HasPassword ? "Password saved" : "QRZ password";
        QrzFillBox.IsChecked = s.QrzFillDxGrids;
        QrzTestStatus.Text = _engine.HasQrzLogin
            ? "A QRZ login is saved. In-app details need an XML subscription."
            : "No QRZ login saved. Double-click opens the browser.";
        WantedKindBox.ItemsSource = new[] { "Call", "State", "Country" };
        WantedKindBox.SelectedIndex = 0;
        RefreshWanted();
        NaBox.IsChecked = s.BlockedContinents.Contains("NA");
        SaBox.IsChecked = s.BlockedContinents.Contains("SA");
        EuBox.IsChecked = s.BlockedContinents.Contains("EU");
        AfBox.IsChecked = s.BlockedContinents.Contains("AF");
        AsBox.IsChecked = s.BlockedContinents.Contains("AS");
        OcBox.IsChecked = s.BlockedContinents.Contains("OC");
        AnBox.IsChecked = s.BlockedContinents.Contains("AN");
        AboutTagline.Text = AppInfo.Tagline;
        AboutCreator.Text = AppInfo.CreatorName;
        AboutCall.Text = AppInfo.CreatorCall;
        AboutWebsite.Content = AppInfo.CreatorWebsiteHost;
        AboutVersion.Text = AppInfo.DisplayVersion;
        AboutVersionDate.Text = AppInfo.VersionDate;
        AboutCopyright.Text = AppInfo.Copyright;
        AboutCredits.Text = AppInfo.DataSourceCredits;
        UpdateStartupBox.IsChecked = s.CheckForUpdatesOnStartup;
        RefreshUpdateUi();
    }

    void RefreshUpdateUi()
    {
        var release = _owner?.AvailableUpdate;
        bool available = release is not null;
        InstallUpdateButton.IsVisible = available;
        ReleaseNotesButton.IsVisible = available;
        if (available && release is not null)
        {
            string ver = UpdateCheckService.FormatVersion(release.Version);
            UpdateStatusText.Text = $"Update {ver} available (current {AppInfo.Version}).";
            UpdateNotesText.Text = string.IsNullOrWhiteSpace(release.ReleaseNotes)
                ? $"BandPulse {ver} is ready to install."
                : release.ReleaseNotes.Trim();
        }
        else if (string.IsNullOrWhiteSpace(UpdateStatusText.Text))
        {
            UpdateStatusText.Text = "Check GitHub Releases for a newer BandPulse.";
        }
    }

    void RenderServers()
    {
        var panel = new StackPanel { Spacing = 4 };
        foreach (var server in _servers)
        {
            var box = new CheckBox { Content = server.Display, IsChecked = server.Enabled, Tag = server };
            box.IsCheckedChanged += (_, _) => server.Enabled = box.IsChecked == true;
            panel.Children.Add(box);
        }
        ServerList.ItemsSource = new[] { panel };
    }

    void AddServer_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!int.TryParse(NewPortBox.Text, out int port)) return;
        string host = (NewHostBox.Text ?? "").Trim();
        if (host.Length == 0) return;
        _servers.Add(new DxFeedServer
        {
            Name = string.IsNullOrWhiteSpace(NewNameBox.Text) ? host : NewNameBox.Text.Trim(),
            Host = host,
            Port = port,
            Enabled = false
        });
        RenderServers();
    }

    void AddWanted_OnClick(object? sender, RoutedEventArgs e)
    {
        var kind = WantedKindBox.SelectedIndex switch
        {
            1 => WantedKind.State,
            2 => WantedKind.Country,
            _ => WantedKind.Call
        };
        var entry = WantedEntry.TryCreate(kind, WantedValueBox.Text);
        if (entry is null) return;
        _engine.Wanted.Add(entry);
        RefreshWanted();
    }

    void RemoveWanted_OnClick(object? sender, RoutedEventArgs e)
    {
        if (WantedList.SelectedItem is WantedEntry entry)
            _engine.Wanted.Remove(entry);
        RefreshWanted();
    }

    void RefreshWanted() => WantedList.ItemsSource = _engine.Wanted.Snapshot();

    async void Save_OnClick(object? sender, RoutedEventArgs e)
    {
        var s = _engine.Settings;
        string grid = (GridBox.Text ?? "").Trim().ToUpperInvariant();
        if (Maidenhead.IsValid(grid)) s.MyGrid = grid;
        s.MyCall = (CallBox.Text ?? "").Trim().ToUpperInvariant();
        s.DistanceUnit = DistanceUnits.Normalize(UnitBox.SelectedItem?.ToString());
        if (int.TryParse(RadiusBox.SelectedItem?.ToString(), out int radius))
            s.RadiusMiles = DistanceUnits.RadiusMilesFromChoice(radius, s.DistanceUnit);
        s.BandOpenAlertEnabled = BandAlertBox.IsChecked == true;
        s.BandOpenAlertBand = (BandAlertBandBox.Text ?? "20m").Trim();
        if (int.TryParse(BandAlertCountBox.Text, out int count)) s.BandOpenAlertStations = count;
        s.UiTheme = ThemeBox.SelectedItem?.ToString() ?? "Dark";
        s.WantedAlertEnabled = WantedAlertBox.IsChecked == true;
        s.NewCountryAlertEnabled = CountryAlertBox.IsChecked == true;
        s.PskReporterEnabled = PskBox.IsChecked == true;
        s.NoaaEnabled = NoaaBox.IsChecked == true;
        s.DxFeedsEnabled = DxBox.IsChecked == true;
        s.DxFeedScope = (DxFeedScope)Math.Max(0, DxScopeBox.SelectedIndex);
        if (s.DxFeedsEnabled && _servers.All(x => !x.Enabled))
        {
            foreach (var server in _servers.Where(x =>
                x.Host.Contains("reversebeacon", StringComparison.OrdinalIgnoreCase) ||
                x.Host.Contains("nc7j", StringComparison.OrdinalIgnoreCase)))
                server.Enabled = true;
        }
        s.DxFeedServers = _servers;
        s.DxServersChosen = true;
        s.BlockedContinents = new List<string>();
        if (NaBox.IsChecked == true) s.BlockedContinents.Add("NA");
        if (SaBox.IsChecked == true) s.BlockedContinents.Add("SA");
        if (EuBox.IsChecked == true) s.BlockedContinents.Add("EU");
        if (AfBox.IsChecked == true) s.BlockedContinents.Add("AF");
        if (AsBox.IsChecked == true) s.BlockedContinents.Add("AS");
        if (OcBox.IsChecked == true) s.BlockedContinents.Add("OC");
        if (AnBox.IsChecked == true) s.BlockedContinents.Add("AN");
        s.CheckForUpdatesOnStartup = UpdateStartupBox.IsChecked == true;
        s.QrzUsername = (QrzUserBox.Text ?? "").Trim();
        s.QrzFillDxGrids = QrzFillBox.IsChecked == true;
        string typedPassword = QrzPasswordBox.Text ?? "";
        if (s.QrzUsername.Length == 0)
            _engine.QrzSecrets.Clear();
        else if (typedPassword.Length > 0)
            _engine.QrzSecrets.Save(typedPassword);
        await _engine.ApplySettingsAsync(s);
        Close();
    }

    async void CheckUpdates_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_owner is null) return;
        UpdateStatusText.Text = "Checking GitHub Releases…";
        await _owner.CheckForUpdatesAsync(userInitiated: true);
        RefreshUpdateUi();
        if (_owner.AvailableUpdate is null)
            UpdateStatusText.Text = "No newer published release was found, or the repository is not available yet.";
    }

    async void InstallUpdate_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_owner is null) return;
        UpdateProgress.IsVisible = true;
        await _owner.InstallUpdateAsync();
        UpdateProgress.IsVisible = false;
        RefreshUpdateUi();
    }

    void LoadRadiusChoices(string? unit, int radiusMiles)
    {
        string normalized = DistanceUnits.Normalize(unit);
        var choices = DistanceUnits.Choices(normalized).Select(v => v.ToString()).ToArray();
        RadiusBox.ItemsSource = choices;
        int shown = DistanceUnits.DisplayRadius(radiusMiles, normalized);
        int index = Array.IndexOf(choices, shown.ToString());
        RadiusBox.SelectedIndex = index < 0 ? 1 : index;
    }

    void UnitBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        string unit = DistanceUnits.Normalize(UnitBox.SelectedItem?.ToString());
        int miles = _engine.Settings.RadiusMiles;
        if (int.TryParse(RadiusBox.SelectedItem?.ToString(), out int displayed))
            miles = DistanceUnits.RadiusMilesFromChoice(displayed, _engine.Settings.DistanceUnit);
        LoadRadiusChoices(unit, miles);
    }

    async void TestQrz_OnClick(object? sender, RoutedEventArgs e)
    {
        string user = (QrzUserBox.Text ?? "").Trim();
        string password = QrzPasswordBox.Text ?? "";
        if (password.Length == 0)
            password = _engine.QrzSecrets.Load() ?? "";
        QrzTestStatus.Text = "Testing QRZ login…";
        var result = await _engine.Qrz.TestLoginAsync(user, password);
        QrzTestStatus.Text = result.Message;
        QrzTestStatus.Foreground = result.Ok
            ? ThemeBrush("GoodBrush")
            : ThemeBrush("WarnBrush");
    }

    static Avalonia.Media.IBrush ThemeBrush(string key) =>
        Avalonia.Application.Current?.Resources[key] as Avalonia.Media.IBrush
        ?? Avalonia.Media.Brushes.Gray;

    void ReleaseNotes_OnClick(object? sender, RoutedEventArgs e) =>
        OpenExternal(_owner?.AvailableUpdate?.HtmlUrl ?? AppInfo.ReleasesUrl);

    void Website_OnClick(object? sender, RoutedEventArgs e) => OpenExternal(AppInfo.CreatorWebsiteUrl);

    void GitHub_OnClick(object? sender, RoutedEventArgs e) => OpenExternal(AppInfo.RepoUrl);

    void Howto_OnClick(object? sender, RoutedEventArgs e)
    {
        HowtoStatus.Text = TryOpenBundledDoc("BandPulse-HOWTO.pdf") || TryOpenBundledDoc("HOWTO.md")
            ? "Opened how-to guide."
            : "How-to guide was not found next to the program.";
    }

    void Readme_OnClick(object? sender, RoutedEventArgs e)
    {
        HowtoStatus.Text = TryOpenBundledDoc("README.md")
            ? "Opened README."
            : "README was not found next to the program.";
    }

    static bool TryOpenBundledDoc(string fileName)
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            System.IO.Path.Combine(baseDir, "Docs", fileName),
            System.IO.Path.Combine(baseDir, fileName)
        ];
        foreach (string path in candidates)
        {
            if (!System.IO.File.Exists(path)) continue;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    static void OpenExternal(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { /* ignore */ }
    }
}
