namespace BandPulse;

public static class AppInfo
{
    public const string ProductName = "Signal DX BandPulse";
    public const string Tagline = "Ranks amateur bands by unique stations heard near your grid.";
    public const string CreatorName = "CJ Schmit / SchmitForge Digital";
    public const string CreatorCall = "K9CJS";
    public const string Creator = "CJ Schmit / SchmitForge Digital — K9CJS";
    public const string CreatorWebsiteHost = "schmitforge.com";
    public const string CreatorWebsiteUrl = "https://schmitforge.com";
    public const string Copyright = "Copyright © 2026 CJ Schmit / SchmitForge Digital — K9CJS";
    public const string Version = "1.0.2";
    public const string DisplayVersion = "v1.0.2";
    public const string VersionDate = "December 30, 2026";
    public const string DateCreated = "December 29, 2026";
    public const string GitHubOwner = "cjk9cjs-cyber";
    public const string GitHubRepo = "signal-dx-bandpulse";
    public const string RepoUrl = "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse";
    public const string ReleasesUrl = "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases";
    public const string Credit =
        "Data from PSK Reporter by Philip Gladstone. Live spots from mqtt.pskreporter.info by Tom Fanning M0LTE. " +
        "Solar data from NOAA SWPC. Country flags match Signal DX Digi Decoder. DX Feed locations without a decoded grid use a callsign-prefix approximation.";
    public const string DataSourceCredits =
        "PSK Reporter spot data by Philip Gladstone (pskreporter.info).\n" +
        "Live MQTT spots from mqtt.pskreporter.info, operated by Tom Fanning, M0LTE.\n" +
        "Planetary K-index and solar flux from NOAA Space Weather Prediction Center.\n" +
        "Optional DX Feeds read Reverse Beacon Network and independent DX cluster nodes. BandPulse never posts spots.\n" +
        "Country flags are the Signal DX Digi Decoder PNG set. Most match Flagpedia.net / Flagcdn.com.\n" +
        "QRZ lookups use the public QRZ page, or the QRZ XML service when a login is saved.\n" +
        "The UI uses Cascadia Mono under the SIL Open Font License.";
}
