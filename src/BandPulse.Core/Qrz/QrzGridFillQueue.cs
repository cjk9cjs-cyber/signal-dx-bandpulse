namespace BandPulse.Qrz;

/// <summary>
/// Queues missing DX Feed callsigns for QRZ grid lookup and spaces the lookups.
/// </summary>
public sealed class QrzGridFillQueue
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(3);

    readonly object _gate = new();
    readonly HashSet<string> _queued = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _finished = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> _order = new();
    DateTime _lastTakeUtc = DateTime.MinValue;

    public int Pending
    {
        get { lock (_gate) return _order.Count; }
    }

    public bool Enqueue(string? callsign)
    {
        string call = QrzPage.NormalizeCall(callsign);
        if (call.Length == 0) return false;
        lock (_gate)
        {
            if (_finished.Contains(call) || !_queued.Add(call)) return false;
            _order.Enqueue(call);
            return true;
        }
    }

    public bool TryTake(DateTime utcNow, out string call)
    {
        call = "";
        lock (_gate)
        {
            if (_order.Count == 0) return false;
            if (_lastTakeUtc != DateTime.MinValue && utcNow - _lastTakeUtc < MinInterval)
                return false;
            call = _order.Dequeue();
            _queued.Remove(call);
            _lastTakeUtc = utcNow;
            return true;
        }
    }

    public void MarkFinished(string? callsign)
    {
        string call = QrzPage.NormalizeCall(callsign);
        if (call.Length == 0) return;
        lock (_gate) _finished.Add(call);
    }
}
