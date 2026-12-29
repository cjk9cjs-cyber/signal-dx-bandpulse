using BandPulse.Models;
using BandPulse.Ranking;
using Xunit;

namespace BandPulse.Tests;

public class BandBreakdownTests
{
    [Fact]
    public void Breakdown_counts_continents_directions_countries_and_modes()
    {
        var spots = new[]
        {
            Spot("USA", "NA", "FT8", 10, "Illinois"),
            Spot("USA", "NA", "FT8", 20, "Texas"),
            Spot("Canada", "NA", "CW", 90, null),
            Spot("Japan", "AS", "FT8", 280, null),
            Spot("Japan", "AS", "FT4", 300, null),
            Spot("", null, "", null, null)
        };

        var breakdown = BandBreakdown.From(spots, topCountries: 2);

        Assert.Equal(new[] { "NA", "AS", "?" }, breakdown.Continents.Select(c => c.Name));
        Assert.Equal(3, breakdown.Continents[0].Count);
        Assert.Equal(new[] { "Japan", "USA" }, breakdown.Countries.Select(c => c.Name));
        Assert.Equal(2, breakdown.Countries[0].Count);
        Assert.Equal(2, breakdown.Countries.Count);
        Assert.Equal("FT8", breakdown.Modes[0].Name);
        Assert.Equal(3, breakdown.Modes[0].Count);
        Assert.Equal(8, breakdown.Directions.Count);
        Assert.Equal(BandBreakdown.CompassOrder, breakdown.Directions.Select(d => d.Name));
        Assert.Equal(2, breakdown.Directions.Single(d => d.Name == "N").Count);
        Assert.Equal(1, breakdown.Directions.Single(d => d.Name == "E").Count);
        Assert.Equal(1, breakdown.Directions.Single(d => d.Name == "W").Count);
        Assert.Equal(0, breakdown.Directions.Single(d => d.Name == "S").Count);
        Assert.Equal(0.4, breakdown.Directions.Single(d => d.Name == "N").Fraction, 3);
    }

    [Fact]
    public void Breakdown_panel_auto_hides_on_smaller_windows_until_the_user_chooses()
    {
        Assert.True(BreakdownPanelLayout.IsOpen(null, 1920));
        Assert.True(BreakdownPanelLayout.IsOpen(null, 1440));
        Assert.False(BreakdownPanelLayout.IsOpen(null, 1366));
        Assert.False(BreakdownPanelLayout.IsOpen(null, 1280));
        Assert.True(BreakdownPanelLayout.IsOpen(true, 1280));
        Assert.False(BreakdownPanelLayout.IsOpen(false, 1920));
        Assert.Equal(220, BreakdownPanelLayout.ClampWidth(null));
        Assert.Equal(180, BreakdownPanelLayout.ClampWidth(120));
        Assert.Equal(300, BreakdownPanelLayout.ClampWidth(480));
        Assert.True(BreakdownPanelLayout.PreferSpotsHeight(720));
        Assert.False(BreakdownPanelLayout.PreferSpotsHeight(920));
    }

    [Fact]
    public void Column_sort_click_sorts_and_the_next_click_restores_default_order()
    {
        var first = SpotTableSort.Next(null, false, "Call");
        Assert.Equal("Call", first.Key);
        Assert.False(first.Descending);

        var cleared = SpotTableSort.Next(first.Key, first.Descending, "Call");
        Assert.Null(cleared.Key);

        var utc = SpotTableSort.Next(null, false, "Utc");
        Assert.Equal("Utc", utc.Key);
        Assert.True(utc.Descending);

        var rows = new[] { "mix-b", "mix-a", "mix-c" };
        var sorted = SpotTableSort.Apply(rows, "Call", false, row => row);
        Assert.Equal(new[] { "mix-a", "mix-b", "mix-c" }, sorted);
        var restored = SpotTableSort.Apply(rows, null, false, row => row);
        Assert.Equal(rows, restored);
    }

    [Fact]
    public void Last_column_stretch_fills_unused_table_width()
    {
        Assert.Equal(220, SpotColumnLayout.StretchedWidth(120, 400, 620));
        Assert.Equal(120, SpotColumnLayout.StretchedWidth(120, 400, 521));
        Assert.Equal(120, SpotColumnLayout.StretchedWidth(120, 400, 500));
        Assert.Equal(36, SpotColumnLayout.StretchedWidth(10, 0, 10));
    }

    static EnrichedSpot Spot(string country, string? continent, string mode, double? bearing, string? state) => new()
    {
        Spot = new Spot
        {
            Id = country + mode + bearing,
            Mode = mode,
            Band = "20m",
            SenderCall = "K1AAA"
        },
        DisplayCall = "K1AAA",
        Country = country,
        State = state,
        Continent = continent,
        BearingDegrees = bearing
    };
}
