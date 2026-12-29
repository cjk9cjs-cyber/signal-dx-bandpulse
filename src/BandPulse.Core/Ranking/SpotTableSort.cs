namespace BandPulse.Ranking;

/// <summary>
/// Header-click sorting for the spots table. The first click sorts that column.
/// The next click on the same column returns to the view's default order.
/// </summary>
public static class SpotTableSort
{
    public static (string? Key, bool Descending) Next(string? currentKey, bool currentDescending, string clickedKey)
    {
        if (string.IsNullOrWhiteSpace(clickedKey))
            return (currentKey, currentDescending);
        if (!string.Equals(currentKey, clickedKey, StringComparison.OrdinalIgnoreCase))
            return (clickedKey, DefaultDescending(clickedKey));
        return (null, false);
    }

    public static bool DefaultDescending(string key) =>
        key is "Utc" or "Snr" or "Miles" or "Bearing";

    public static List<T> Apply<T>(IReadOnlyList<T> rows, string? key, bool descending, Func<T, IComparable?> selector)
    {
        if (string.IsNullOrWhiteSpace(key) || rows.Count < 2)
            return rows.ToList();

        IOrderedEnumerable<T> ordered = descending
            ? rows.OrderByDescending(row => selector(row) is null).ThenByDescending(selector)
            : rows.OrderBy(row => selector(row) is null).ThenBy(selector);
        return ordered.ToList();
    }
}
