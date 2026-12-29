namespace BandPulse.Models;

public enum AreaPerspective
{
    HeardInArea = 0,
    SentFromArea = 1,
    Both = 2
}

public enum DxFeedScope
{
    Nearby = 0,
    SameCountry = 1,
    SameContinent = 2
}

public sealed class AppSettings
{
    public string MyGrid { get; set; } = "";
    public string MyCall { get; set; } = "";
    public int RadiusMiles { get; set; } = 250;
    public string DistanceUnit { get; set; } = "mi";
    public int WindowMinutes { get; set; } = 30;
    public string ModeFilter { get; set; } = "All";
    public AreaPerspective Perspective { get; set; } = AreaPerspective.HeardInArea;
    public string UiTheme { get; set; } = "Dark";
    public bool PskReporterEnabled { get; set; } = true;
    public bool NoaaEnabled { get; set; } = true;
    public bool DxFeedsEnabled { get; set; }
    public DxFeedScope DxFeedScope { get; set; } = DxFeedScope.Nearby;
    public List<DxFeedServer> DxFeedServers { get; set; } = DxFeedServer.Defaults();
    public List<string> BlockedContinents { get; set; } = [];
    public bool WantedAlertEnabled { get; set; } = true;
    public bool BandOpenAlertEnabled { get; set; }
    public string BandOpenAlertBand { get; set; } = "20m";
    public int BandOpenAlertStations { get; set; } = 25;
    public bool NewCountryAlertEnabled { get; set; } = true;
    public bool NeededOnly { get; set; }
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public DateTime? LastPskQueryUtc { get; set; }
    public List<SpotColumnSetting> SpotColumns { get; set; } = [];
    public bool DxServersChosen { get; set; }
    public bool? LogColumnVisible { get; set; }
    public string QrzUsername { get; set; } = "";
    public bool QrzFillDxGrids { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public double? BreakdownPanelWidth { get; set; }
    public bool? BreakdownPanelOpen { get; set; }
}
