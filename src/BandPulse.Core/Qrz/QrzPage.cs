namespace BandPulse.Qrz;

/// <summary>
/// Builds the public QRZ callsign page. Portable suffixes such as /P are
/// dropped; a slash that is part of the call is kept and URL-encoded.
/// </summary>
public static class QrzPage
{
    static readonly HashSet<string> PortableSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "P", "M", "QRP", "A", "MM", "AM", "LH"
    };

    public static string NormalizeCall(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return "";
        string call = callsign.Trim().ToUpperInvariant();
        if (call.EndsWith(" ~", StringComparison.Ordinal))
            call = call[..^2].Trim();
        call = call.TrimEnd('~').Trim();

        int slash = call.IndexOf('/');
        if (slash > 0 && slash < call.Length - 1)
        {
            string right = call[(slash + 1)..];
            if (PortableSuffixes.Contains(right))
                return call[..slash];
        }
        return call;
    }

    public static string BrowserUrl(string? callsign)
    {
        string call = NormalizeCall(callsign);
        return string.IsNullOrEmpty(call)
            ? "https://www.qrz.com/"
            : $"https://www.qrz.com/db/{Uri.EscapeDataString(call)}";
    }
}
