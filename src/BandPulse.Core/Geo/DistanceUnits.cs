namespace BandPulse.Geo;

/// <summary>
/// Distance display and radius choices. Radius is stored internally in miles.
/// </summary>
public static class DistanceUnits
{
    public const string Miles = "mi";
    public const string Kilometers = "km";
    public const double KmPerMile = 1.609344;
    public const int WorldwideMiles = 10500;
    public const int WholeFeedSquareLimit = 200;

    public static readonly int[] MileChoices = [100, 250, 500, 1000, 2500, 5000, 10500];
    public static readonly int[] KilometerChoices = [150, 400, 800, 1600, 4000, 8000, 17000];

    public static string Normalize(string? unit) =>
        string.Equals(unit, Kilometers, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(unit, "kilometer", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(unit, "kilometre", StringComparison.OrdinalIgnoreCase)
            ? Kilometers
            : Miles;

    public static bool IsKilometers(string? unit) => Normalize(unit) == Kilometers;

    public static IReadOnlyList<int> Choices(string? unit) =>
        IsKilometers(unit) ? KilometerChoices : MileChoices;

    public static double MilesToKm(double miles) => miles * KmPerMile;

    public static double KmToMiles(double km) => km / KmPerMile;

    public static double ToDisplay(double miles, string? unit) =>
        IsKilometers(unit) ? MilesToKm(miles) : miles;

    public static int DisplayRadius(int radiusMiles, string? unit)
    {
        var choices = Choices(unit);
        double shown = ToDisplay(radiusMiles, unit);
        return choices.OrderBy(c => Math.Abs(c - shown)).First();
    }

    public static int RadiusMilesFromChoice(int displayed, string? unit)
    {
        if (IsKilometers(unit))
        {
            int km = KilometerChoices.Contains(displayed)
                ? displayed
                : KilometerChoices.OrderBy(c => Math.Abs(c - displayed)).First();
            int index = Array.IndexOf(KilometerChoices, km);
            return MileChoices[index];
        }

        return MileChoices.Contains(displayed)
            ? displayed
            : MileChoices.OrderBy(c => Math.Abs(c - displayed)).First();
    }

    public static int SnapMiles(int radiusMiles) =>
        MileChoices.OrderBy(c => Math.Abs(c - radiusMiles)).First();

    public static string FormatRadius(int radiusMiles, string? unit)
    {
        string u = Normalize(unit);
        return $"{DisplayRadius(radiusMiles, u)} {u}";
    }

    public static string FormatDistance(double? miles, string? unit)
    {
        if (miles is null) return "";
        return Math.Round(ToDisplay(miles.Value, unit)).ToString();
    }

    public static string ColumnHeader(string? unit) => Normalize(unit);

    public static bool UseWholeFeed(int radiusMiles, int squareCount) =>
        radiusMiles >= 2500 || squareCount > WholeFeedSquareLimit;
}
