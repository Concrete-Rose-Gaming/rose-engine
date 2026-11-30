namespace Rose;

/// <summary>
/// Frame timing handed to game code. The three values are deliberately distinct so a render-rate
/// update cannot accidentally do simulation work: simulate with <see cref="Fixed"/>, animate
/// cosmetics with <see cref="Delta"/>, interpolate drawing with <see cref="Alpha"/>.
/// </summary>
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

    public FixedClock(double fixedStep = 1.0 / 60.0, int maxStepsPerFrame = 8)
    {
        if (fixedStep <= 0) throw new ArgumentOutOfRangeException(nameof(fixedStep));
        if (maxStepsPerFrame < 1) throw new ArgumentOutOfRangeException(nameof(maxStepsPerFrame));
        FixedStep = fixedStep;
        MaxStepsPerFrame = maxStepsPerFrame;
    }

    public double FixedStep { get; }
    public int MaxStepsPerFrame { get; }
    public double Total { get; private set; }
    public long Frame { get; private set; }
    public long Tick { get; private set; }
    public float Delta { get; private set; }
    public float TimeScale { get; set; } = 1f;
    /// <summary>Total fixed steps thrown away because a frame hit <see cref="MaxStepsPerFrame"/>.</summary>
    public long DroppedSteps { get; private set; }
    /// <summary>Steps dropped by the most recent <see cref="Advance"/>. A server logs this; it must never be silent.</summary>
    public int LastDroppedSteps { get; private set; }

    /// <summary>
    /// Advance by <paramref name="elapsedSeconds"/> of real time. Returns the number of fixed ticks
    /// to simulate this frame (clamped, so a long stall cannot cause a spiral of death).
    /// </summary>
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

    public Time Snapshot() => new((float)FixedStep, Delta, Alpha, Total, Frame, Tick);

    /// <summary>
    /// The time to hand to fixed step <paramref name="index"/> (0-based) of the <paramref name="steps"/>
    /// returned by the last <see cref="Advance"/>: each step sees its own tick number, and Alpha 0.
    /// </summary>
    public Time StepSnapshot(int index, int steps) =>
        new((float)FixedStep, Delta, 0f, Total, Frame, Tick - steps + index + 1);
}
