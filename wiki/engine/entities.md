# Entities

`Rose.Sim` keeps a world of things as entities with components. It is made for thousands of them, and for being sent over a network. Rose Editor's scenes don't use it.

```csharp
public struct Place { public Vector2 At; }
public struct Speed { public Vector2 PerSecond; }
public struct Fading { public float SecondsLeft; }

public sealed class Leaves : ISimulation
{
    public World World { get; } = new();
    private readonly CommandBuffer _later = new();

    public void Init()
    {
        for (var i = 0; i < 1000; i++)
        {
            var leaf = World.Create();
            World.Set(leaf, new Place { At = new(i, 0) });
            World.Set(leaf, new Speed { PerSecond = new(3, -20) });
        }
    }

    public void Tick(in Time time)
    {
        foreach (var item in World.Query<Place, Speed>())
        {
            item.Item1.At += item.Item2.PerSecond * time.Fixed; // the component itself, not a copy
            if (item.Item1.At.Y < -500 && !World.Has<Fading>(item.Entity))
                _later.Set(item.Entity, new Fading { SecondsLeft = 1 });
        }
        _later.Playback(World);

        foreach (var item in World.Query<Fading>())
            if ((item.Item1.SecondsLeft -= time.Fixed) <= 0) World.Destroy(item.Entity);
    }

    public void Shutdown() { }
}
```

- An [`Entity`](xref:Rose.Sim.Entity) is a number. It has no methods, and one that was destroyed is never mistaken for a new one.
- A component is a plain `struct`. All of one kind lie side by side in memory, which is what makes going over them fast.
- `Query` takes up to three kinds, and gives those entities that have them all.
- During a query you may destroy the entity that you are at. For anything else that adds or takes away, write it into a
  [`CommandBuffer`](xref:Rose.Sim.CommandBuffer) and play that back afterwards.

## Without a window

[`HeadlessLoop`](xref:Rose.Sim.HeadlessLoop) runs a simulation in real time on a server, 20 times a second for instance, and says so when it falls behind.

```csharp
var stats = HeadlessLoop.Run(new Leaves(), new HeadlessOptions { TickRate = 20, MaxTicks = 200 });
Log.Info($"A tick took {stats.AverageTickMs:0.00} ms");
```
