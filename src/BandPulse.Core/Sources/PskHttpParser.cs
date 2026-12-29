using System.Globalization;
using System.Xml.Linq;
using BandPulse.Band;
using BandPulse.Models;

namespace BandPulse.Sources;

public static class PskHttpParser
{
    public static IReadOnlyList<Spot> Parse(string xml)
    {
        var spots = new List<Spot>();
        if (string.IsNullOrWhiteSpace(xml)) return spots;

        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch { return spots; }

        foreach (var el in doc.Descendants("receptionReport"))
        {
            string sender = Attr(el, "senderCallsign").ToUpperInvariant();
            string receiver = Attr(el, "receiverCallsign").ToUpperInvariant();
            if (sender.Length == 0 || receiver.Length == 0) continue;

            long.TryParse(Attr(el, "frequency"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long freq);
            int? snr = int.TryParse(Attr(el, "sNR"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int snrVal)
                ? snrVal : null;
            long t = long.TryParse(Attr(el, "flowStartSeconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long tVal)
                ? tVal : 0;
            string mode = BandPlan.NormalizeMode(Attr(el, "mode"));
            string band = BandPlan.BandFromHz(freq);

            spots.Add(new Spot
            {
                Id = $"pskhttp:{sender}:{receiver}:{freq}:{t}",
                Source = SpotSourceKind.PskReporter,
                SourceName = "PSK Reporter",
                Utc = t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : DateTime.UtcNow,
                Band = band,
                Mode = mode,
                FrequencyHz = freq,
                SnrDb = snr,
                SenderCall = sender,
                SenderGrid = Attr(el, "senderLocator").ToUpperInvariant(),
                ReceiverCall = receiver,
                ReceiverGrid = Attr(el, "receiverLocator").ToUpperInvariant(),
                Arrival = SpotArrival.HttpBootstrap
            });
        }

        return spots;
    }

    static string Attr(XElement el, string name) => (string?)el.Attribute(name) ?? "";
}
