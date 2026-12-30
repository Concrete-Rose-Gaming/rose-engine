namespace Rose;

/// <summary>
/// Frame timing handed to game code. The three values are deliberately distinct so a render-rate
/// update cannot accidentally do simulation work: simulate with <see cref="Fixed"/>, animate
/// cosmetics with <see cref="Delta"/>, interpolate drawing with <see cref="Alpha"/>.
/// </summary>
/// <param name="Fixed">Seconds of one simulation step. Always the same.</param>
/// <param name="Delta">Seconds since the last frame.</param>
/// <param name="Alpha">How far this frame is between the last two steps, from 0 to 1: for drawing things in between.</param>
/// <param name="Total">Seconds since the start.</param>
/// <param name="Frame">The number of this frame.</param>
/// <param name="Tick">The number of this simulation step.</param>
public readonly record struct Time(
    float Fixed,
    float Delta,
    float Alpha,
    double Total,
    long Frame,
    long Tick);

/// <summary>
/// Fixed-timestep accumulator. Feed it real elapsed time once per rendered frame; it tells you how
/// many simulation ticks to run and the interpolation factor between the last two states.
/// </summary>
public sealed class FixedClock
{
    private double _accumulator;

    /// <summary>A clock that starts at 0.</summary>
    /// <param name="fixedStep">Seconds of one simulation step. Above 0.</param>
    /// <param name="maxStepsPerFrame">The most steps in one frame. When more are due, time is dropped, so that a slow computer does not get slower and slower.</param>
    public FixedClock(double fixedStep = 1.0 / 60.0, int maxStepsPerFrame = 8)
    {
        if (fixedStep <= 0) throw new ArgumentOutOfRangeException(nameof(fixedStep));
        if (maxStepsPerFrame < 1) throw new ArgumentOutOfRangeException(nameof(maxStepsPerFrame));
        FixedStep = fixedStep;
        MaxStepsPerFrame = maxStepsPerFrame;
    }

    /// <summary>Seconds of one simulation step.</summary>
    public double FixedStep { get; }
    /// <summary>The most simulation steps in one frame.</summary>
    public int MaxStepsPerFrame { get; }
    /// <summary>Seconds since the start, by this clock: with <see cref="TimeScale"/>.</summary>
    public double Total { get; private set; }
    /// <summary>How many frames there were.</summary>
    public long Frame { get; private set; }
    /// <summary>How many simulation steps there were.</summary>
    public long Tick { get; private set; }
    /// <summary>Seconds that the last frame took, by this clock.</summary>
    public float Delta { get; private set; }
    /// <summary>How fast this clock goes: 1 is real time, 0.5 half as fast, 0 stands still.</summary>
    public float TimeScale { get; set; } = 1f;
    /// <summary>Total fixed steps thrown away because a frame hit <see cref="MaxStepsPerFrame"/>.</summary>
    public long DroppedSteps { get; private set; }
    /// <summary>Steps dropped by the most recent <see cref="Advance"/>. A server logs this; it must never be silent.</summary>
    public int LastDroppedSteps { get; private set; }

    /// <summary>
    /// Advance by <paramref name="elapsedSeconds"/> of real time. Returns the number of fixed ticks
    /// to simulate this frame (clamped, so a long stall cannot cause a spiral of death).
    /// </summary>
    /// <param name="elapsedSeconds">Real seconds since the last call. Anything below 0, or not a number, counts as 0.</param>
    public int Advance(double elapsedSeconds)
    {
        if (!(elapsedSeconds >= 0) || double.IsInfinity(elapsedSeconds)) elapsedSeconds = 0;
        var scaled = elapsedSeconds * TimeScale;
        Delta = (float)scaled;
        Total += scaled;
        Frame++;
        _accumulator += scaled;

        var steps = (int)Math.Min(Math.Floor(_accumulator / FixedStep), MaxStepsPerFrame);
        _accumulator -= steps * FixedStep;
        // If we hit the clamp, drop the backlog rather than carrying it into the next frame.
        LastDroppedSteps = 0;
        if (steps == MaxStepsPerFrame && _accumulator >= FixedStep)
        {
            var dropped = Math.Floor(_accumulator / FixedStep);
            LastDroppedSteps = dropped >= int.MaxValue ? int.MaxValue : (int)dropped;
            DroppedSteps += LastDroppedSteps;
            _accumulator %= FixedStep;
        }
        Tick += steps;
        return steps;
    }

    /// <summary>Interpolation factor in [0,1) between the previous and current simulation state.</summary>
    public float Alpha => (float)(_accumulator / FixedStep);

    /// <summary>The time as it is now, to hand to code that draws.</summary>
    public Time Snapshot() => new((float)FixedStep, Delta, Alpha, Total, Frame, Tick);

    /// <summary>
    /// The time to hand to fixed step <paramref name="index"/> (0-based) of the <paramref name="steps"/>
    /// returned by the last <see cref="Advance"/>: each step sees its own tick number, and Alpha 0.
    /// </summary>
    /// <param name="index">Which step of this frame, from 0.</param>
    /// <param name="steps">How many steps this frame has.</param>
    public Time StepSnapshot(int index, int steps) =>
        new((float)FixedStep, Delta, 0f, Total, Frame, Tick - steps + index + 1);
}
