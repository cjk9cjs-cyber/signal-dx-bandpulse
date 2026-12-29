using Avalonia.Media.Imaging;
using SkiaSharp;
using Svg.Skia;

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
                string svgPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Flags", file + ".svg");
                if (File.Exists(svgPath))
                    bmp = RasterizeSvg(svgPath);
            }
            catch { bmp = null; }
            Cache[key] = bmp;
            return bmp;
        }
    }

    static Bitmap? RasterizeSvg(string path)
    {
        using var svg = new SKSvg();
        if (svg.Load(path) is null || svg.Picture is null) return null;
        var bounds = svg.Picture.CullRect;
        int width = Math.Max(1, (int)Math.Ceiling(bounds.Width));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height));
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawPicture(svg.Picture);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = new MemoryStream();
        data.SaveTo(stream);
        stream.Position = 0;
        return new Bitmap(stream);
    }
}
