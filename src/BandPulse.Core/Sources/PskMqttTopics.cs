using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Sources;

public static class PskMqttTopics
{
    public const string WholeFeed = "pskr/filter/v2/#";

    public static bool UseWholeFeed(AppSettings settings, int squareCount) =>
        DistanceUnits.UseWholeFeed(settings.RadiusMiles, squareCount);

    public static IReadOnlyList<string> ForSettings(AppSettings settings)
    {
        var squares = Maidenhead.SquaresCovering(settings.MyGrid, settings.RadiusMiles);
        if (UseWholeFeed(settings, squares.Count))
            return [WholeFeed];

        var topics = new List<string>(squares.Count * 2);
        foreach (string square in squares)
        {
            topics.Add($"pskr/filter/v2/+/+/+/+/{square}/#");
            topics.Add($"pskr/filter/v2/+/+/+/+/+/{square}/#");
        }
        return topics;
    }

    public static string CoverageLabel(AppSettings settings)
    {
        var squares = Maidenhead.SquaresCovering(settings.MyGrid, settings.RadiusMiles);
        return UseWholeFeed(settings, squares.Count) ? "whole feed" : $"{squares.Count} grids";
    }
}
