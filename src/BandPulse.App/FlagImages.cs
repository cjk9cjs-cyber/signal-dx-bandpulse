using Avalonia.Media.Imaging;

namespace BandPulse;

static class FlagImages
{
    static readonly Dictionary<string, Bitmap?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Bitmap? Get(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out Bitmap? cached)) return cached;
            Bitmap? bmp = null;
            try
            {
                string file = key.Trim().ToLowerInvariant();
                string pngPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Flags", file + ".png");
                if (File.Exists(pngPath))
                    bmp = new Bitmap(pngPath);
            }
            catch { bmp = null; }
            Cache[key] = bmp;
            return bmp;
        }
    }
}
