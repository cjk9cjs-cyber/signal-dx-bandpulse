namespace BandPulse.Geo;

public static class CountryDisplay
{
    public static string Name(string? country, string? state = null)
    {
        if (string.IsNullOrWhiteSpace(country)) return "";
        string name = country.Trim();
        if (!string.IsNullOrWhiteSpace(state) &&
            name is "USA" or "United States" or "Canada")
            return $"{name} {state.Trim().ToUpperInvariant()}";
        return name;
    }
}
