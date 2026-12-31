using System.Runtime.ExceptionServices;
using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>What a server of one zone and a server of rooms have in common: starting once, and stopping so that nobody loses anything, whatever goes wrong on the way.</summary>
/// <param name="world">What the loop is told that it runs.</param>
/// <param name="start">Once, before the first tick.</param>
/// <param name="save">Hand over what everybody has. While they are all still there.</param>
/// <param name="end">What the game does at its very end, after everything is written: one for each copy of its rules. Gone through as they are done.</param>
internal sealed class HostLifecycle(NetServer net, Arrivals arrivals, Func<World> world, Action start, Action<Time> tick, Action save, Func<IEnumerable<Action>> end) : ISimulation
{
    private bool _started;

    public World World => world();
    public TickTimes TickTimes { get; } = new();

    public void RememberPlayers(IPlayerStore store)
    {
        if (_started) throw new InvalidOperationException("Before the server starts");
        arrivals.RememberPlayers(store);
    }

    public void Init()
    {
        if (_started) return;
        _started = true;
        start();
    }

    public void Tick(in Time time)
    {
        if (!_started) throw new InvalidOperationException("Start the server first");
        TickTimes.Begin();
        tick(time);
        TickTimes.End();
    }

    public void Shutdown()
    {
        if (!_started) return;
        _started = false;
        // What is left to end is only looked up once everybody has gone.
        Each(new[] { save, net.Stop, arrivals.Finish }.Concat(end()));
    }

    public void Dispose()
    {
        try { Shutdown(); }
        finally
        {
            arrivals.Finish();
            net.Dispose();
        }
    }

    /// <summary>All of them, also when one fails. The first failure comes out at the end.</summary>
    internal static void Each(IEnumerable<Action> steps)
    {
        Exception? first = null;
        foreach (var step in steps)
        {
            try { step(); }
            catch (Exception ex)
            {
                Log.Error($"Something failed while the server stopped, and it goes on stopping: {ex.GetType().Name}: {ex.Message}");
                first ??= ex;
            }
        }
        if (first is not null) ExceptionDispatchInfo.Throw(first);
    }
}
