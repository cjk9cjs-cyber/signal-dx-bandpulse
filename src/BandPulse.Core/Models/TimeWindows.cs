namespace BandPulse.Models;

public static class TimeWindows
{
    public static readonly int[] Minutes = [5, 10, 15, 30, 60];

    public static string[] Labels { get; } = Minutes.Select(m => $"{m} min").ToArray();

    public static int Normalize(int minutes) =>
        Minutes.Contains(minutes) ? minutes : 30;

    public static string Label(int minutes) => $"{Normalize(minutes)} min";
}
