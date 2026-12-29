namespace BandPulse.Qrz;

public sealed class QrzField
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
}

/// <summary>One QRZ XML callsign record, including every field the service returned.</summary>
public sealed class QrzCallRecord
{
    public string Call { get; init; } = "";
    public string Name { get; init; } = "";
    public string Qth { get; init; } = "";
    public string State { get; init; } = "";
    public string Country { get; init; } = "";
    public string Grid { get; init; } = "";
    public string ImageUrl { get; init; } = "";
    public IReadOnlyList<QrzField> Fields { get; init; } = [];
    public IReadOnlyDictionary<string, string> Raw { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
