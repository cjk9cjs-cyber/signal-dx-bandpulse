namespace BandPulse.Models;

public sealed class SpotColumnSetting
{
    public string Key { get; set; } = "";
    public double Width { get; set; }
    public int Order { get; set; }
    public bool Visible { get; set; } = true;
}

/// <summary>
/// Default spot-table columns and the saved layout merged back onto them.
/// </summary>
public static class SpotColumnLayout
{
    public const double MinWidth = 36;
    public const double MaxWidth = 800;

    public static readonly (string Key, double Width)[] Defaults =
    [
        ("Utc", 70),
        ("Call", 90),
        ("Grid", 70),
        ("Flag", 140),
        ("Snr", 44),
        ("Miles", 50),
        ("Bearing", 50),
        ("Mode", 55),
        ("Source", 120),
        ("Log", 100)
    ];

    public static List<SpotColumnSetting> Normalize(IEnumerable<SpotColumnSetting>? saved)
    {
        var known = new Dictionary<string, (double Width, int Order, bool Visible)>(StringComparer.OrdinalIgnoreCase);
        if (saved is not null)
        {
            foreach (var item in saved)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Key)) continue;
                if (!Defaults.Any(d => d.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase))) continue;
                double width = item.Width;
                if (double.IsNaN(width) || width < MinWidth || width > MaxWidth)
                    width = DefaultWidth(item.Key);
                known[item.Key] = (width, item.Order, item.Visible);
            }
        }

        var ordered = Defaults
            .Select((d, index) =>
            {
                if (known.TryGetValue(d.Key, out var savedItem))
                    return new SpotColumnSetting
                    {
                        Key = d.Key,
                        Width = savedItem.Width,
                        Order = savedItem.Order,
                        Visible = savedItem.Visible
                    };
                return new SpotColumnSetting
                {
                    Key = d.Key,
                    Width = d.Width,
                    Order = index,
                    Visible = true
                };
            })
            .OrderBy(s => s.Order)
            .ThenBy(s => IndexOf(s.Key))
            .ToList();

        if (ordered.All(s => !s.Visible) && ordered.Count > 0)
            ordered[0].Visible = true;

        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Order = i;
        return ordered;
    }

    /// <summary>
    /// Grows the last visible column so the table fills the available width.
    /// Saved widths stay unchanged when the columns already fill the table.
    /// </summary>
    public static double StretchedWidth(double savedWidth, double otherVisibleWidth, double availableWidth)
    {
        double saved = Math.Max(MinWidth, savedWidth);
        double unused = availableWidth - otherVisibleWidth - saved;
        if (unused <= 1) return saved;
        return saved + unused;
    }

    public static double DefaultWidth(string key)
    {
        foreach (var item in Defaults)
        {
            if (item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return item.Width;
        }
        return 80;
    }

    static int IndexOf(string key)
    {
        for (int i = 0; i < Defaults.Length; i++)
        {
            if (Defaults[i].Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return Defaults.Length;
    }
}
