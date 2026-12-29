using System.Net;
using System.Net.Sockets;
using BandPulse.Models;
using BandPulse.Sources;
using Xunit;

namespace BandPulse.Tests;

public class DxFeedLocalTests
{
    [Fact]
    public void Local_skimmer_is_recognized_by_loopback_or_name()
    {
        Assert.True(DxFeedLocal.IsLocal(new DxFeedServer { Name = "Local CW Skimmer", Host = "127.0.0.1", Port = 7300 }));
        Assert.True(DxFeedLocal.IsLocal(new DxFeedServer { Name = "Home", Host = "localhost", Port = 7300 }));
        Assert.False(DxFeedLocal.IsLocal(new DxFeedServer { Name = "Reverse Beacon Network", Host = "telnet.reversebeacon.net", Port = 7000 }));
        Assert.Equal("waiting for CW Skimmer", DxFeedLocal.Waiting);
        Assert.Equal(TimeSpan.FromSeconds(60), DxFeedLocal.RetryInterval);
    }

    [Fact]
    public async Task Missing_local_skimmer_waits_instead_of_reconnecting()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        await using var source = new DxFeedSource();
        var seen = new TaskCompletionSource<SourceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.StatusChanged += status =>
        {
            if (status.Detail.Contains(DxFeedLocal.Waiting, StringComparison.OrdinalIgnoreCase))
                seen.TrySetResult(status);
        };

        await source.StartAsync(new AppSettings
        {
            MyCall = "K9CJS-9",
            DxFeedsEnabled = true,
            DxFeedServers =
            [
                new DxFeedServer { Name = "Local CW Skimmer", Host = "127.0.0.1", Port = port, Enabled = true }
            ]
        }, CancellationToken.None);

        var finished = await Task.WhenAny(seen.Task, Task.Delay(8000));
        Assert.Same(seen.Task, finished);
        var status = await seen.Task;
        Assert.DoesNotContain("reconnecting", status.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(SourceState.Reconnecting, status.State);
        await source.StopAsync();
    }
}