using System.Globalization;
using BandPulse.Band;
using BandPulse.Geo;

namespace BandPulse.Log;

public static class AdifParser
{
    public static IReadOnlyList<AdifRecord> Parse(string text)
    {
        var records = new List<AdifRecord>();
        if (string.IsNullOrWhiteSpace(text)) return records;

        int headerEnd = IndexOfTag(text, "EOH");
        string body = headerEnd >= 0 ? text[(headerEnd + 5)..] : text;

        foreach (string chunk in SplitRecords(body))
        {
            var fields = ParseRecord(chunk);
            var rec = FromFields(fields);
            if (rec is not null) records.Add(rec);
        }
        return records;
    }

    static IEnumerable<string> SplitRecords(string body)
    {
        int start = 0;
        while (start < body.Length)
        {
            int eor = IndexOfTag(body, "EOR", start);
            if (eor < 0)
            {
                if (body[start..].Contains('<'))
                    yield return body[start..];
                yield break;
            }
            yield return body[start..eor];
            start = eor + 5;
        }
    }

    static Dictionary<string, string> ParseRecord(string record)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        while (index < record.Length)
        {
            if (record[index] != '<')
            {
                index++;
                continue;
            }
            int close = record.IndexOf('>', index);
            if (close < 0) break;
            string tag = record[(index + 1)..close];
            int colon = tag.IndexOf(':');
            if (colon <= 0)
            {
                index = close + 1;
                continue;
            }
            string name = tag[..colon];
            string lenPart = tag[(colon + 1)..];
            int typeColon = lenPart.IndexOf(':');
            if (typeColon >= 0) lenPart = lenPart[..typeColon];
            if (!int.TryParse(lenPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int length) || length < 0)
            {
                index = close + 1;
                continue;
            }
            int valueStart = close + 1;
            if (valueStart + length > record.Length) length = Math.Max(0, record.Length - valueStart);
            string value = record.Substring(valueStart, length).Trim();
            values[name] = value;
            index = valueStart + length;
        }
        return values;
    }

    static AdifRecord? FromFields(Dictionary<string, string> fields)
    {
        string call = Get(fields, "CALL").ToUpperInvariant();
        if (call.Length == 0) return null;

        string band = Get(fields, "BAND").ToLowerInvariant();
        if (band.Length == 0 && double.TryParse(Get(fields, "FREQ"), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz))
            band = BandPlan.BandFromMhz(mhz);

        string mode = Get(fields, "MODE").ToUpperInvariant();
        string sub = Get(fields, "SUBMODE").ToUpperInvariant();
        if (sub is "FT8" or "FT4") mode = sub;
        else if (mode == "MFSK" && sub.Length > 0) mode = sub;
        mode = BandPlan.NormalizeMode(mode);

        int? dxcc = int.TryParse(Get(fields, "DXCC"), out int dx) ? dx : null;
        string country = Get(fields, "COUNTRY");
        if (dxcc is int id)
            country = DxccCatalog.NameOf(id) ?? country;
        if (string.IsNullOrWhiteSpace(country))
            country = CallsignCountry.FromCall(call) ?? "";
        dxcc ??= DxccCatalog.IdOf(country);

        return new AdifRecord
        {
            Call = call,
            Band = band,
            Mode = mode,
            Grid = Get(fields, "GRIDSQUARE").ToUpperInvariant(),
            Dxcc = dxcc,
            Country = country,
            State = Get(fields, "STATE").ToUpperInvariant(),
            QslReceived = IsYes(Get(fields, "QSL_RCVD")),
            LotwConfirmed = IsYes(Get(fields, "LOTW_QSL_RCVD")),
            EqslConfirmed = IsYes(Get(fields, "EQSL_QSL_RCVD")),
            QsoDate = Get(fields, "QSO_DATE"),
            TimeOn = Get(fields, "TIME_ON")
        };
    }

    static string Get(Dictionary<string, string> fields, string name) =>
        fields.TryGetValue(name, out var v) ? v : "";

    static bool IsYes(string value) => value.Equals("Y", StringComparison.OrdinalIgnoreCase);

    static int IndexOfTag(string text, string tag, int start = 0)
    {
        string needle = "<" + tag + ">";
        return text.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
    }
}
