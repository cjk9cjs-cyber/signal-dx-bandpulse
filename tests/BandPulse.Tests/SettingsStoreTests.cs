using BandPulse.Models;
using BandPulse.Services;
using Xunit;

namespace BandPulse.Tests;

public sealed class SettingsStoreTests
{
    [Fact]
    public void Save_writes_atomically_and_keeps_the_previous_good_copy()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bandpulse-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new SettingsStore(path);
            store.Save(new AppSettings { MyGrid = "EM48", MyCall = "TEST", WindowWidth = 1200, WindowHeight = 800 });
            store.Save(new AppSettings { MyGrid = "EM48", MyCall = "TEST", WindowWidth = 1300, WindowHeight = 840, WindowMaximized = true });

            Assert.True(File.Exists(path));
            Assert.True(File.Exists(path + ".bak"));
            Assert.False(File.Exists(path + ".tmp"));

            var loaded = store.Load();
            Assert.Equal(1300, loaded.WindowWidth);
            Assert.Equal(840, loaded.WindowHeight);
            Assert.True(loaded.WindowMaximized);

            string backup = File.ReadAllText(path + ".bak");
            Assert.Contains("1200", backup);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_recovers_the_last_good_copy_when_settings_json_is_corrupt()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bandpulse-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new SettingsStore(path);
            store.Save(new AppSettings { MyGrid = "EM48", RadiusMiles = 2500, WindowWidth = 1440, WindowHeight = 920, WindowMaximized = true });
            store.Save(new AppSettings { MyGrid = "EM48", RadiusMiles = 2500, WindowWidth = 1500, WindowHeight = 960, WindowMaximized = true });
            File.WriteAllText(path, "{ this is not valid json");

            var loaded = store.Load();
            Assert.Equal("EM48", loaded.MyGrid);
            Assert.Equal(2500, loaded.RadiusMiles);
            Assert.Equal(1440, loaded.WindowWidth);
            Assert.Equal(920, loaded.WindowHeight);
            Assert.True(loaded.WindowMaximized);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Corrupt_settings_without_a_backup_do_not_throw()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bandpulse-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "settings.json");
        try
        {
            File.WriteAllText(path, "not-json");
            var loaded = new SettingsStore(path).Load();
            Assert.Equal("", loaded.MyGrid);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
