using System.Net;
using System.Net.Sockets;
using System.Text;
using BandPulse.Models;
using BandPulse.Sources;
using Xunit;

namespace BandPulse.Tests;

public class DxFeedConnectTests
{
    [Fact]
    public async Task Connect_skips_an_address_that_closes_before_the_prompt()
    {
        using var dead = new TcpListener(IPAddress.Loopback, 0);
        using var live = new TcpListener(IPAddress.Loopback, 0);
        dead.Start();
        live.Start();
        int deadPort = ((IPEndPoint)dead.LocalEndpoint).Port;
        int livePort = ((IPEndPoint)live.LocalEndpoint).Port;

        var deadTask = Task.Run(async () =>
        {
            using var client = await dead.AcceptTcpClientAsync();
            client.Close();
        });
        var liveTask = Task.Run(async () =>
        {
            using var client = await live.AcceptTcpClientAsync();
            var bytes = Encoding.ASCII.GetBytes("Please enter your call: ");
            await client.GetStream().WriteAsync(bytes);
            await Task.Delay(500);
        });

        using var session = await DxFeedConnect.OpenAsync(
        [
            new IPEndPoint(IPAddress.Loopback, deadPort),
            new IPEndPoint(IPAddress.Loopback, livePort)
        ], CancellationToken.None);

        string prompt = Encoding.ASCII.GetString(session.Prefetch);
        Assert.Equal("Please enter your call: ", prompt);
        await Task.WhenAll(deadTask, liveTask);
    }

    [Fact]
    public async Task Handshake_logs_in_when_the_prompt_has_no_newline()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string? login = null;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var prompt = Encoding.ASCII.GetBytes("Please enter your call: ");
            await stream.WriteAsync(prompt);
            var buf = new byte[64];
            int n = await stream.ReadAsync(buf);
            login = Encoding.ASCII.GetString(buf, 0, n).Trim();
            var reply = Encoding.ASCII.GetBytes("Hello\r\nDX de W1AW: 14025.0 K1ABC CW 12 dB 1200Z\r\n");
            await stream.WriteAsync(reply);
            await Task.Delay(1500);
        });

        await using var source = new DxFeedSource();
        var spot = new TaskCompletionSource<Spot>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SpotReceived += s => spot.TrySetResult(s);
        await source.StartAsync(new AppSettings
        {
            MyCall = "K9CJS-9",
            DxFeedsEnabled = true,
            DxFeedServers =
            [
                new DxFeedServer { Name = "Local RBN", Host = "127.0.0.1", Port = port, Enabled = true }
            ]
        }, CancellationToken.None);

        var finished = await Task.WhenAny(spot.Task, Task.Delay(8000));
        Assert.Same(spot.Task, finished);
        Assert.Equal("K1ABC", (await spot.Task).SenderCall);
        Assert.Equal("K9CJS-9", login);
        await source.StopAsync();
        await server;
    }
}