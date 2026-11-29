using System.Numerics;
using Rose;
using Rose.Render;
using Rose.Sim;
using Sandbox.Sim;

[assembly: RoseGame(typeof(Sandbox.SandboxGame))]

namespace Sandbox;

/// <summary>
/// Milestone 2 test scene. The rules run in <see cref="SandboxSimulation"/> on a server world; this
/// client never touches that world. Each 20 Hz tick the server's state is captured, delta-encoded
/// and decoded into a separate client world over an in-process link, and the client draws only
/// what it received, interpolating between the last two snapshots. Same picture as milestone 1,
/// now produced the way the MMO client will produce it.
/// </summary>
public sealed class SandboxGame : IGame
{
    /// <summary>Settings the static build reads from the command line.</summary>
    public static double Loss { get; set; }
    public static int DelayTicks { get; set; }

    private Handle<Rose.Gpu.Texture> _rosebud;
    private Handle<Rose.Gpu.Texture> _floor;

    private SandboxSimulation _server = null!;
    private readonly World _client = new();
    private LoopbackLink _link = null!;
    private double _nextReport = 5;

    public void Init(GameContext context)
    {
        _rosebud = context.Assets.LoadTexture(Assets.Sprites.Rosebud);
        _floor = context.Assets.LoadTexture(Assets.Sprites.Floor);
        var schema = SandboxSimulation.CreateSchema();
        _server = new SandboxSimulation();
        _server.Init();
        _link = new LoopbackLink(schema, _client, Loss, DelayTicks);
        Log.Info($"Sandbox: {_server.World.NetEntityCount} replicated entities, schema {schema.Fingerprint:x8}, tick {context.Options.TickRate} Hz");
    }

    public void FixedUpdate(in Time time)
    {
        _server.Tick(time);
        _link.Pump(_server.World, (uint)time.Tick);
    }

    public void Update(in Time time)
    {
        if (time.Total < _nextReport) return;
        _nextReport += 5;
        Log.Info($"net: {_link.Sent} snapshots, {_link.Dropped} dropped, {_link.Bytes / Math.Max(1, _link.Sent)} B avg, last {_link.Server.LastPayloadBytes} B, client sees {_client.NetEntityCount}");
    }

    public void Render(in Time time, Renderer renderer)
    {
        var (w, h) = renderer.Viewport;
        if (w == 0) (w, h) = (1280, 720);

        // Floor: 32 px tiles covering the view, on the back layer. Purely cosmetic, client side.
        const float tile = 32f;
        var halfW = w / 2f + tile;
        var halfH = h / 2f + tile;
        for (var y = -halfH; y < halfH; y += tile)
            for (var x = -halfW; x < halfW; x += tile)
                renderer.Sprites.Draw(_floor, new Vector2(MathF.Floor(x / tile) * tile, MathF.Floor(y / tile) * tile), new Vector2(tile), layer: -1);

        // Replicated entities, drawn one tick in the past: between the previous and latest snapshots.
        var latest = _link.Client.Latest;
        var previous = _link.Client.Previous;
        var blend = previous is not null && latest is not null && previous.Tick + 1 == latest.Tick;
        foreach (var item in _client.Query<Transform2D, Sprite>())
        {
            var t = item.Item1;
            if (blend && _client.GetNetId(item.Entity) is { IsValid: true } id && previous!.TryGet(id, out Transform2D before))
            {
                t.Position = Vector2.Lerp(before.Position, t.Position, time.Alpha);
                t.Depth = float.Lerp(before.Depth, t.Depth, time.Alpha);
                t.Rotation = LerpAngle(before.Rotation, t.Rotation, time.Alpha);
            }
            var s = item.Item2;
            var texture = s.Kind == SpriteKind.Floor ? _floor : _rosebud;
            renderer.Sprites.Draw(texture, new Vector3(t.Position, t.Depth), new Vector2(s.Size),
                color: SandboxSimulation.Unpack(s.Tint), rotation: t.Rotation, layer: s.Layer);
        }
    }

    private static float LerpAngle(float a, float b, float t)
    {
        var d = b - a;
        if (d > MathF.PI) d -= MathF.Tau;
        else if (d < -MathF.PI) d += MathF.Tau;
        return a + d * t;
    }

    public void Shutdown() { }
}
