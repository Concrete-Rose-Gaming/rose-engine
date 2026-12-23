using System.Numerics;
using Rose.Maps;
using Rose.Sim;

namespace Sandbox.Sim;

/// <summary>
/// A few creatures that keep picking somewhere to go, on any floor, and find their way there. Server only:
/// clients just see them move. This is the pattern for any creature that walks: ask, wait, walk, ask again.
/// </summary>
public sealed class Wanderers
{
    public const float Speed = 130f;
    private const uint RestTicks = 20;

    private readonly World _world;
    private readonly Random _random = new(12);

    public Wanderers(World world, TileMap map, int count)
    {
        _world = world;
        Paths = new PathService(map);
        for (var i = 0; i < count; i++)
        {
            var e = world.Create();
            world.AssignNetId(e);
            world.Set(e, default(Wanderer));
            world.Set(e, new Sprite { Kind = SpriteKind.Budling, Size = 60, Layer = 1, Tint = SandboxSimulation.Rgba(1f, 0.8f, 0.45f, 1f) });
            world.Set(e, new Transform2D { Place = Somewhere(), Depth = -10 });
        }
    }

    public PathService Paths { get; }

    public void Tick(uint tick)
    {
        foreach (var item in _world.Query<Wanderer, Transform2D>())
        {
            ref var w = ref item.Item1;
            ref var t = ref item.Item2;
            if (w.Path is null)
            {
                if (tick < w.RestUntilTick) continue;
                // The inspector can drop one into a wall; start again from the nearest open tile.
                if (!Paths.Map.Fits(t.Place, PlayerMovement.BodyRadius) && Paths.Map.TryFindNearest(t.Place, out var free)) t.Place = free;
                w.Path = Paths.Request(t.Place, Somewhere(), PlayerMovement.BodyRadius);
                w.Walker = default;
            }
            if (w.Path.Status == PathStatus.Pending) continue;
            if (w.Path.HasPath)
            {
                var place = t.Place;
                var result = w.Walker.Walk(Paths.Map, w.Path, ref place, Speed * PlayerMovement.Step);
                t.Place = place;
                if (result == WalkResult.Walking) continue;
            }
            w.Path = null;
            w.RestUntilTick = tick + RestTicks;
        }
        Paths.Tick();
    }

    /// <summary>A random open tile. The floor is picked first, so small upper floors get their share of visits.</summary>
    private MapPosition Somewhere()
    {
        var map = Paths.Map;
        var size = new Vector2(map.Width, map.Height) * map.TileSize;
        var spot = map.Origin + new Vector2(_random.NextSingle(), _random.NextSingle()) * size;
        return map.TryFindNearest(new MapPosition(spot, _random.Next(map.Floors)), out var found)
            ? found : throw new InvalidOperationException("The map has nowhere to stand");
    }
}
