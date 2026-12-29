using System.Globalization;
using System.Text.Json;

namespace BandPulse.Solar;

public static class NoaaSolarParser
{
    public static double? ParseKIndex(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

        JsonElement? newest = null;
        DateTime newestTime = DateTime.MinValue;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            DateTime stamp = ReadTime(row) ?? DateTime.MinValue;
            if (newest is null || stamp >= newestTime)
            {
                newest = row;
                newestTime = stamp;
            }
        }

        if (newest is null) return null;
        var last = newest.Value;
        if (last.TryGetProperty("estimated_kp", out var ek) && ek.TryGetDouble(out double ekv)) return ekv;
        if (last.TryGetProperty("kp_index", out var ki) && ki.TryGetDouble(out double kiv)) return kiv;
        return null;
    }

    public static double? ParseSolarFlux(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

        double? flux = null;
        DateTime newestTime = DateTime.MinValue;
        bool sawTimed = false;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            if (!row.TryGetProperty("frequency", out var freq) || !freq.TryGetDouble(out double f) || Math.Abs(f - 2800) >= 1)
                continue;
            if (!row.TryGetProperty("flux", out var fluxEl) || !fluxEl.TryGetDouble(out double value))
                continue;

            DateTime? stamp = ReadTime(row);
            if (stamp is null)
            {
                if (!sawTimed && flux is null) flux = value;
                continue;
            }

            if (!sawTimed || stamp.Value >= newestTime)
            {
                flux = value;
                newestTime = stamp.Value;
                sawTimed = true;
            }
        }
        return flux;
    }

    static DateTime? ReadTime(JsonElement row)
    {
        if (!row.TryGetProperty("time_tag", out var tag) || tag.ValueKind != JsonValueKind.String)
            return null;
        string? text = tag.GetString();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
            return utc;
        return null;
    }
}
