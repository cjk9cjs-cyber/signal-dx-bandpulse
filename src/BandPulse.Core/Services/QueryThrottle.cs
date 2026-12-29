namespace BandPulse.Services;

public static class QueryThrottle
{
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(5);

    public static bool CanQuery(DateTime? lastUtc, DateTime nowUtc) =>
        lastUtc is null || nowUtc - lastUtc.Value >= MinimumInterval;

    public static TimeSpan Remaining(DateTime? lastUtc, DateTime nowUtc)
    {
        if (lastUtc is null) return TimeSpan.Zero;
        var left = MinimumInterval - (nowUtc - lastUtc.Value);
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }
}
