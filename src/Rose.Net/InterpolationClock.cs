namespace Rose.Net;

/// <summary>
/// Decides which server tick a client draws remote entities at: a little behind the newest snapshot,
/// so there is (nearly) always a snapshot either side to blend between. It runs at the server's
/// tick rate and is nudged gently toward the target as snapshots arrive, so jitter does not make
/// the world stutter; a big jump (a stall, a reconnect) snaps.
/// Feed it the same clock you render with.
/// </summary>
public sealed class InterpolationClock(double delayTicks = 2)
{
    private uint _newest;
    private double _sinceNewest;
    private bool _started;

    /// <summary>How far behind the newest snapshot to draw, in ticks. More hides more loss, at the cost of latency.</summary>
    public double DelayTicks { get; set; } = delayTicks;
    /// <summary>The fractional server tick to draw this frame.</summary>
    public double RenderTick { get; private set; }

    public void OnSnapshot(uint tick)
    {
        if (tick <= _newest) return;
        _newest = tick;
        _sinceNewest = 0;
    }

    /// <summary>Advance by <paramref name="seconds"/> of render time. Returns <see cref="RenderTick"/>.</summary>
    public double Advance(double seconds, double tickRate)
    {
        if (_newest == 0 || !(tickRate > 0)) return RenderTick;
        if (!(seconds >= 0) || double.IsInfinity(seconds)) seconds = 0;
        _sinceNewest += seconds;
        // Where the server is now (as far as we can tell), minus the delay.
        var target = _newest + Math.Min(_sinceNewest * tickRate, 4) - DelayTicks;
        if (!_started)
        {
            RenderTick = target;
            _started = true;
            return RenderTick;
        }
        RenderTick += seconds * tickRate;
        var error = target - RenderTick;
        if (Math.Abs(error) > 6) RenderTick = target;
        else RenderTick += error * Math.Min(1, seconds * 4);
        return RenderTick;
    }

    public void Reset()
    {
        _newest = 0;
        _sinceNewest = 0;
        _started = false;
        RenderTick = 0;
    }
}
