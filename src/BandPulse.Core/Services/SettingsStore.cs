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
            settings.SpotColumns ??= [];
            settings.QrzUsername ??= "";
            settings.DistanceUnit = DistanceUnits.Normalize(settings.DistanceUnit);
            settings.RadiusMiles = DistanceUnits.SnapMiles(settings.RadiusMiles <= 0 ? 250 : settings.RadiusMiles);
            MigrateDxServers(settings);
            WidenLegacyFlagColumn(settings);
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

    /// <summary>
    /// Older defaults left RBN off. Turn it on once unless the operator has already
    /// saved a server choice. A later uncheck is kept because DxServersChosen is set.
    /// </summary>
    public static void MigrateDxServers(AppSettings settings)
    {
        if (settings.DxServersChosen) return;
        var rbn = settings.DxFeedServers.FirstOrDefault(s =>
            s.Host.Contains("reversebeacon", StringComparison.OrdinalIgnoreCase));
        if (rbn is not null && !rbn.Enabled)
            rbn.Enabled = true;
        var nc7j = settings.DxFeedServers.FirstOrDefault(s =>
            s.Host.Contains("nc7j", StringComparison.OrdinalIgnoreCase));
        if (nc7j is not null && settings.DxFeedsEnabled && !settings.DxFeedServers.Any(s => s.Enabled))
            nc7j.Enabled = true;
    }

    static void WidenLegacyFlagColumn(AppSettings settings)
    {
        foreach (var column in settings.SpotColumns)
        {
            if (column.Key.Equals("Flag", StringComparison.OrdinalIgnoreCase) && column.Width > 0 && column.Width <= 60)
                column.Width = SpotColumnLayout.DefaultWidth("Flag");
        }
    }
}
