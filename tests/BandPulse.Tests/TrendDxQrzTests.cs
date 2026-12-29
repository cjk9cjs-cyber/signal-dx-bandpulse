using BandPulse.Geo;
using BandPulse.Models;
using BandPulse.Qrz;
using BandPulse.Ranking;
using BandPulse.Services;
using BandPulse.Sources;
using Xunit;

namespace BandPulse.Tests;

public class TrendDxQrzTests
{
    [Fact]
    public void Trend_collecting_until_live_coverage_reaches_ten_minutes()
    {
        var now = new DateTime(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc);
        var settings = Settings();
        var spots = Stations("20m", now.AddMinutes(-4), 8, SpotArrival.Mqtt);
        Assert.Equal("collecting", BandTrend.Describe(spots, settings, "20m", now, now.AddMinutes(-4)));
        Assert.Equal("collecting", BandTrend.Describe(spots, settings, "20m", now, null));
    }

    [Fact]
    public void Trend_startup_http_and_cache_do_not_count_as_live_coverage()
    {
        var now = new DateTime(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc);
        var settings = Settings();
        var spots = new List<EnrichedSpot>();
        spots.AddRange(Stations("20m", now.AddMinutes(-12), 6, SpotArrival.HttpBootstrap));
        spots.AddRange(Stations("20m", now.AddMinutes(-2), 20, SpotArrival.Cache, prefix: "C"));
        spots.AddRange(Stations("20m", now.AddMinutes(-11), 5, SpotArrival.Mqtt, prefix: "E"));
        spots.AddRange(Stations("20m", now.AddMinutes(-2), 5, SpotArrival.Mqtt, prefix: "L"));
        Assert.Equal("steady", BandTrend.Describe(spots, settings, "20m", now, now.AddMinutes(-12)));
    }

    [Fact]
    public void Trend_steady_inside_dead_band()
    {
        var now = new DateTime(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc);
        var settings = Settings();
        var spots = new List<EnrichedSpot>();
        spots.AddRange(Stations("40m", now.AddMinutes(-12), 20, SpotArrival.Mqtt, prefix: "E"));
        spots.AddRange(Stations("40m", now.AddMinutes(-3), 22, SpotArrival.Mqtt, prefix: "L"));
        Assert.Equal("steady", BandTrend.Describe(spots, settings, "40m", now, now.AddMinutes(-20)));
    }

    [Fact]
    public void Trend_rising_and_falling_need_percent_and_absolute_change()
    {
        var now = new DateTime(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc);
        var settings = Settings();
        var rising = new List<EnrichedSpot>();
        rising.AddRange(Stations("20m", now.AddMinutes(-12), 10, SpotArrival.Mqtt, prefix: "E"));
        rising.AddRange(Stations("20m", now.AddMinutes(-3), 16, SpotArrival.Mqtt, prefix: "L"));
        Assert.Equal("rising", BandTrend.Describe(rising, settings, "20m", now, now.AddMinutes(-20)));

        var falling = new List<EnrichedSpot>();
        falling.AddRange(Stations("20m", now.AddMinutes(-12), 16, SpotArrival.Mqtt, prefix: "E"));
        falling.AddRange(Stations("20m", now.AddMinutes(-3), 10, SpotArrival.Mqtt, prefix: "L"));
        Assert.Equal("falling", BandTrend.Describe(falling, settings, "20m", now, now.AddMinutes(-20)));

        var noise = new List<EnrichedSpot>();
        noise.AddRange(Stations("20m", now.AddMinutes(-12), 10, SpotArrival.Mqtt, prefix: "E"));
        noise.AddRange(Stations("20m", now.AddMinutes(-3), 12, SpotArrival.Mqtt, prefix: "L"));
        Assert.Equal("steady", BandTrend.Describe(noise, settings, "20m", now, now.AddMinutes(-20)));
    }

    [Fact]
    public void Detail_sorts_newest_first_and_keeps_dx_inside_the_cap()
    {
        var now = DateTime.UtcNow;
        var settings = Settings();
        var psk = Stations("20m", now, 3, SpotArrival.Mqtt);
        var dx = new EnrichedSpot
        {
            Spot = new Spot
            {
                Id = "dx1",
                Source = SpotSourceKind.DxFeed,
                SourceName = "Reverse Beacon Network",
                SenderCall = "DL1ABC",
                ReceiverCall = "W9AAA",
                Band = "20m",
                Mode = "CW",
                Utc = now.AddMinutes(-4),
                Arrival = SpotArrival.DxFeed
            },
            DisplayCall = "DL1ABC",
            SpotterNearby = true
        };
        var detail = BandRanker.Detail(psk.Concat([dx]), settings, "20m", now);
        Assert.Equal(4, detail.Count);
        Assert.Equal(SpotSourceKind.PskReporter, detail[0].Spot.Source);
        Assert.Equal(SpotSourceKind.DxFeed, detail[^1].Spot.Source);
        Assert.True(detail.Zip(detail.Skip(1), (a, b) => a.Spot.Utc >= b.Spot.Utc).All(x => x));

        var many = Enumerable.Range(0, 12).Select(i => new EnrichedSpot
        {
            Spot = new Spot
            {
                Id = "psk" + i,
                Source = SpotSourceKind.PskReporter,
                SenderCall = "K1AAA",
                Band = "20m",
                Mode = "FT8",
                Utc = now.AddSeconds(-i),
                Arrival = SpotArrival.Mqtt
            },
            DisplayCall = "K1AAA",
            ReceiverNearby = true
        }).Concat([dx]).OrderByDescending(s => s.Spot.Utc).ToList();
        var capped = BandRanker.CapDetail(many, 8, reserveDx: true);
        Assert.Equal(8, capped.Count);
        Assert.Contains(capped, s => s.Spot.Source == SpotSourceKind.DxFeed);
        Assert.Equal(SpotSourceKind.PskReporter, capped[0].Spot.Source);
        Assert.Equal(SpotSourceKind.DxFeed, capped[1].Spot.Source);
        Assert.True(capped.Where(s => s.Spot.Source == SpotSourceKind.PskReporter)
            .Zip(capped.Where(s => s.Spot.Source == SpotSourceKind.PskReporter).Skip(1), (a, b) => a.Spot.Utc >= b.Spot.Utc)
            .All(x => x));
    }

    [Fact]
    public void All_view_gives_each_feed_a_share_and_mixes_the_top()
    {
        var now = new DateTime(2026, 12, 29, 23, 0, 0, DateTimeKind.Utc);
        var rows = Feed("PSK Reporter", SpotSourceKind.PskReporter, now.AddMinutes(-6), 10)
            .Concat(Feed("Reverse Beacon Network", SpotSourceKind.DxFeed, now, 10))
            .Concat(Feed("NC7J DX Cluster", SpotSourceKind.DxFeed, now.AddMinutes(-1), 10))
            .OrderByDescending(s => s.Spot.Utc)
            .ToList();

        var mixed = BandRanker.CapDetail(rows, 9, reserveDx: true);
        Assert.Equal(9, mixed.Count);
        Assert.Equal(new[] { "Reverse Beacon Network", "NC7J DX Cluster", "PSK Reporter" }, mixed.Take(3).Select(s => s.Spot.SourceName));
        Assert.Equal(3, mixed.Count(s => s.Spot.SourceName == "PSK Reporter"));
        Assert.Equal(3, mixed.Count(s => s.Spot.SourceName == "Reverse Beacon Network"));
        Assert.Equal(3, mixed.Count(s => s.Spot.SourceName == "NC7J DX Cluster"));
        foreach (var feed in mixed.GroupBy(s => s.Spot.SourceName))
            Assert.True(feed.Zip(feed.Skip(1), (a, b) => a.Spot.Utc >= b.Spot.Utc).All(x => x));
    }

    [Fact]
    public void All_view_gives_unused_share_to_feeds_that_still_have_spots()
    {
        var now = new DateTime(2026, 12, 29, 23, 0, 0, DateTimeKind.Utc);
        var rows = Feed("PSK Reporter", SpotSourceKind.PskReporter, now.AddMinutes(-6), 10)
            .Concat(Feed("Reverse Beacon Network", SpotSourceKind.DxFeed, now, 10))
            .Concat(Feed("NC7J DX Cluster", SpotSourceKind.DxFeed, now.AddMinutes(-1), 1))
            .OrderByDescending(s => s.Spot.Utc)
            .ToList();

        var mixed = BandRanker.CapDetail(rows, 9, reserveDx: true);
        Assert.Equal(9, mixed.Count);
        Assert.Equal(1, mixed.Count(s => s.Spot.SourceName == "NC7J DX Cluster"));
        Assert.Equal(8, mixed.Count(s => s.Spot.SourceName != "NC7J DX Cluster"));
        Assert.Contains(mixed.Take(3), s => s.Spot.SourceName == "PSK Reporter");
        Assert.Contains(mixed.Take(3), s => s.Spot.SourceName == "Reverse Beacon Network");
        Assert.Contains(mixed.Take(3), s => s.Spot.SourceName == "NC7J DX Cluster");
    }

    [Fact]
    public void All_view_top_changes_when_each_feed_gets_a_newer_spot()
    {
        var now = new DateTime(2026, 12, 29, 23, 20, 0, DateTimeKind.Utc);
        var first = Feed("PSK Reporter", SpotSourceKind.PskReporter, now.AddMinutes(-2), 6)
            .Concat(Feed("Reverse Beacon Network", SpotSourceKind.DxFeed, now.AddMinutes(-1), 6))
            .Concat(Feed("NC7J DX Cluster", SpotSourceKind.DxFeed, now.AddMinutes(-1), 6))
            .OrderByDescending(s => s.Spot.Utc)
            .ToList();
        var before = BandRanker.CapDetail(first, 9, reserveDx: true);
        DateTime pskBefore = before.First(s => s.Spot.SourceName == "PSK Reporter").Spot.Utc;
        DateTime rbnBefore = before.First(s => s.Spot.SourceName == "Reverse Beacon Network").Spot.Utc;
        DateTime ncBefore = before.First(s => s.Spot.SourceName == "NC7J DX Cluster").Spot.Utc;

        var later = now.AddMinutes(1);
        var second = Feed("PSK Reporter", SpotSourceKind.PskReporter, later, 6)
            .Concat(Feed("Reverse Beacon Network", SpotSourceKind.DxFeed, later, 6))
            .Concat(Feed("NC7J DX Cluster", SpotSourceKind.DxFeed, later, 6))
            .OrderByDescending(s => s.Spot.Utc)
            .ToList();
        var after = BandRanker.CapDetail(second, 9, reserveDx: true);
        Assert.True(after.First(s => s.Spot.SourceName == "PSK Reporter").Spot.Utc > pskBefore);
        Assert.True(after.First(s => s.Spot.SourceName == "Reverse Beacon Network").Spot.Utc > rbnBefore);
        Assert.True(after.First(s => s.Spot.SourceName == "NC7J DX Cluster").Spot.Utc > ncBefore);
        Assert.Contains(after.Take(3), s => s.Spot.SourceName == "PSK Reporter");
        Assert.Contains(after.Take(3), s => s.Spot.SourceName == "Reverse Beacon Network");
        Assert.Contains(after.Take(3), s => s.Spot.SourceName == "NC7J DX Cluster");
        Assert.All(after.Take(3), s => Assert.Equal(later, s.Spot.Utc));
    }

    [Fact]
    public void Single_source_cap_stays_newest_first()
    {
        var now = new DateTime(2026, 12, 29, 23, 0, 0, DateTimeKind.Utc);
        var rows = Feed("PSK Reporter", SpotSourceKind.PskReporter, now, 6)
            .OrderByDescending(s => s.Spot.Utc)
            .ToList();
        var capped = BandRanker.CapDetail(rows, 4, reserveDx: false);
        Assert.Equal(4, capped.Count);
        Assert.True(capped.Zip(capped.Skip(1), (a, b) => a.Spot.Utc >= b.Spot.Utc).All(x => x));
        Assert.Equal(now, capped[0].Spot.Utc);
    }

    [Fact]
    public void Duplicate_dx_spots_of_the_same_station_keep_the_newest()
    {
        var now = new DateTime(2026, 12, 29, 23, 0, 0, DateTimeKind.Utc);
        var older = Dx("Reverse Beacon Network", "W1AW", now.AddMinutes(-2), "old");
        var newer = Dx("Reverse Beacon Network", "W1AW", now, "new");
        var other = Dx("NC7J DX Cluster", "W1AW", now.AddMinutes(-1), "cluster");
        var collapsed = BandRanker.CollapseDuplicateDxStations([older, newer, other]);
        Assert.Equal(2, collapsed.Count);
        Assert.Contains(collapsed, s => s.Spot.Id == "new");
        Assert.Contains(collapsed, s => s.Spot.Id == "cluster");
        Assert.DoesNotContain(collapsed, s => s.Spot.Id == "old");
    }

    static List<EnrichedSpot> Feed(string name, SpotSourceKind kind, DateTime newest, int count) =>
        Enumerable.Range(0, count).Select(i => new EnrichedSpot
        {
            Spot = new Spot
            {
                Id = name + i,
                Source = kind,
                SourceName = name,
                SenderCall = "K1AAA",
                Band = "20m",
                Mode = kind == SpotSourceKind.DxFeed ? "CW" : "FT8",
                Utc = newest.AddSeconds(-i),
                Arrival = kind == SpotSourceKind.DxFeed ? SpotArrival.DxFeed : SpotArrival.Mqtt
            },
            DisplayCall = "K1AAA"
        }).ToList();

    static EnrichedSpot Dx(string source, string call, DateTime utc, string id) => new()
    {
        Spot = new Spot
        {
            Id = id,
            Source = SpotSourceKind.DxFeed,
            SourceName = source,
            SenderCall = call,
            Band = "20m",
            Mode = "CW",
            Utc = utc,
            Arrival = SpotArrival.DxFeed
        },
        DisplayCall = call
    };

    [Fact]
    public void Dx_login_prompt_ignores_banner_callsign_text()
    {
        Assert.False(DxFeedLogin.LooksLikePrompt("Warning: This system may only be accessed by Radio Amateurs using their real callsigns"));
        Assert.True(DxFeedLogin.LooksLikePrompt("Enter your callsign"));
        Assert.True(DxFeedLogin.LooksLikePrompt("login:"));
        Assert.True(DxFeedLogin.IsRefused("Login refused: N0CALL already has a local session"));
        Assert.False(DxFeedLogin.SupportsRecentSpots("telnet.reversebeacon.net", "Reverse Beacon Network"));
        Assert.True(DxFeedLogin.SupportsRecentSpots("dxc.nc7j.com", "NC7J DX Cluster"));
    }

    [Fact]
    public void Approximate_us_spotter_uses_call_area_and_wider_nearby_limit()
    {
        Assert.True(PrefixLocation.TryGetLatLon("W9AAA", out double lat, out double lon, out string? country));
        Assert.Equal("USA", country);
        Assert.InRange(lat, 40, 44);
        Assert.InRange(lon, -90, -86);

        Assert.True(Maidenhead.TryGetLatLon("EM48AB", out double homeLat, out double homeLon));
        double miles = Maidenhead.GreatCircleMiles(homeLat, homeLon, 39.8, -98.6);
        Assert.True(miles > 250);

        var settings = new AppSettings { MyGrid = "EM48AB", RadiusMiles = 250, WindowMinutes = 30 };
        var spot = new Spot
        {
            Id = "dx1",
            Source = SpotSourceKind.DxFeed,
            SenderCall = "DL1ABC",
            ReceiverCall = "W9AAA",
            ReceiverApproximate = true,
            Band = "20m",
            Mode = "CW",
            Utc = DateTime.UtcNow,
            Arrival = SpotArrival.DxFeed
        };
        string wanted = Path.Combine(Path.GetTempPath(), $"bandpulse-wanted-{Guid.NewGuid():N}.json");
        var enriched = SpotEnricher.Enrich(spot, settings, new WantedStore(wanted));
        Assert.True(enriched.Approximate);
        Assert.True(enriched.SpotterNearby);
        Assert.Equal(1500, SpotEnricher.NearbyLimitMiles(250, true));
    }

    [Fact]
    public void Dx_server_migration_enables_rbn_until_the_operator_saves_a_choice()
    {
        var settings = new AppSettings
        {
            DxFeedsEnabled = true,
            DxServersChosen = false,
            DxFeedServers =
            [
                new DxFeedServer { Name = "Reverse Beacon Network", Host = "telnet.reversebeacon.net", Port = 7000, Enabled = false },
                new DxFeedServer { Name = "NC7J DX Cluster", Host = "dxc.nc7j.com", Port = 7373, Enabled = true }
            ]
        };
        SettingsStore.MigrateDxServers(settings);
        Assert.True(settings.DxFeedServers[0].Enabled);

        settings.DxFeedServers[0].Enabled = false;
        settings.DxServersChosen = true;
        SettingsStore.MigrateDxServers(settings);
        Assert.False(settings.DxFeedServers[0].Enabled);
    }

    [Fact]
    public void Qrz_page_encodes_calls_and_drops_portable_suffixes()
    {
        Assert.Equal("https://www.qrz.com/db/W1AW", QrzPage.BrowserUrl("W1AW"));
        Assert.Equal("https://www.qrz.com/db/W1AW", QrzPage.BrowserUrl("w1aw/p"));
        Assert.Equal("https://www.qrz.com/db/K1ABC", QrzPage.BrowserUrl("K1ABC/QRP ~"));
        Assert.Equal("https://www.qrz.com/db/W1AW%2FKL7", QrzPage.BrowserUrl("W1AW/KL7"));
        Assert.Equal("W4/G4ABC", QrzPage.NormalizeCall("W4/G4ABC"));
        Assert.Equal("https://www.qrz.com/", QrzPage.BrowserUrl(" "));
    }

    [Fact]
    public void Country_name_includes_state()
    {
        Assert.Equal("USA IL", CountryDisplay.Name("USA", "IL"));
        Assert.Equal("Germany", CountryDisplay.Name("Germany"));
    }

    static AppSettings Settings() => new()
    {
        MyGrid = "EN52",
        RadiusMiles = 500,
        WindowMinutes = 30,
        Perspective = AreaPerspective.HeardInArea
    };

    static List<EnrichedSpot> Stations(string band, DateTime utc, int count, SpotArrival arrival, string prefix = "S")
    {
        var list = new List<EnrichedSpot>();
        for (int i = 0; i < count; i++)
        {
            string call = prefix + i.ToString("00");
            list.Add(new EnrichedSpot
            {
                Spot = new Spot
                {
                    Id = call + utc.Ticks,
                    Source = SpotSourceKind.PskReporter,
                    SenderCall = call,
                    ReceiverGrid = "EN52",
                    Band = band,
                    Mode = "FT8",
                    Utc = utc,
                    Arrival = arrival
                },
                DisplayCall = call,
                Country = "USA",
                ReceiverNearby = true
            });
        }
        return list;
    }
}
