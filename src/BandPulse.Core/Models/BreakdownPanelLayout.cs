namespace BandPulse.Models;

/// <summary>
/// Modest breakdown panel sizing. Null user choice means auto:
/// show the panel on wide windows and hide it when the spots table needs the room.
/// </summary>
public static class BreakdownPanelLayout
{
    public const double AutoHideBelowWidth = 1400;
    public const double ShortWindowHeight = 800;
    public const double DefaultWidth = 220;
    public const double MinWidth = 180;
    public const double MaxWidth = 300;

    public static bool IsOpen(bool? userChoice, double windowWidth) =>
        userChoice ?? windowWidth >= AutoHideBelowWidth;

    public static double ClampWidth(double? saved)
    {
        double width = saved ?? DefaultWidth;
        if (double.IsNaN(width) || double.IsInfinity(width))
            width = DefaultWidth;
        return Math.Clamp(width, MinWidth, MaxWidth);
    }

    public static bool PreferSpotsHeight(double windowHeight) =>
        windowHeight > 0 && windowHeight < ShortWindowHeight;
}
