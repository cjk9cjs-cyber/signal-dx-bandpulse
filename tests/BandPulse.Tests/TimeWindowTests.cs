using BandPulse.Models;
using BandPulse.Ranking;
using Xunit;

namespace BandPulse.Tests;

public class TimeWindowTests
{
    [Fact]
    public void Time_choices_include_five_and_ten_minutes()
    {
        Assert.Equal(new[] { 5, 10, 15, 30, 60 }, TimeWindows.Minutes);
        Assert.Equal("5 min", TimeWindows.Label(5));
        Assert.Equal("10 min", TimeWindows.Label(10));
        Assert.Equal(30, TimeWindows.Normalize(7));
        Assert.Equal(5, TimeWindows.Normalize(5));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void Ranking_table_and_dx_counts_drop_spots_outside_the_short_window(int window)
    {
        var now = new DateTime(2027, 1, 2, 15, 0, 0, DateTimeKind.Utc);
        var settings = new AppSettings
        {
            MyGrid = "EM48",
            RadiusMiles = 500,
            WindowMinutes = window,
            Perspective = AreaPerspective.HeardInArea
        };

        var spots = new List<EnrichedSpot>
        {
            Psk("W1NEW", "20m", now.AddMinutes(-(window - 1))),
            Psk("W1OLD", "20m", now.AddMinutes(-(window + 1))),
            Dx("K1NEW", "20m", now.AddMinutes(-(window - 1))),
            Dx("K1OLD", "20m", now.AddMinutes(-(window + 1)))
        };

        var ranks = BandRanker.Rank(spots, settings, now);
        Assert.Single(ranks);
        Assert.Equal(1, ranks[0].UniqueStations);
        Assert.Equal(1, ranks[0].SpotCount);
        Assert.Equal(1, ranks[0].DxFeedCount);

        var detail = BandRanker.Detail(spots, settings, "20m", now);
        Assert.Equal(2, detail.Count);
        Assert.Contains(detail, s => s.Spot.SenderCall == "W1NEW");
        Assert.Contains(detail, s => s.Spot.SenderCall == "K1NEW");
        Assert.DoesNotContain(detail, s => s.Spot.SenderCall is "W1OLD" or "K1OLD");
    }

    [Fact]
    public void Short_windows_leave_collecting_only_until_that_window_is_covered()
    {
        var now = new DateTime(2027, 1, 2, 15, 0, 0, DateTimeKind.Utc);
        var spots = Stations("20m", now.AddMinutes(-2), 8);

        var five = Settings(5);
        Assert.Equal(5, BandTrend.CollectMinutesFor(5));
        Assert.Equal("collecting", BandTrend.Describe(spots, five, "20m", now, now.AddMinutes(-4)));
        Assert.NotEqual("collecting", BandTrend.Describe(spots, five, "20m", now, now.AddMinutes(-5)));

        var ten = Settings(10);
        Assert.Equal(10, BandTrend.CollectMinutesFor(10));
        Assert.Equal("collecting", BandTrend.Describe(spots, ten, "20m", now, now.AddMinutes(-9)));
        Assert.NotEqual("collecting", BandTrend.Describe(spots, ten, "20m", now, now.AddMinutes(-10)));

        var thirty = Settings(30);
        Assert.Equal(10, BandTrend.CollectMinutesFor(30));
        Assert.Equal("collecting", BandTrend.Describe(spots, thirty, "20m", now, now.AddMinutes(-9)));
        Assert.NotEqual("collecting", BandTrend.Describe(spots, thirty, "20m", now, now.AddMinutes(-10)));
    }

    static AppSettings Settings(int window) => new()
    {
        MyGrid = "EM48",
        RadiusMiles = 500,
        WindowMinutes = window,
        Perspective = AreaPerspective.HeardInArea
    };

    static EnrichedSpot Psk(string call, string band, DateTime utc) => new()
    {
        Spot = new Spot
        {
            Id = call,
            Source = SpotSourceKind.PskReporter,
            SenderCall = call,
            ReceiverGrid = "EM48",
            Band = band,
            Mode = "FT8",
            Utc = utc,
            Arrival = SpotArrival.Mqtt
        },
        DisplayCall = call,
        Country = "USA",
        ReceiverNearby = true,
        DistanceMiles = 80
    };

    static EnrichedSpot Dx(string call, string band, DateTime utc) => new()
    {
        Spot = new Spot
        {
            Id = "dx-" + call,
            Source = SpotSourceKind.DxFeed,
            SourceName = "Reverse Beacon Network",
            SenderCall = call,
            ReceiverCall = "W1AW",
            ReceiverGrid = "EM48",
            Band = band,
            Mode = "CW",
            Utc = utc,
            Arrival = SpotArrival.DxFeed
        },
        DisplayCall = call,
        Country = "USA",
        ReceiverNearby = true,
        SpotterNearby = true,
        DistanceMiles = 90
    };

    static List<EnrichedSpot> Stations(string band, DateTime utc, int count)
    {
        var list = new List<EnrichedSpot>();
        for (int i = 0; i < count; i++)
            list.Add(Psk("S" + i.ToString("00"), band, utc));
        return list;
    }
}
