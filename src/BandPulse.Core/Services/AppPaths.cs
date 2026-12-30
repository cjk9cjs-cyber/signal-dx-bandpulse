namespace BandPulse.Services;

public static class AppPaths
{
    public static string DataDirectory
    {
        get
        {
            string? overrideDir = Environment.GetEnvironmentVariable("BANDPULSE_DATA_DIR");
            string dir = !string.IsNullOrWhiteSpace(overrideDir)
                ? overrideDir
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SignalDxBandPulse");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string WantedFile => Path.Combine(DataDirectory, "wanted.json");
    public static string SpotCacheFile => Path.Combine(DataDirectory, "spots-cache.json");
    public static string LogFile => Path.Combine(DataDirectory, "imported-log.json");
    public static string SolarCacheFile => Path.Combine(DataDirectory, "solar-cache.json");
    public static string CrashLogFile => Path.Combine(DataDirectory, "crash.log");
}
