using BandPulse.Geo;

namespace BandPulse.Solar;

public enum DayState
{
    Unknown,
    Day,
    Grayline,
    Night
}

public enum BandOutlook
{
    Waiting,
    Good,
    Fair,
    Poor
}

public sealed class LocalConditionsSnapshot
{
    public string Grid { get; init; } = "";
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public double SunElevationDeg { get; init; }
    public DayState State { get; init; }
    public DateTime? SunriseUtc { get; init; }
    public DateTime? SunsetUtc { get; init; }
    public double GeomagneticLatitude { get; init; }
    public BandOutlook LowBands { get; init; }
    public BandOutlook MidBands { get; init; }
    public BandOutlook HighBands { get; init; }
    public BandOutlook TopBands { get; init; }
    public string StateWord => State switch
    {
        DayState.Day => "Day",
        DayState.Grayline => "Grayline",
        DayState.Night => "Night",
        _ => "—"
    };
}

public static class LocalConditions
{
    const double GeomagneticPoleLat = 80.7;
    const double GeomagneticPoleLon = -72.7;

    public static LocalConditionsSnapshot? Estimate(string? grid, DateTime utc, double? sfi, double? kIndex)
    {
        if (!Maidenhead.TryGetLatLon(grid, out double lat, out double lon))
            return null;

        utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        double elevation = SunElevationDeg(lat, lon, utc);
        var (sunrise, sunset) = SunriseSunsetUtc(lat, lon, utc);
        double geomag = GeomagneticLatitude(lat, lon);
        DayState state = Classify(elevation);

        return new LocalConditionsSnapshot
        {
            Grid = grid!.Trim().ToUpperInvariant(),
            Latitude = lat,
            Longitude = lon,
            SunElevationDeg = elevation,
            State = state,
            SunriseUtc = sunrise,
            SunsetUtc = sunset,
            GeomagneticLatitude = geomag,
            LowBands = Rate("80-40", sfi, kIndex, elevation, lat, geomag, utc),
            MidBands = Rate("30-20", sfi, kIndex, elevation, lat, geomag, utc),
            HighBands = Rate("17-15", sfi, kIndex, elevation, lat, geomag, utc),
            TopBands = Rate("12-10", sfi, kIndex, elevation, lat, geomag, utc)
        };
    }

    public static DayState Classify(double elevationDeg)
    {
        if (elevationDeg >= 6) return DayState.Day;
        if (elevationDeg > -6) return DayState.Grayline;
        return DayState.Night;
    }

    public static double SunElevationDeg(double latDeg, double lonDeg, DateTime utc)
    {
        double n = JulianDays(utc);
        double decl = SolarDeclinationRad(n);
        double hourAngle = HourAngleRad(lonDeg, utc, n);
        double lat = DegToRad(latDeg);
        double sinEl = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
        return RadToDeg(Math.Asin(Math.Clamp(sinEl, -1, 1)));
    }

    public static (DateTime? Sunrise, DateTime? Sunset) SunriseSunsetUtc(double latDeg, double lonDeg, DateTime utc)
    {
        DateTime day = utc.Date;
        double n = JulianDays(day.AddHours(12));
        double decl = SolarDeclinationRad(n);
        double lat = DegToRad(latDeg);
        double cosH = (Math.Cos(DegToRad(90.833)) - Math.Sin(lat) * Math.Sin(decl)) / (Math.Cos(lat) * Math.Cos(decl));
        if (cosH is > 1 or < -1) return (null, null);

        double ha = RadToDeg(Math.Acos(Math.Clamp(cosH, -1, 1)));
        double eqTime = EquationOfTimeMinutes(n);
        double solarNoon = 720 - 4 * lonDeg - eqTime;
        DateTime sunrise = day.AddMinutes(solarNoon - 4 * ha);
        DateTime sunset = day.AddMinutes(solarNoon + 4 * ha);
        return (DateTime.SpecifyKind(sunrise, DateTimeKind.Utc), DateTime.SpecifyKind(sunset, DateTimeKind.Utc));
    }

    public static double GeomagneticLatitude(double latDeg, double lonDeg)
    {
        double lat = DegToRad(latDeg);
        double lon = DegToRad(lonDeg);
        double plat = DegToRad(GeomagneticPoleLat);
        double plon = DegToRad(GeomagneticPoleLon);
        double sin = Math.Sin(lat) * Math.Sin(plat) + Math.Cos(lat) * Math.Cos(plat) * Math.Cos(lon - plon);
        return RadToDeg(Math.Asin(Math.Clamp(sin, -1, 1)));
    }

    public static string Word(BandOutlook outlook) => outlook switch
    {
        BandOutlook.Good => "Good",
        BandOutlook.Fair => "Fair",
        BandOutlook.Poor => "Poor",
        _ => "…"
    };

    public static ConditionTone Tone(BandOutlook outlook) => outlook switch
    {
        BandOutlook.Good => ConditionTone.Good,
        BandOutlook.Fair => ConditionTone.Fair,
        BandOutlook.Poor => ConditionTone.Poor,
        _ => ConditionTone.Waiting
    };

    static BandOutlook Rate(string group, double? sfi, double? kIndex, double elevation, double lat, double geomag, DateTime utc)
    {
        if (sfi is null || kIndex is null) return BandOutlook.Waiting;

        double score = group switch
        {
            "80-40" => LowScore(sfi.Value, elevation),
            "30-20" => MidScore(sfi.Value, elevation),
            "17-15" => HighScore(sfi.Value, elevation),
            _ => TopScore(sfi.Value, elevation)
        };

        score -= StormPenalty(kIndex.Value, geomag, group);
        score += SeasonAdjust(group, lat, utc, elevation);

        if (score >= 3) return BandOutlook.Good;
        if (score >= 1.4) return BandOutlook.Fair;
        return BandOutlook.Poor;
    }

    static double LowScore(double sfi, double elevation)
    {
        double score = 1.2;
        if (elevation < -6) score += 2.0;
        else if (elevation < 6) score += 1.4;
        else score -= 0.4;
        if (sfi >= 90) score += 0.3;
        return score;
    }

    static double MidScore(double sfi, double elevation)
    {
        double score = 1.6;
        if (elevation >= 6) score += 1.1;
        else if (elevation > -6) score += 0.8;
        else score += 0.3;
        score += sfi >= 120 ? 0.8 : sfi >= 90 ? 0.3 : -0.4;
        return score;
    }

    static double HighScore(double sfi, double elevation)
    {
        double score = 0.6;
        if (elevation >= 6) score += 1.6;
        else if (elevation > -6) score += 0.5;
        else score -= 0.8;
        score += sfi >= 140 ? 1.4 : sfi >= 120 ? 0.9 : sfi >= 90 ? 0.1 : -0.8;
        return score;
    }

    static double TopScore(double sfi, double elevation)
    {
        double score = 0.2;
        if (elevation >= 10) score += 1.5;
        else if (elevation >= 6) score += 0.8;
        else if (elevation > -6) score += 0.1;
        else score -= 1.0;
        score += sfi >= 150 ? 1.6 : sfi >= 120 ? 0.8 : sfi >= 100 ? 0.0 : -1.0;
        return score;
    }

    static double StormPenalty(double k, double geomag, string group)
    {
        if (k < 3) return 0;
        double latFactor = Math.Abs(geomag) >= 55 ? 1.35 : Math.Abs(geomag) >= 40 ? 1.1 : 0.85;
        double bandFactor = group is "12-10" or "17-15" ? 1.15 : group == "30-20" ? 1.0 : 0.75;
        double kFactor = k >= 5 ? 1.8 : 0.7;
        return kFactor * latFactor * bandFactor;
    }

    static double SeasonAdjust(string group, double lat, DateTime utc, double elevation)
    {
        bool north = lat >= 0;
        int month = utc.Month;
        bool summer = north ? month is >= 4 and <= 9 : month is <= 3 or >= 10;
        if (group is "80-40" && !summer && elevation < 0) return 0.3;
        if (group is "12-10" && summer && elevation >= 6) return 0.2;
        if (group is "12-10" && !summer) return -0.2;
        return 0;
    }

    static double JulianDays(DateTime utc)
    {
        var epoch = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        return (utc - epoch).TotalDays;
    }

    static double SolarDeclinationRad(double n)
    {
        double meanLong = DegToRad((280.460 + 0.9856474 * n) % 360);
        double anomaly = DegToRad((357.528 + 0.9856003 * n) % 360);
        double lambda = meanLong + DegToRad(1.915) * Math.Sin(anomaly) + DegToRad(0.020) * Math.Sin(2 * anomaly);
        double epsilon = DegToRad(23.439 - 0.0000004 * n);
        return Math.Asin(Math.Sin(epsilon) * Math.Sin(lambda));
    }

    static double HourAngleRad(double lonDeg, DateTime utc, double n)
    {
        double gmst = (280.46061837 + 360.98564736629 * n) % 360;
        if (gmst < 0) gmst += 360;
        double ra = RightAscensionDeg(n);
        double ha = gmst + lonDeg - ra;
        return DegToRad(ha);
    }

    static double RightAscensionDeg(double n)
    {
        double meanLong = DegToRad((280.460 + 0.9856474 * n) % 360);
        double anomaly = DegToRad((357.528 + 0.9856003 * n) % 360);
        double lambda = meanLong + DegToRad(1.915) * Math.Sin(anomaly) + DegToRad(0.020) * Math.Sin(2 * anomaly);
        double epsilon = DegToRad(23.439 - 0.0000004 * n);
        double ra = RadToDeg(Math.Atan2(Math.Cos(epsilon) * Math.Sin(lambda), Math.Cos(lambda)));
        return (ra + 360) % 360;
    }

    static double EquationOfTimeMinutes(double n)
    {
        double meanLong = (280.460 + 0.9856474 * n) % 360;
        double ra = RightAscensionDeg(n);
        double eq = 4 * (meanLong - ra);
        if (eq > 20) eq -= 1440;
        if (eq < -20) eq += 1440;
        return eq;
    }

    static double DegToRad(double deg) => deg * Math.PI / 180.0;
    static double RadToDeg(double rad) => rad * 180.0 / Math.PI;
}
