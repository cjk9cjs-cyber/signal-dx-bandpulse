using System.Text.Json;
using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Services;

public sealed class SettingsStore
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    readonly string _path;

    public SettingsStore(string? path = null) => _path = path ?? AppPaths.SettingsFile;

    public AppSettings Load()
    {
        if (!File.Exists(_path)) return new AppSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings();
            if (settings.DxFeedServers is null || settings.DxFeedServers.Count == 0)
                settings.DxFeedServers = DxFeedServer.Defaults();
            settings.BlockedContinents ??= [];
            settings.DistanceUnit = DistanceUnits.Normalize(settings.DistanceUnit);
            settings.RadiusMiles = DistanceUnits.SnapMiles(settings.RadiusMiles <= 0 ? 250 : settings.RadiusMiles);
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Settings I/O must never take down the UI.
        }
    }
}
