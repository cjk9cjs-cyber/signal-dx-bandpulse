using System.Collections.Concurrent;
using System.Net.Http;
using System.Xml.Linq;

namespace BandPulse.Qrz;

/// <summary>
/// QRZ XML Data Service client. A login and an XML subscription are required.
/// Lookups are cached for the life of the process.
/// </summary>
public sealed class QrzXmlClient
{
    public const string Agent = "BandPulse/1.0.4";
    static readonly Uri Endpoint = new("https://xmldata.qrz.com/xml/current/");

    readonly HttpClient _http;
    readonly ConcurrentDictionary<string, QrzCallRecord> _cache = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _gate = new(1, 1);
    string? _sessionKey;
    string? _sessionUser;

    public QrzXmlClient(HttpMessageHandler? handler = null)
    {
        if (handler is null)
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        }
        else
        {
            _http = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
        }
    }

    public int CacheCount => _cache.Count;

    public void ClearSession()
    {
        _sessionKey = null;
        _sessionUser = null;
    }

    public void ClearCache() => _cache.Clear();

    public async Task<(bool Ok, string Message)> TestLoginAsync(
        string username, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return (false, "Enter a QRZ username and password.");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ClearSession();
            return await LoginAsync(username.Trim(), password, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return (false, "QRZ: " + ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(bool Ok, QrzCallRecord? Record, string Message)> LookupAsync(
        string callsign, string username, string password, CancellationToken ct = default)
    {
        string call = QrzPage.NormalizeCall(callsign);
        if (string.IsNullOrEmpty(call))
            return (false, null, "No callsign");

        if (_cache.TryGetValue(call, out var cached))
            return (true, cached, "cached");

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return (false, null, "Save a QRZ username and password in Settings 뿯↽ QRZ.");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(call, out cached))
                return (true, cached, "cached");

            if (string.IsNullOrEmpty(_sessionKey) ||
                !string.Equals(_sessionUser, username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                var login = await LoginAsync(username.Trim(), password, ct).ConfigureAwait(false);
                if (!login.Ok)
                    return (false, null, login.Message);
            }

            var result = await FetchCallAsync(call, ct).ConfigureAwait(false);
            if (!result.Ok && IsSessionError(result.Message))
            {
                ClearSession();
                var login = await LoginAsync(username.Trim(), password, ct).ConfigureAwait(false);
                if (!login.Ok)
                    return (false, null, login.Message);
                result = await FetchCallAsync(call, ct).ConfigureAwait(false);
            }

            if (result is { Ok: true, Record: not null })
                _cache[call] = result.Record;

            return result;
        }
        catch (Exception ex)
        {
            return (false, null, "QRZ: " + ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    async Task<(bool Ok, string Message)> LoginAsync(string username, string password, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username,
            ["password"] = password,
            ["agent"] = Agent
        });
        using var resp = await _http.PostAsync(Endpoint, content, ct).ConfigureAwait(false);
        string xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var parsed = ParseSession(xml);
        if (!string.IsNullOrEmpty(parsed.Error))
            return (false, "QRZ: " + parsed.Error);
        if (string.IsNullOrEmpty(parsed.Key))
            return (false, "QRZ: login failed (no session key). In-app details need a QRZ XML subscription.");
        _sessionKey = parsed.Key;
        _sessionUser = username;
        return (true, "QRZ login worked. XML lookups are available.");
    }

    async Task<(bool Ok, QrzCallRecord? Record, string Message)> FetchCallAsync(string call, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_sessionKey))
            return (false, null, "QRZ: no session");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["s"] = _sessionKey,
            ["callsign"] = call
        });
        using var resp = await _http.PostAsync(Endpoint, content, ct).ConfigureAwait(false);
        string xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseLookup(xml, call);
    }

    public static (string? Key, string? Error) ParseSession(string xml)
    {
        var doc = XDocument.Parse(xml);
        return (SessionValue(doc, "Key"), SessionValue(doc, "Error"));
    }

    public static (bool Ok, QrzCallRecord? Record, string Message) ParseLookup(string xml, string requestedCall)
    {
        var doc = XDocument.Parse(xml);
        string? sessionError = SessionValue(doc, "Error");
        if (!string.IsNullOrEmpty(sessionError) &&
            doc.Descendants().All(e => !e.Name.LocalName.Equals("Callsign", StringComparison.OrdinalIgnoreCase)))
            return (false, null, "QRZ: " + sessionError);

        var callNode = doc.Descendants().FirstOrDefault(e =>
            e.Name.LocalName.Equals("Callsign", StringComparison.OrdinalIgnoreCase));
        if (callNode is null)
        {
            if (!string.IsNullOrEmpty(sessionError))
                return (false, null, "QRZ: " + sessionError);
            return (false, null, $"QRZ: {requestedCall} not found");
        }

        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in callNode.Elements())
        {
            string value = (child.Value ?? "").Trim();
            if (value.Length == 0) continue;
            raw[child.Name.LocalName] = value;
        }

        string Get(string name) => raw.TryGetValue(name, out string? value) ? value : "";
        string returned = Get("call");
        if (returned.Length == 0) returned = requestedCall;

        string name = string.Join(" ", new[] { Get("fname"), Get("name") }.Where(s => s.Length > 0));
        if (name.Length == 0) name = Get("attn");
        string qth = string.Join(", ", new[] { Get("addr1"), Get("addr2"), Get("zip") }.Where(s => s.Length > 0));

        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "call", "fname", "name", "addr1", "addr2", "zip", "state", "country", "grid", "image"
        };
        var fields = new List<QrzField>
        {
            Field("Call", returned),
            Field("Name", name),
            Field("QTH", qth),
            Field("State", Get("state")),
            Field("Country", Get("country")),
            Field("Grid", Get("grid"))
        };
        foreach (var pair in raw.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (shown.Contains(pair.Key)) continue;
            fields.Add(Field(LabelFor(pair.Key), pair.Value));
        }

        var record = new QrzCallRecord
        {
            Call = returned,
            Name = name,
            Qth = qth,
            State = Get("state"),
            Country = Get("country"),
            Grid = Get("grid"),
            ImageUrl = Get("image"),
            Fields = fields.Where(f => f.Value.Length > 0).ToList(),
            Raw = raw
        };
        return (true, record, "OK");
    }

    static QrzField Field(string label, string value) => new() { Label = label, Value = value };

    static string LabelFor(string key) => key.ToLowerInvariant() switch
    {
        "dxcc" => "DXCC",
        "county" => "County",
        "lat" => "Latitude",
        "lon" => "Longitude",
        "cqzone" => "CQ zone",
        "ituzone" => "ITU zone",
        "iota" => "IOTA",
        "qslmgr" => "QSL manager",
        "email" => "Email",
        "class" => "License class",
        "lotw" => "LoTW",
        "eqsl" => "eQSL",
        "mqsl" => "Mail QSL",
        "born" => "Born",
        "aliases" => "Aliases",
        "p_call" => "Previous call",
        "url" => "Web",
        "bio" => "Bio",
        "imageinfo" => "Photo note",
        "attn" => "Attention",
        "nickname" => "Nickname",
        "land" => "DXCC land",
        "efdate" => "License start",
        "expdate" => "License end",
        "moddate" => "Updated",
        "GMTOffset" => "GMT offset",
        "timezone" => "Time zone",
        "dst" => "DST",
        _ => key
    };

    static bool IsSessionError(string message) =>
        message.Contains("Session", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Timeout", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Invalid session", StringComparison.OrdinalIgnoreCase);

    static string? SessionValue(XDocument doc, string localName) =>
        doc.Descendants().FirstOrDefault(e =>
            e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase)
            && e.Parent is not null
            && e.Parent.Name.LocalName.Equals("Session", StringComparison.OrdinalIgnoreCase))
            ?.Value?.Trim();
}
