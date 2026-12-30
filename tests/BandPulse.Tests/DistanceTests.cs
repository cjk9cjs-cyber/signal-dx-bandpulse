using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Ranking;
using Xunit;

namespace BandPulse.Tests;

public class DistanceTests
{
    [Fact]
    public void Conversion_round_trips_miles_and_km()
    {
        Assert.Equal(160.9344, DistanceUnits.MilesToKm(100), 3);
        Assert.Equal(100, DistanceUnits.KmToMiles(DistanceUnits.MilesToKm(100)), 6);
        Assert.Equal(16898.112, DistanceUnits.MilesToKm(10500), 3);
        Assert.Equal("km", DistanceUnits.Normalize("KM"));
        Assert.Equal("mi", DistanceUnits.Normalize(null));
    }

    [Fact]
    public void Radius_choices_cover_worldwide_in_both_units()
    {
        Assert.Equal(10500, DistanceUnits.MileChoices[^1]);
        Assert.Equal(17000, DistanceUnits.KilometerChoices[^1]);
        Assert.Equal(250, DistanceUnits.DisplayRadius(250, "mi"));
        Assert.Equal(400, DistanceUnits.DisplayRadius(250, "km"));
        Assert.Equal(250, DistanceUnits.RadiusMilesFromChoice(400, "km"));
        Assert.Equal(10500, DistanceUnits.RadiusMilesFromChoice(17000, "km"));
        Assert.Equal("250 mi", DistanceUnits.FormatRadius(250, "mi"));
        Assert.Equal("400 km", DistanceUnits.FormatRadius(250, "km"));
    }

    [Fact]
    public void Radius_filter_uses_stored_miles()
    {
        var near = Enrich("EN52", "EN51", 250);
        var far = Enrich("EN52", "FN31", 250);
        Assert.True(near.ReceiverNearby);
        Assert.False(far.ReceiverNearby);

        var farWide = Enrich("EN52", "FN31", 1000);
        Assert.True(farWide.ReceiverNearby);

        var settings = new AppSettings
        {
            MyGrid = "EN52",
            RadiusMiles = 250,
            WindowMinutes = 30,
            Perspective = AreaPerspective.HeardInArea
        };
        var now = DateTime.UtcNow;
        var ranks = BandRanker.Rank([near, far], settings, now);
        Assert.Single(ranks);
        Assert.Equal(1, ranks[0].UniqueStations);
    }

    [Fact]
    public void Large_radius_uses_whole_feed_and_covers_distant_squares()
    {
        var local = Maidenhead.SquaresCovering("EN52", 250);
        var wide = Maidenhead.SquaresCovering("EN52", 2500);
        var world = Maidenhead.SquaresCovering("EN52", 10500);
        Assert.Contains("EN52", local);
        Assert.True(world.Count > local.Count);
        Assert.Contains("QF22", world);
        Assert.True(wide.Count > 200);
        Assert.False(DistanceUnits.UseWholeFeed(250, local.Count));
        Assert.False(DistanceUnits.UseWholeFeed(1000, 511));
        Assert.False(DistanceUnits.UseWholeFeed(2500, wide.Count));
        Assert.False(DistanceUnits.UseWholeFeed(5000, 12549));
        Assert.True(DistanceUnits.UseWholeFeed(10500, world.Count));
    }

    static EnrichedSpot Enrich(string home, string receiverGrid, int radius)
    {
        var settings = new AppSettings { MyGrid = home, RadiusMiles = radius };
        var spot = new Spot
        {
            Id = receiverGrid,
            Source = SpotSourceKind.PskReporter,
            SenderCall = "W1AW",
            SenderGrid = "FN31",
            ReceiverCall = "K9AA",
            ReceiverGrid = receiverGrid,
            Band = "20m",
            Mode = "FT8",
            Utc = DateTime.UtcNow
        };
        string wanted = Path.Combine(Path.GetTempPath(), $"bandpulse-wanted-{Guid.NewGuid():N}.json");
        return SpotEnricher.Enrich(spot, settings, new BandPulse.Services.WantedStore(wanted));
    }
}
