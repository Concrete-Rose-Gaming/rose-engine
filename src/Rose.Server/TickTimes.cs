using System.Diagnostics;

namespace Rose.Server;

/// <summary>How long a server's ticks take, since the last time someone asked.</summary>
public sealed class TickTimes
{
    private long _count, _started;
    private double _sum, _slowest;

    internal void Begin() => _started = Stopwatch.GetTimestamp();

    internal void End()
    {
        var ms = Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        _count++;
        _sum += ms;
        _slowest = Math.Max(_slowest, ms);
    }

    /// <summary>Of the ticks since the last call. On the thread that ticks.</summary>
    public (long Count, double AverageMs, double SlowestMs) Take()
    {
        var taken = (_count, _count == 0 ? 0 : _sum / _count, _slowest);
        (_count, _sum, _slowest) = (0, 0, 0);
        return taken;
    }
}
