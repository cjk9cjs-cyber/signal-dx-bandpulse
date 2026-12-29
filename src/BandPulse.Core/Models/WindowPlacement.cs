namespace BandPulse.Models;

public readonly record struct ScreenRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

public static class WindowPlacementGuard
{
    public const double MinVisible = 80;

    public static bool IsOnScreen(WindowPlacement placement, IReadOnlyList<ScreenRect> screens, double minVisible = MinVisible)
    {
        if (screens.Count == 0) return false;
        if (placement.Width < 1 || placement.Height < 1) return false;

        double left = placement.Left;
        double top = placement.Top;
        double right = left + placement.Width;
        double bottom = top + placement.Height;

        foreach (var screen in screens)
        {
            double overlapW = Math.Min(right, screen.Right) - Math.Max(left, screen.X);
            double overlapH = Math.Min(bottom, screen.Bottom) - Math.Max(top, screen.Y);
            if (overlapW >= minVisible && overlapH >= minVisible)
                return true;
        }

        return false;
    }

    public static WindowPlacement Fit(
        WindowPlacement? saved,
        IReadOnlyList<ScreenRect> screens,
        double defaultWidth,
        double defaultHeight,
        double minWidth,
        double minHeight)
    {
        var screen = screens.Count > 0 ? screens[0] : new ScreenRect(0, 0, 1920, 1080);
        double width = ClampSize(saved?.Width ?? defaultWidth, minWidth, screen.Width);
        double height = ClampSize(saved?.Height ?? defaultHeight, minHeight, screen.Height);
        var placed = new WindowPlacement
        {
            Width = width,
            Height = height,
            Maximized = saved?.Maximized == true
        };

        if (saved is not null)
        {
            placed.Left = saved.Left;
            placed.Top = saved.Top;
            placed.Width = ClampSize(saved.Width, minWidth, Math.Max(minWidth, screen.Width));
            placed.Height = ClampSize(saved.Height, minHeight, Math.Max(minHeight, screen.Height));
            if (IsOnScreen(placed, screens))
                return placed;
        }

        placed.Left = screen.X + Math.Max(0, (screen.Width - placed.Width) / 2);
        placed.Top = screen.Y + Math.Max(0, (screen.Height - placed.Height) / 2);
        return placed;
    }

    static double ClampSize(double value, double min, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
            value = min;
        if (max < min) max = min;
        return Math.Clamp(value, min, max);
    }
}
