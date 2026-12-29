using System.Text.Json;
using BandPulse.Band;
using BandPulse.Models;

namespace BandPulse.Sources;

public static class PskMqttParser
{
    public static Spot? TryParse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("sc", out var sc) || !root.TryGetProperty("rc", out var rc))
                return null;

            long sq = root.TryGetProperty("sq", out var sqEl) && sqEl.TryGetInt64(out var sqVal) ? sqVal : 0;
            long freq = root.TryGetProperty("f", out var fEl) && fEl.TryGetInt64(out var fVal) ? fVal : 0;
            int? snr = root.TryGetProperty("rp", out var rpEl) && rpEl.TryGetInt32(out var rpVal) ? rpVal : null;
            long t = root.TryGetProperty("t_tx", out var txEl) && txEl.TryGetInt64(out var txVal)
                ? txVal
                : root.TryGetProperty("t", out var tEl) && tEl.TryGetInt64(out var tVal) ? tVal : 0;

            string sender = sc.GetString()?.Trim().ToUpperInvariant() ?? "";
            string receiver = rc.GetString()?.Trim().ToUpperInvariant() ?? "";
            if (sender.Length == 0 || receiver.Length == 0) return null;

            string mode = BandPlan.NormalizeMode(root.TryGetProperty("md", out var md) ? md.GetString() : null);
            string band = BandPlan.NormalizeBand(root.TryGetProperty("b", out var b) ? b.GetString() : null, freq);

            return new Spot
            {
                Id = sq > 0 ? $"psk:{sq}" : $"psk:{sender}:{receiver}:{freq}:{t}",
                Source = SpotSourceKind.PskReporter,
                SourceName = "PSK Reporter",
                Utc = t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : DateTime.UtcNow,
                Band = band,
                Mode = mode,
                FrequencyHz = freq,
                SnrDb = snr,
                SenderCall = sender,
                SenderGrid = Read(root, "sl"),
                ReceiverCall = receiver,
                ReceiverGrid = Read(root, "rl"),
                SenderDxcc = ReadInt(root, "sa"),
                ReceiverDxcc = ReadInt(root, "ra"),
                Arrival = SpotArrival.Mqtt
            };
        }
        catch
        {
            return null;
        }
    }

    static string Read(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) ? (el.GetString() ?? "").Trim().ToUpperInvariant() : "";

    static int? ReadInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.TryGetInt32(out int v) ? v : null;
}
