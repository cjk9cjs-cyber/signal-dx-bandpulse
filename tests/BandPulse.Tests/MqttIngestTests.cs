using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Sources;
using Xunit;

namespace BandPulse.Tests;

public class MqttIngestTests
{
    [Fact]
    public void Radius_below_worldwide_subscribes_to_sender_and_receiver_squares()
    {
        var settings = new AppSettings { MyGrid = "EN52", RadiusMiles = 2500 };
        var topics = PskMqttTopics.ForSettings(settings);
        var squares = Maidenhead.SquaresCovering("EN52", 2500);

        Assert.True(squares.Count > 200);
        Assert.Equal(squares.Count * 2, topics.Count);
        Assert.DoesNotContain(PskMqttTopics.WholeFeed, topics);
        Assert.Contains("pskr/filter/v2/+/+/+/+/EN52/#", topics);
        Assert.Contains("pskr/filter/v2/+/+/+/+/+/EN52/#", topics);
        Assert.Equal($"{squares.Count} grids", PskMqttTopics.CoverageLabel(settings));
    }

    [Fact]
    public void Worldwide_radius_uses_the_whole_feed()
    {
        var settings = new AppSettings { MyGrid = "EN52", RadiusMiles = 10500 };
        var topics = PskMqttTopics.ForSettings(settings);
        Assert.Equal([PskMqttTopics.WholeFeed], topics);
        Assert.Equal("whole feed", PskMqttTopics.CoverageLabel(settings));
    }

    [Fact]
    public void Thousand_mile_radius_no_longer_falls_back_to_the_whole_feed()
    {
        var settings = new AppSettings { MyGrid = "EN52", RadiusMiles = 1000 };
        var topics = PskMqttTopics.ForSettings(settings);
        Assert.DoesNotContain(PskMqttTopics.WholeFeed, topics);
        Assert.True(topics.Count > 400);
    }

    [Fact]
    public void Ingest_queue_skips_stale_backlog_when_behind()
    {
        var queue = new SpotIngestQueue();
        DateTime now = DateTime.UtcNow;
        for (int i = 0; i < SpotIngestQueue.CatchUpQueueDepth + 20; i++)
            queue.Enqueue(SpotAt(now.AddMinutes(-10), i));
        queue.Enqueue(SpotAt(now.AddSeconds(-5), 99999));

        var batch = queue.DrainBatch(now, max: 50);
        Assert.Contains(batch, s => s.Id == "psk:99999");
        Assert.DoesNotContain(batch, s => s.Utc < now.AddMinutes(-2));
        Assert.True(queue.Dropped > 0);
    }

    [Fact]
    public void Ingest_queue_reports_catching_up_when_processed_spot_lags()
    {
        var queue = new SpotIngestQueue();
        DateTime now = DateTime.UtcNow;
        queue.Enqueue(SpotAt(now.AddMinutes(-3), 1));
        Assert.True(queue.IsCatchingUp(now));

        queue.DrainBatch(now);
        Assert.True(queue.IsCatchingUp(now));

        queue.Enqueue(SpotAt(now.AddSeconds(-10), 2));
        queue.DrainBatch(now);
        Assert.False(queue.IsCatchingUp(now));
    }

    [Fact]
    public void Large_square_lists_are_split_across_mqtt_links()
    {
        var topics = PskMqttTopics.ForSettings(new AppSettings { MyGrid = "EN52", RadiusMiles = 2500 });
        var shards = PskReporterSource.Shard(topics, 800);
        Assert.True(topics.Count > 800);
        Assert.True(shards.Count > 1);
        Assert.Equal(topics.Count, shards.Sum(s => s.Count));
        Assert.All(shards, s => Assert.InRange(s.Count, 1, 800));
    }

    [Fact]
    public void Grid_distance_cache_matches_uncached_lookups()
    {
        GridDistanceCache.Clear();
        double? first = GridDistanceCache.DistanceMiles("EN52", "FN31");
        double? second = GridDistanceCache.DistanceMiles("en52", "fn31");
        Assert.Equal(Maidenhead.DistanceMiles("EN52", "FN31"), first);
        Assert.Equal(first, second);
        Assert.Equal(Maidenhead.BearingDegrees("EN52", "FN31"), GridDistanceCache.BearingDegrees("EN52", "FN31"));
    }

    static Spot SpotAt(DateTime utc, int id) => new()
    {
        Id = $"psk:{id}",
        Source = SpotSourceKind.PskReporter,
        SourceName = "PSK Reporter",
        Utc = utc,
        Band = "20m",
        Mode = "FT8",
        SenderCall = "W1AW",
        ReceiverCall = "K9AA",
        SenderGrid = "FN31",
        ReceiverGrid = "EN52",
        Arrival = SpotArrival.Mqtt
    };
}
