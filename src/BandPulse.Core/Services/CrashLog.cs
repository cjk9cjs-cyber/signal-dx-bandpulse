namespace BandPulse.Services;

public static class CrashLog
{
    static readonly object Gate = new();

    public static void Write(Exception exception, string source)
    {
        try
        {
            string path = AppPaths.CrashLogFile;
            string text =
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}{Environment.NewLine}" +
                exception + Environment.NewLine + Environment.NewLine;
            lock (Gate)
                File.AppendAllText(path, text);
        }
        catch
        {
            // Crash logging must never throw.
        }
    }
}
