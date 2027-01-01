namespace BandPulse.Services;

/// <summary>
/// Remembers alerts already played so a station or country does not beep again
/// while its spots stay in the window, and so spots already present at startup
/// or log import stay silent.
/// </summary>
public sealed class AlertMemory
{
    readonly HashSet<string> _wanted = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _countries = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();

    public bool TryWanted(string call, string band)
    {
        if (string.IsNullOrWhiteSpace(call)) return false;
        lock (_gate) return _wanted.Add(WantedKey(call, band));
    }

    public bool TryCountry(string country, string band)
    {
        if (string.IsNullOrWhiteSpace(country)) return false;
        lock (_gate) return _countries.Add(CountryKey(country, band));
    }

    public void RememberWanted(string call, string band)
    {
        if (string.IsNullOrWhiteSpace(call)) return;
        lock (_gate) _wanted.Add(WantedKey(call, band));
    }

    public void RememberCountry(string country, string band)
    {
        if (string.IsNullOrWhiteSpace(country)) return;
        lock (_gate) _countries.Add(CountryKey(country, band));
    }

    public void ClearCountries()
    {
        lock (_gate) _countries.Clear();
    }

    static string WantedKey(string call, string band) =>
        call.Trim().ToUpperInvariant() + "|" + (band ?? "").Trim().ToLowerInvariant();

    static string CountryKey(string country, string band) =>
        country.Trim().ToUpperInvariant() + "|" + (band ?? "").Trim().ToLowerInvariant();
}
