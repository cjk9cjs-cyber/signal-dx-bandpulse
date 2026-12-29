namespace BandPulse.Data;

/// <summary>Reads text files compiled into BandPulse.Core as embedded resources.</summary>
public static class BundledData
{
    public static IEnumerable<string> Lines(string fileName)
    {
        using var stream = typeof(BundledData).Assembly.GetManifestResourceStream("BandPulse.Data." + fileName);
        if (stream is null) yield break;

        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            yield return line;
    }
}
