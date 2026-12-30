using System.Diagnostics;

namespace Rose.Sim;

/// <summary>
/// The shared half of a game: pure simulation over a <see cref="World"/>, no SDL, no rendering.
/// The server runs it headless; the client runs it too (for prediction, and in listen mode).
/// The presentation half stays in <c>IGame</c>.
/// </summary>
public interface ISimulation
{
    World World { get; }
    void Init();
    /// <summary>One fixed tick. <see cref="Time.Tick"/> is the tick number (starting at 1).</summary>
    void Tick(in Time time);
    void Shutdown();
}

public sealed record HeadlessOptions
{
    public double TickRate { get; init; } = 20;
    /// <summary>Stop after this many ticks. 0 runs until cancelled.</summary>
    public long MaxTicks { get; init; }
    /// <summary>Run ticks back to back instead of in real time (tests, benchmarks, replays).</summary>
    public bool Unpaced { get; init; }
    /// <summary>Ticks a slow frame may catch up before the backlog is dropped (and logged).</summary>
    public int MaxCatchUpTicks { get; init; } = 5;
    /// <summary>Told how many ticks were dropped, when some are.</summary>
    public Action<int>? OnDropped { get; init; }
}

public readonly record struct HeadlessStats(long Ticks, long DroppedTicks, double SlowestTickMs, double AverageTickMs);

/// <summary>
/// The server loop: fixed ticks in real time on a plain thread, no window, no SDL. When it falls
/// behind it says so, rather than silently dropping ticks.
/// </summary>
public static class HeadlessLoop
{
    public static HeadlessStats Run(ISimulation simulation, HeadlessOptions options, Action<Time>? afterTick = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        ArgumentNullException.ThrowIfNull(options);
        if (!(options.TickRate > 0)) throw new ArgumentOutOfRangeException(nameof(options), "TickRate must be positive");
        var step = 1.0 / options.TickRate;
        var clock = new FixedClock(step, Math.Max(1, options.MaxCatchUpTicks));
        var watch = Stopwatch.StartNew();
        double busy = 0, slowest = 0;
        long ticks = 0;
        simulation.Init();
        // Start the clock after Init, so a slow load does not count as tick backlog.
        var last = watch.Elapsed.TotalSeconds;
        try
        {
            while (!cancel.IsCancellationRequested && (options.MaxTicks == 0 || ticks < options.MaxTicks))
            {
                int steps;
                if (options.Unpaced)
                {
                    steps = clock.Advance(step);
                }
                else
                {
                    var now = watch.Elapsed.TotalSeconds;
                    steps = clock.Advance(now - last);
                    last = now;
                    if (clock.LastDroppedSteps > 0)
                    {
                        Log.Warn($"Server fell behind: dropped {clock.LastDroppedSteps} tick(s) at tick {clock.Tick} ({clock.DroppedSteps} total)");
                        options.OnDropped?.Invoke(clock.LastDroppedSteps);
                    }
                }

                for (var i = 0; i < steps && (options.MaxTicks == 0 || ticks < options.MaxTicks); i++)
                {
                    var started = watch.Elapsed.TotalMilliseconds;
                    var time = clock.StepSnapshot(i, steps);
                    simulation.Tick(time);
                    afterTick?.Invoke(time);
                    var took = watch.Elapsed.TotalMilliseconds - started;
                    busy += took;
                    slowest = Math.Max(slowest, took);
                    ticks++;
                }

                if (!options.Unpaced)
                {
                    // Sleep until the next tick is due. Sleep is coarse, so wake a little early.
                    var untilNext = (step - clock.Alpha * step) * 1000.0;
                    if (untilNext > 2) Thread.Sleep(TimeSpan.FromMilliseconds(untilNext - 1));
                    else Thread.Yield();
                }
            }
        }
        finally
        {
            simulation.Shutdown();
        }
        return new HeadlessStats(ticks, clock.DroppedSteps, slowest, ticks == 0 ? 0 : busy / ticks);
    }
}
