using System.Text.Json;
using BandPulse.Log;
using BandPulse.Models;
using BandPulse.Services;
using Xunit;

namespace BandPulse.Tests;

public class AlertMemoryTests
{
    [Fact]
    public void Wanted_and_country_alerts_fire_once_per_station_or_country_and_band()
    {
        var memory = new AlertMemory();
        Assert.True(memory.TryWanted("JA1AA", "20m"));
        Assert.False(memory.TryWanted("ja1aa", "20M"));
        Assert.True(memory.TryWanted("JA1AA", "40m"));
        Assert.True(memory.TryCountry("Japan", "20m"));
        Assert.False(memory.TryCountry("japan", "20m"));
        Assert.True(memory.TryCountry("Japan", "15m"));
    }

    [Fact]
    public void Remembered_spots_do_not_alert_later()
    {
        var memory = new AlertMemory();
        memory.RememberWanted("W1AW", "20m");
        memory.RememberCountry("339", "20m");
        Assert.False(memory.TryWanted("W1AW", "20m"));
        Assert.False(memory.TryCountry("339", "20m"));
        Assert.True(memory.TryCountry("339", "40m"));
    }
}

public class EngineAlertTests : IDisposable
{
    readonly string _dir;
    readonly string? _previousDataDir;

    public EngineAlertTests()
    {
        _previousDataDir = Environment.GetEnvironmentVariable("BANDPULSE_DATA_DIR");
        _dir = Path.Combine(Path.GetTempPath(), "bandpulse-alert-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("BANDPULSE_DATA_DIR", _dir);
        WriteSettings();
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("BANDPULSE_DATA_DIR", _previousDataDir);
        try { Directory.Delete(_dir, recursive: true); } catch { /* temp cleanup */ }
    }

    [Fact]
    public async Task New_country_and_wanted_alerts_play_once_and_skip_spots_already_present()
    {
        WriteLog("W1AW", "20m", 291, "United States");
        await using var engine = await StartEngine();
        engine.Wanted.Add(new WantedEntry { Kind = WantedKind.Call, Value = "JA1AA" });
        engine.ReloadLog();

        var alerts = new List<string>();
        engine.Alert += alerts.Add;

        engine.IngestForTest(Spot("ja-1", "JA1AA", "20m", "PM95", 339));
        engine.IngestForTest(Spot("ja-2", "JA1AA", "20m", "PM95", 339));
        engine.IngestForTest(Spot("ja-1", "JA1AA", "20m", "PM95", 339));
        Assert.Equal(new[] { "wanted", "country" }, alerts);

        alerts.Clear();
        engine.IngestForTest(Spot("ja-3", "JA1ZZ", "20m", "PM95", 339));
        Assert.Empty(alerts);

        engine.IngestForTest(Spot("ja-4", "JA1AA", "40m", "PM95", 339));
        Assert.Equal(new[] { "wanted", "country" }, alerts);
    }

    [Fact]
    public async Task Import_does_not_alert_for_spots_already_in_the_window()
    {
        await using var engine = await StartEngine();
        var alerts = new List<string>();
        engine.Alert += alerts.Add;

        engine.IngestForTest(Spot("ja-1", "JA1AA", "20m", "PM95", 339));
        Assert.Empty(alerts);

        string adif = Path.Combine(_dir, "log.adi");
        File.WriteAllText(adif, """
            <ADIF_VER:5>3.1.4
            <EOH>
            <CALL:4>W1AW <BAND:3>20m <DXCC:3>291 <COUNTRY:13>United States <EOR>
            """);
        engine.Log.ImportFiles([adif]);
        engine.ReloadLog();

        engine.IngestForTest(Spot("ja-2", "JA1BB", "20m", "PM95", 339));
        Assert.Empty(alerts);

        engine.IngestForTest(Spot("vk-1", "VK2AA", "20m", "QF56", 150));
        Assert.Equal(new[] { "country" }, alerts);
    }

    [Fact]
    public async Task Startup_cache_does_not_alert_when_the_same_country_arrives_again()
    {
        WriteLog("W1AW", "20m", 291, "United States");
        var cached = Spot("ja-cache", "JA1AA", "20m", "PM95", 339);
        cached.Utc = DateTime.UtcNow.AddMinutes(-2);
        File.WriteAllText(Path.Combine(_dir, "spots-cache.json"), JsonSerializer.Serialize(new[] { cached }));

        await using var engine = await StartEngine();
        var alerts = new List<string>();
        engine.Alert += alerts.Add;

        engine.IngestForTest(Spot("ja-live", "JA1BB", "20m", "PM95", 339));
        Assert.Empty(alerts);

        engine.IngestForTest(Spot("vk-1", "VK2AA", "20m", "QF56", 150));
        Assert.Equal(new[] { "country" }, alerts);
    }

    [Fact]
    public async Task Disabled_alert_settings_stay_silent()
    {
        WriteSettings(wanted: false, country: false);
        WriteLog("W1AW", "20m", 291, "United States");
        await using var engine = await StartEngine();
        engine.Wanted.Add(new WantedEntry { Kind = WantedKind.Call, Value = "JA1AA" });
        engine.ReloadLog();

        var alerts = new List<string>();
        engine.Alert += alerts.Add;
        engine.IngestForTest(Spot("ja-1", "JA1AA", "20m", "PM95", 339));
        Assert.Empty(alerts);
    }

    async Task<BandPulseEngine> StartEngine()
    {
        var engine = new BandPulseEngine();
        await engine.StartAsync();
        return engine;
    }

    void WriteSettings(bool wanted = true, bool country = true)
    {
        var settings = new AppSettings
        {
            MyGrid = "FN31",
            MyCall = "W1AW",
            RadiusMiles = 12000,
            WindowMinutes = 30,
            PskReporterEnabled = false,
            NoaaEnabled = false,
            DxFeedsEnabled = false,
            WantedAlertEnabled = wanted,
            NewCountryAlertEnabled = country,
            BandOpenAlertEnabled = false,
            CheckForUpdatesOnStartup = false
        };
        File.WriteAllText(Path.Combine(_dir, "settings.json"), JsonSerializer.Serialize(settings));
    }

    void WriteLog(string call, string band, int dxcc, string country)
    {
        var log = new ImportedLog
        {
            LastImportUtc = DateTime.UtcNow,
            Records =
            [
                new AdifRecord { Call = call, Band = band, Dxcc = dxcc, Country = country }
            ]
        };
        File.WriteAllText(Path.Combine(_dir, "imported-log.json"), JsonSerializer.Serialize(log));
    }

    static Spot Spot(string id, string call, string band, string grid, int dxcc) => new()
    {
        Id = id,
        Source = SpotSourceKind.PskReporter,
        Utc = DateTime.UtcNow,
        Band = band,
        Mode = "FT8",
        FrequencyHz = 14074000,
        SenderCall = call,
        SenderGrid = grid,
        ReceiverCall = "W1AW",
        ReceiverGrid = "FN31",
        SenderDxcc = dxcc,
        Arrival = SpotArrival.Mqtt
    };
}
