using System.Net;
using System.Text;
using System.Text.Json;
using BandPulse.Models;
using BandPulse.Qrz;
using Xunit;

namespace BandPulse.Tests;

public class QrzXmlTests
{
    const string LoginXml = """
        <?xml version="1.0"?>
        <QRZDatabase version="1.34" xmlns="http://xmldata.qrz.com">
          <Session>
            <Key>session-key</Key>
            <Count>12</Count>
          </Session>
        </QRZDatabase>
        """;

    const string CallXml = """
        <?xml version="1.0"?>
        <QRZDatabase version="1.34" xmlns="http://xmldata.qrz.com">
          <Callsign>
            <call>W1AW</call>
            <fname>HIRAM</fname>
            <name>MAXIM</name>
            <addr1>225 MAIN ST</addr1>
            <addr2>NEWINGTON</addr2>
            <state>CT</state>
            <zip>06111</zip>
            <country>United States</country>
            <grid>FN31pr</grid>
            <county>Hartford</county>
            <dxcc>291</dxcc>
            <image>https://example.test/w1aw.jpg</image>
            <cqzone>5</cqzone>
          </Callsign>
          <Session>
            <Key>session-key</Key>
          </Session>
        </QRZDatabase>
        """;

    [Fact]
    public void Parser_reads_name_qth_grid_photo_and_other_fields()
    {
        var parsed = QrzXmlClient.ParseLookup(CallXml, "W1AW");
        Assert.True(parsed.Ok);
        Assert.NotNull(parsed.Record);
        Assert.Equal("W1AW", parsed.Record!.Call);
        Assert.Equal("HIRAM MAXIM", parsed.Record.Name);
        Assert.Equal("225 MAIN ST, NEWINGTON, 06111", parsed.Record.Qth);
        Assert.Equal("CT", parsed.Record.State);
        Assert.Equal("United States", parsed.Record.Country);
        Assert.Equal("FN31pr", parsed.Record.Grid);
        Assert.Equal("https://example.test/w1aw.jpg", parsed.Record.ImageUrl);
        Assert.Contains(parsed.Record.Fields, f => f.Label == "County" && f.Value == "Hartford");
        Assert.Contains(parsed.Record.Fields, f => f.Label == "DXCC" && f.Value == "291");
        Assert.Contains(parsed.Record.Fields, f => f.Label == "CQ zone" && f.Value == "5");
    }

    [Fact]
    public async Task Lookup_caches_the_call_and_does_not_repeat_the_request()
    {
        var handler = new ScriptedHandler(LoginXml, CallXml);
        var client = new QrzXmlClient(handler);
        var first = await client.LookupAsync("w1aw/p", "user", "secret");
        var second = await client.LookupAsync("W1AW", "user", "secret");
        Assert.True(first.Ok);
        Assert.True(second.Ok);
        Assert.Equal("cached", second.Message);
        Assert.Equal(2, handler.Bodies.Count);
        Assert.Contains("callsign=W1AW", handler.Bodies[1]);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(first.Record));
    }

    [Fact]
    public async Task Expired_session_logs_in_again()
    {
        const string expired = """
            <?xml version="1.0"?>
            <QRZDatabase xmlns="http://xmldata.qrz.com">
              <Session><Error>Session Timeout</Error></Session>
            </QRZDatabase>
            """;
        var handler = new ScriptedHandler(LoginXml, expired, LoginXml, CallXml);
        var client = new QrzXmlClient(handler);
        var result = await client.LookupAsync("W1AW", "user", "secret");
        Assert.True(result.Ok);
        Assert.Equal("FN31pr", result.Record!.Grid);
        Assert.Equal(4, handler.Bodies.Count);
    }

    [Fact]
    public async Task Login_failure_returns_the_qrz_error()
    {
        const string failed = """
            <?xml version="1.0"?>
            <QRZDatabase xmlns="http://xmldata.qrz.com">
              <Session><Error>Username/password incorrect</Error></Session>
            </QRZDatabase>
            """;
        var client = new QrzXmlClient(new ScriptedHandler(failed));
        var result = await client.TestLoginAsync("user", "bad");
        Assert.False(result.Ok);
        Assert.Contains("Username/password incorrect", result.Message);
    }

    [Fact]
    public void Secret_store_round_trips_and_settings_json_has_no_password()
    {
        string dir = Path.Combine(Path.GetTempPath(), "BandPulse-qrz-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new QrzSecretStore(dir);
            store.Save("not-a-real-password");
            Assert.True(store.HasPassword);
            Assert.Equal("not-a-real-password", store.Load());
            string packed = File.ReadAllText(Path.Combine(dir, "qrz-login.bin"));
            Assert.DoesNotContain("not-a-real-password", packed);

            var settings = new AppSettings { QrzUsername = "N0CALL", QrzFillDxGrids = false };
            string json = JsonSerializer.Serialize(settings);
            Assert.Contains("N0CALL", json);
            Assert.DoesNotContain("not-a-real-password", json);
            Assert.DoesNotContain("QrzPassword", json);
            Assert.False(settings.QrzFillDxGrids);

            store.Clear();
            Assert.False(store.HasPassword);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp cleanup */ }
        }
    }

    [Fact]
    public void Grid_fill_queue_spaces_lookups_and_skips_duplicates()
    {
        var queue = new QrzGridFillQueue();
        Assert.True(queue.Enqueue("K1ABC/P"));
        Assert.False(queue.Enqueue("K1ABC"));
        Assert.True(queue.Enqueue("W1AW"));
        var start = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(queue.TryTake(start, out string first));
        Assert.Equal("K1ABC", first);
        Assert.False(queue.TryTake(start.AddSeconds(1), out _));
        Assert.True(queue.TryTake(start.AddSeconds(3), out string second));
        Assert.Equal("W1AW", second);
        queue.MarkFinished("W1AW");
        Assert.False(queue.Enqueue("W1AW"));
    }

    sealed class ScriptedHandler : HttpMessageHandler
    {
        readonly Queue<string> _responses;
        public List<string> Bodies { get; } = [];

        public ScriptedHandler(params string[] responses) => _responses = new Queue<string>(responses);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            string xml = _responses.Count > 0 ? _responses.Dequeue() : "";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(xml, Encoding.UTF8, "application/xml")
            };
        }
    }
}
