using BandPulse.Solar;
using BandPulse.Sources;
using Xunit;

namespace BandPulse.Tests;

public class SolarConditionsTests
{
    [Theory]
    [InlineData(null, ConditionTone.Waiting, "waiting")]
    [InlineData(2.9, ConditionTone.Good, "quiet")]
    [InlineData(3.0, ConditionTone.Fair, "unsettled")]
    [InlineData(4.9, ConditionTone.Fair, "unsettled")]
    [InlineData(5.0, ConditionTone.Poor, "storm")]
    public void K_index_thresholds(double? k, ConditionTone tone, string word)
    {
        Assert.Equal(tone, SolarConditions.KTone(k));
        Assert.Equal(word, SolarConditions.KWord(k));
    }

    [Theory]
    [InlineData(null, ConditionTone.Waiting, "waiting")]
    [InlineData(120.0, ConditionTone.Good, "good")]
    [InlineData(119.9, ConditionTone.Fair, "fair")]
    [InlineData(90.0, ConditionTone.Fair, "fair")]
    [InlineData(89.9, ConditionTone.Poor, "poor")]
    public void Sfi_thresholds(double? sfi, ConditionTone tone, string word)
    {
        Assert.Equal(tone, SolarConditions.SfiTone(sfi));
        Assert.Equal(word, SolarConditions.SfiWord(sfi));
    }

    [Fact]
    public void Sfi_parser_picks_newest_2800_mhz_reading()
    {
        const string json = """
            [
              {"time_tag":"2026-12-28T20:00:00","frequency":2800,"flux":90},
              {"time_tag":"2026-12-29T17:00:00","frequency":2695,"flux":200},
              {"time_tag":"2026-12-29T20:00:00","frequency":2800,"flux":111},
              {"time_tag":"2026-12-29T17:00:00","frequency":2800,"flux":109}
            ]
            """;
        Assert.Equal(111, NoaaSolarParser.ParseSolarFlux(json));
    }

    [Fact]
    public void K_parser_picks_newest_reading()
    {
        const string json = """
            [
              {"time_tag":"2026-12-29T21:00:00","estimated_kp":1.0,"kp_index":1},
              {"time_tag":"2026-12-29T21:55:00","estimated_kp":3.67,"kp_index":4}
            ]
            """;
        Assert.Equal(3.67, NoaaSolarParser.ParseKIndex(json));
    }

    [Fact]
    public void Local_day_and_night_follow_the_grid()
    {
        var noon = new DateTime(2026, 6, 21, 18, 0, 0, DateTimeKind.Utc);
        var night = new DateTime(2026, 6, 21, 6, 0, 0, DateTimeKind.Utc);
        var day = LocalConditions.Estimate("EN52", noon, 120, 2);
        var dark = LocalConditions.Estimate("EN52", night, 120, 2);
        Assert.NotNull(day);
        Assert.NotNull(dark);
        Assert.Equal(DayState.Day, day!.State);
        Assert.Equal(DayState.Night, dark!.State);
        Assert.True(day.SunElevationDeg > dark.SunElevationDeg);
        Assert.NotNull(day.SunriseUtc);
        Assert.NotNull(day.SunsetUtc);
    }

    [Fact]
    public void High_sfi_day_beats_low_sfi_on_upper_bands()
    {
        var noon = new DateTime(2026, 6, 21, 18, 0, 0, DateTimeKind.Utc);
        var high = LocalConditions.Estimate("EN52", noon, 150, 2)!;
        var low = LocalConditions.Estimate("EN52", noon, 70, 2)!;
        Assert.True(Rank(high.TopBands) > Rank(low.TopBands));
        Assert.NotEqual(BandOutlook.Poor, high.TopBands);
        Assert.Equal(BandOutlook.Poor, low.TopBands);
    }

    [Fact]
    public void Storm_k_lowers_the_estimate_compared_with_quiet()
    {
        var noon = new DateTime(2026, 6, 21, 18, 0, 0, DateTimeKind.Utc);
        var quiet = LocalConditions.Estimate("EN52", noon, 130, 2)!;
        var storm = LocalConditions.Estimate("EN52", noon, 130, 6)!;
        Assert.True(Rank(storm.HighBands) <= Rank(quiet.HighBands));
        Assert.True(Rank(storm.MidBands) <= Rank(quiet.MidBands));
        Assert.NotEqual(quiet.HighBands, storm.HighBands);
    }

    static int Rank(BandOutlook outlook) => outlook switch
    {
        BandOutlook.Good => 3,
        BandOutlook.Fair => 2,
        BandOutlook.Poor => 1,
        _ => 0
    };

    [Fact]
    public void Noaa_refresh_interval_is_five_minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), NoaaSolarSource.RefreshInterval);
        Assert.Equal(TimeSpan.FromSeconds(30), NoaaSolarSource.RetryInterval);
    }

    [Fact]
    public void Parsers_keep_the_newest_observation_time()
    {
        const string kJson = """
            [
              {"time_tag":"2026-12-29T21:00:00","estimated_kp":1.0,"kp_index":1},
              {"time_tag":"2026-12-29T22:10:00","estimated_kp":3.67,"kp_index":4}
            ]
            """;
        const string sfiJson = """
            [
              {"time_tag":"2026-12-29T20:00:00","frequency":2800,"flux":111},
              {"time_tag":"2026-12-29T17:00:00","frequency":2800,"flux":109}
            ]
            """;
        var k = NoaaSolarParser.ParseKIndexReading(kJson);
        var sfi = NoaaSolarParser.ParseSolarFluxReading(sfiJson);
        Assert.Equal(3.67, k!.Value.Value);
        Assert.Equal(new DateTime(2026, 12, 29, 22, 10, 0, DateTimeKind.Utc), k.Value.ObservedUtc);
        Assert.Equal(111, sfi!.Value.Value);
        Assert.Equal(new DateTime(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc), sfi.Value.ObservedUtc);
    }
}
