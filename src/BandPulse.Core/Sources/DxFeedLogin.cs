namespace BandPulse.Sources;

/// <summary>
/// DX cluster login prompts. Banner text often contains the word "callsign",
/// so a prompt has to look like an actual login request.
/// </summary>
public static class DxFeedLogin
{
    public static bool LooksLikePrompt(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        string t = line.Trim().ToLowerInvariant();
        if (t.Contains("login refused") || t.Contains("already has")) return false;
        if (t.Contains("real callsigns") || t.Contains("using their")) return false;
        return t is "login:" or "call:" or "callsign:"
            || t.EndsWith("login:")
            || t.EndsWith("callsign:")
            || t.Contains("enter your call")
            || t.Contains("please enter your call")
            || t.Contains("login:");
    }

    public static bool IsRefused(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        string t = line.ToLowerInvariant();
        return t.Contains("login refused")
            || t.Contains("already has a local session")
            || t.Contains("already connected")
            || t.Contains("access denied");
    }

    public static bool SupportsRecentSpots(string? host, string? name)
    {
        string text = $"{host} {name}".ToLowerInvariant();
        if (text.Contains("reversebeacon") || text.Contains("rbn")) return false;
        if (text.Contains("127.0.0.1") || text.Contains("localhost") || text.Contains("skimmer")) return false;
        return true;
    }
}
