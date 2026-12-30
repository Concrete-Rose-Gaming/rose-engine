using System.Numerics;
using Rose.Data;
using Rose.Formats;
using Rose.Maps;
using Rose.Scenes;
using Rose.Serialization;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Benchmarks;

/// <summary>A piece of work to measure. <paramref name="Make"/> prepares it, which is not measured.</summary>
internal sealed record Benchmark(string Name, int Times, Func<Workload> Make);

internal sealed class Workload(Action run, Action? done = null) : IDisposable
{
    public void Run() => run();
    public void Dispose() => done?.Invoke();
}

public sealed partial class Turner : Behaviour
{
    public float Speed = 1;
    private float _way;
    public override void Update(float seconds) => Object.Rotation = new Vector3(0, 0, _way += Speed * seconds);
}

internal static class Workloads
{
    private const float Frame = 1 / 60f;
    private static float _sink;

    public static IReadOnlyList<Benchmark> All { get; } =
    [
        new("a frame of 5,000 scripts", 60, () => Playing(false, s => { for (var i = 0; i < 5000; i++) Put(s, new(i, 0, 0), new Turner()); }, 1)),
        new("a second of 200 crates in a heap, 2D", 8, () => Playing(false, s => Heap(s, 200, false), 60)),
        new("a second of 200 crates in a heap, 3D", 8, () => Playing(true, s => Heap(s, 200, true), 60)),
        new("a second of 200 walkers among 1,000 walls, 3D", 8, () => Playing(true, Walkers, 60)),
        new("reading a scene of 2,000 objects", 10, () => File(read: true)),
        new("writing a scene of 2,000 objects", 10, () => File(read: false)),
        new("making and removing 1,000 objects", 20, MakeAndRemove),
        new("moving 100,000 entities", 60, Entities),
        new("a snapshot of 1,000 entities", 60, Snapshots),
        new("100 paths across a map of 128 by 128", 10, Paths),
    ];

    /// <summary>What times are measured in: some arithmetic, some memory, some branches.</summary>
    public static void Unit()
    {
        var numbers = new int[20_000];
        var x = 12345u;
        for (var i = 0; i < numbers.Length; i++) numbers[i] = (int)((x = x * 1664525 + 1013904223) >> 1);
        Array.Sort(numbers);
        var sum = 0f;
        for (var i = 1; i < numbers.Length; i++) sum += MathF.Sqrt(numbers[i] - (float)numbers[i - 1]);
        _sink = sum;
    }

    private static SceneObject Put(Scene scene, Vector3 at, params Behaviour[] behaviours)
    {
        var o = scene.Add("thing");
        o.Position = at;
        foreach (var b in behaviours) o.Add(b);
        return o;
    }

    private static (SceneHost Host, Action Done) Host()
    {
        var folder = Directory.CreateTempSubdirectory("rose-bench-").FullName;
        using (var stream = System.IO.File.Create(Path.Combine(folder, Manifest.FileName))) new Manifest().Write(stream);
        return (new SceneHost(new DataStore(folder), new Input()), () => Directory.Delete(folder, recursive: true));
    }

    /// <summary>A scene that plays. The same one goes on from one time to the next.</summary>
    private static Workload Playing(bool is3D, Action<Scene> fill, int frames)
    {
        var (host, done) = Host();
        var scene = new Scene(host) { Name = "bench", Is3D = is3D };
        fill(scene);
        var player = new ScenePlayer(scene, _ => throw new FileNotFoundException(), e => throw new InvalidOperationException(e));
        return new Workload(() =>
        {
            for (var i = 0; i < frames; i++) { player.Update(Frame); player.FixedUpdate(Frame); }
        }, done);
    }

    private static void Heap(Scene scene, int count, bool is3D)
    {
        var random = new Random(7);
        var size = is3D ? 1f : 32f;
        Put(scene, new(0, -size, 0), new BoxCollider { Size = new(100 * size, size, 100 * size) });
        for (var i = 0; i < count; i++)
            // Something always moves: a heap that sleeps would measure nothing.
            Put(scene, new((random.NextSingle() - 0.5f) * 20 * size, (1 + i * 0.3f) * size, is3D ? (random.NextSingle() - 0.5f) * 8 : 0),
                new BoxCollider { Size = new(size, size, size) }, new Body { Bounce = 1, Friction = 0 });
    }

    private sealed class Walker : Behaviour
    {
        public Vector3 Way;
        public override string DataTypeName => "Rose.Benchmarks.Walker";
        public override void VisitData(IDataVisitor visitor) { }
        public override void FixedUpdate(float seconds)
        {
            if (Object.Move(Way * seconds) != Blocked.None) Way = -Way;
        }
    }

    private static void Walkers(Scene scene)
    {
        var random = new Random(7);
        for (var i = 0; i < 1000; i++)
        {
            var wall = Put(scene, new(i % 32 * 6, 0, i / 32 * 6), new BoxCollider { Size = new(3, 2, 0.5f) });
            wall.Rotation = new Vector3(0, random.Next(360), 0);
        }
        for (var i = 0; i < 200; i++)
        {
            var angle = random.NextSingle() * MathF.Tau;
            Put(scene, new(i % 16 * 12 + 3, 0, i / 16 * 12 + 3), new BoxCollider { Size = new(0.8f, 1.8f, 0.8f) }, new Walker { Way = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * 6 });
        }
    }

    private static Workload File(bool read)
    {
        var (host, done) = Host();
        var scene = new Scene(host) { Name = "bench", Is3D = true };
        for (var i = 0; i < 2000; i++) Put(scene, new(i, 1, 2), new BoxCollider(), new Shape3D(), new Turner());
        var text = SceneFile.Write(scene);
        return new Workload(read ? () => SceneFile.Read(text, host, "bench") : () => SceneFile.Write(scene), done);
    }

    private static Workload MakeAndRemove()
    {
        var (host, done) = Host();
        var scene = new Scene(host) { Name = "bench" };
        var player = new ScenePlayer(scene, _ => throw new FileNotFoundException(), e => throw new InvalidOperationException(e));
        return new Workload(() =>
        {
            for (var i = 0; i < 1000; i++) Put(scene, new(i * 40, 0, 0), new BoxCollider { Size = new(20, 20, 1) }, new Turner());
            player.Update(Frame);
            player.FixedUpdate(Frame);
            foreach (var o in scene.Objects.ToArray()) o.Destroy();
            player.Update(Frame);
        }, done);
    }

    private static Workload Entities()
    {
        var world = new World();
        for (var i = 0; i < 100_000; i++)
        {
            var e = world.Create();
            world.Set(e, new Transform2D { Position = new(i, 0) });
            if (i % 4 != 0) world.Set(e, new Orbiter());
        }
        return new Workload(() =>
        {
            foreach (var item in world.Query<Transform2D, Orbiter>()) item.Item1.Position += new Vector2(1, 0.5f);
        });
    }

    private static Workload Snapshots()
    {
        var sim = new SandboxSimulation(orbiters: 1000);
        sim.Init();
        var schema = SandboxSimulation.CreateSchema();
        var writer = new BitWriter();
        uint tick = 1;
        var last = SnapshotCapture.Capture(schema, sim.World, tick, 1);
        return new Workload(() =>
        {
            sim.Tick(new Time(Frame, 0.05f, 0, tick * 0.05, tick, tick));
            var next = SnapshotCapture.Capture(schema, sim.World, ++tick, 1);
            writer.Reset();
            SnapshotCodec.Encode(next, last, writer);
            last = next;
        });
    }

    private static Workload Paths()
    {
        const int Size = 128, Tile = 32;
        var random = new Random(7);
        var tiles = new TileKind[Size * Size];
        for (var i = 0; i < tiles.Length; i++) tiles[i] = random.Next(5) == 0 ? TileKind.Wall : TileKind.Ground;
        var map = new TileMap(new MapFile { Width = Size, Height = Size, Floors = 1, TileSize = Tile, Tiles = tiles });
        var open = Enumerable.Range(0, tiles.Length).Where(i => tiles[i] == TileKind.Ground).Select(i => new MapPosition(map.Origin + new Vector2(i % Size + 0.5f, i / Size + 0.5f) * Tile, 0)).ToArray();
        var paths = new PathService(map);
        return new Workload(() =>
        {
            var pick = new Random(3);
            for (var i = 0; i < 100; i++)
            {
                var request = paths.Request(open[pick.Next(open.Length)], open[pick.Next(open.Length)], 12);
                while (request.Status == PathStatus.Pending) paths.Tick();
            }
        });
    }
}
