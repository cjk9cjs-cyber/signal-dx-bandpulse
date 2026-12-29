using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse.Log;

public sealed class LogMatcher
{
    readonly HashSet<string> _calls = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _grids = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<int> _dxcc = [];
    readonly HashSet<string> _countries = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _dxccBand = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _countryBand = new(StringComparer.OrdinalIgnoreCase);

    public bool HasLog { get; private set; }

    public void Rebuild(IEnumerable<AdifRecord> records)
    {
        _calls.Clear();
        _grids.Clear();
        _dxcc.Clear();
        _countries.Clear();
        _dxccBand.Clear();
        _countryBand.Clear();
        int n = 0;
        foreach (var rec in records)
        {
            n++;
            if (rec.Call.Length > 0) _calls.Add(rec.Call);
            string? g4 = Maidenhead.Square4(rec.Grid);
            if (g4 is not null) _grids.Add(g4);
            int? dxcc = rec.Dxcc ?? DxccCatalog.IdOf(rec.Country) ?? DxccCatalog.IdOf(CallsignCountry.FromCall(rec.Call));
            string country = rec.Country;
            if (string.IsNullOrWhiteSpace(country) && dxcc is int id)
                country = DxccCatalog.NameOf(id) ?? "";
            if (dxcc is int d)
            {
                _dxcc.Add(d);
                if (rec.Band.Length > 0) _dxccBand.Add($"{d}|{rec.Band}");
            }
            if (country.Length > 0)
            {
                _countries.Add(country);
                if (rec.Band.Length > 0) _countryBand.Add($"{country}|{rec.Band}");
            }
        }
        HasLog = n > 0;
    }

    public (string Mark, bool Needed) Classify(string call, string band, string? grid, string? country, int? dxcc)
    {
        if (!HasLog) return ("", false);

        int? entity = dxcc ?? DxccCatalog.IdOf(country) ?? DxccCatalog.IdOf(CallsignCountry.FromCall(call));
        string label = country ?? "";
        if (entity is int id)
            label = DxccCatalog.NameOf(id) ?? label;

        bool workedCall = call.Length > 0 && _calls.Contains(call);
        bool workedCountry = entity is int e ? _dxcc.Contains(e) : label.Length > 0 && _countries.Contains(label);
        bool workedCountryBand = entity is int eb
            ? _dxccBand.Contains($"{eb}|{band}")
            : label.Length > 0 && _countryBand.Contains($"{label}|{band}");
        string? g4 = Maidenhead.Square4(grid);
        bool workedGrid = g4 is not null && _grids.Contains(g4);

        if (!workedCountry) return ("New country", true);
        if (!workedCountryBand) return ("New on band", true);
        if (g4 is not null && !workedGrid) return ("New grid", false);
        if (workedCall) return ("Worked", false);
        return ("Worked country", false);
    }
}
