using System.Collections.Concurrent;
using BandPulse.Models;

namespace BandPulse.Sources;

/// <summary>
/// Holds parsed spots so the MQTT receive path can return immediately.
/// When the queue falls behind the newest received spot, older backlog is skipped
/// so processing can catch up instead of drifting further behind real time.
/// </summary>
public sealed class SpotIngestQueue
{
    public const int BatchSize = 1000;
    public const int CatchUpQueueDepth = 800;
    public static readonly TimeSpan CatchUpLag = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan StaleBehindNewest = TimeSpan.FromSeconds(60);

    readonly ConcurrentQueue<Spot> _queue = new();
    int _count;
    long _newestReceivedTicks;
    long _newestProcessedTicks;
    int _dropped;

    public int Count => Volatile.Read(ref _count);
    public int Dropped => Volatile.Read(ref _dropped);

    public DateTime? NewestReceivedUtc => ReadUtc(ref _newestReceivedTicks);
    public DateTime? NewestProcessedUtc => ReadUtc(ref _newestProcessedTicks);

    public void Enqueue(Spot spot)
    {
        _queue.Enqueue(spot);
        Interlocked.Increment(ref _count);
        Touch(ref _newestReceivedTicks, spot.Utc);
    }

    public void Clear()
    {
        while (_queue.TryDequeue(out _)) { }
        Interlocked.Exchange(ref _count, 0);
        Interlocked.Exchange(ref _newestReceivedTicks, 0);
        Interlocked.Exchange(ref _newestProcessedTicks, 0);
        Interlocked.Exchange(ref _dropped, 0);
    }

    public List<Spot> DrainBatch(DateTime utcNow, int max = BatchSize)
    {
        var batch = new List<Spot>(Math.Min(max, Math.Max(Count, 0)));
        DateTime? newestReceived = NewestReceivedUtc;
        bool behind = Count >= CatchUpQueueDepth ||
                      (newestReceived is DateTime newest &&
                       NewestProcessedUtc is DateTime processed &&
                       newest - processed > CatchUpLag);

        while (batch.Count < max && _queue.TryDequeue(out var spot))
        {
            Interlocked.Decrement(ref _count);
            if (behind && newestReceived is DateTime latest && latest - spot.Utc > StaleBehindNewest)
            {
                Interlocked.Increment(ref _dropped);
                continue;
            }

            batch.Add(spot);
            Touch(ref _newestProcessedTicks, spot.Utc);
        }

        _ = utcNow;
        return batch;
    }

    public bool IsCatchingUp(DateTime utcNow)
    {
        if (Count >= CatchUpQueueDepth) return true;
        if (NewestProcessedUtc is not DateTime processed) return Count > 0;
        if (utcNow - processed > CatchUpLag) return true;
        if (NewestReceivedUtc is DateTime received && received - processed > CatchUpLag) return true;
        return false;
    }

    static void Touch(ref long target, DateTime utc)
    {
        long ticks = utc.ToUniversalTime().Ticks;
        long current;
        do
        {
            current = Volatile.Read(ref target);
            if (ticks <= current) return;
        }
        while (Interlocked.CompareExchange(ref target, ticks, current) != current);
    }

    static DateTime? ReadUtc(ref long ticks)
    {
        long value = Volatile.Read(ref ticks);
        return value <= 0 ? null : new DateTime(value, DateTimeKind.Utc);
    }
}
