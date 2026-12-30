using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rose.Scenes;

/// <summary>Where the time of a frame goes, by kind of component. Measuring costs a little itself, so it is done only while someone looks.</summary>
internal sealed class SceneTimings
{
    public struct Cost
    {
        public long Ticks, Bytes;
        public int Calls;
    }

    private readonly Dictionary<Type, Cost> _components = new();
    /// <summary>Moving bodies, and finding out what touches what.</summary>
    public long Physics;

    public static (long Ticks, long Bytes) Now => (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());

    public void Add(Type component, (long Ticks, long Bytes) since)
    {
        var (ticks, bytes) = Now;
        ref var cost = ref CollectionsMarshal.GetValueRefOrAddDefault(_components, component, out _);
        cost.Ticks += ticks - since.Ticks;
        cost.Bytes += bytes - since.Bytes;
        cost.Calls++;
    }

    /// <summary>What there was since the last time. The names, not the types: those of old scripts must be free to go.</summary>
    public (string Component, bool Script, Cost Cost)[] Take()
    {
        var all = _components.Select(c => (c.Key.Name, c.Key.Assembly != typeof(SceneTimings).Assembly, c.Value)).ToArray();
        _components.Clear();
        Physics = 0;
        return all;
    }
}
