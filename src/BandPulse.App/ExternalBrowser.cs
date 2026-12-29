using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BandPulse;

static class ExternalBrowser
{
    public static bool Open(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }

            if (TryStart("xdg-open", url) || TryStart("gio", "open", url) || TryStart("sensible-browser", url))
                return true;

            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool TryStart(string fileName, params string[] args)
    {
        try
        {
            var start = new ProcessStartInfo(fileName) { UseShellExecute = false };
            foreach (string arg in args)
                start.ArgumentList.Add(arg);
            Process.Start(start);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
