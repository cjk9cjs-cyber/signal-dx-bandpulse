using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BandPulse.Audio;

public interface IAlertPlayer
{
    void PlayWanted();
}

public sealed class AlertPlayer : IAlertPlayer
{
    DateTime _last = DateTime.MinValue;

    public void PlayWanted()
    {
        if ((DateTime.UtcNow - _last).TotalMilliseconds < 800) return;
        _last = DateTime.UtcNow;
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "wanted-alert.wav");
        if (!File.Exists(path))
            path = Path.Combine(AppContext.BaseDirectory, "wanted-alert.wav");
        if (!File.Exists(path)) return;
        _ = Task.Run(() => PlayFile(path));
    }

    static void PlayFile(string path)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                PlaySound(path, IntPtr.Zero, 0x00020001);
                return;
            }

            foreach (string player in new[] { "paplay", "pw-play", "aplay" })
            {
                try
                {
                    using var proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = player,
                        Arguments = $"\"{path}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    if (proc is not null) return;
                }
                catch { /* try next */ }
            }
        }
        catch
        {
            // Alerts must never take down the UI.
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);
}
