using System.Numerics;
using Rose;
using Rose.Render;

[assembly: RoseGame(typeof(Sandbox.SandboxGame))]

namespace Sandbox;

/// <summary>
/// Milestone 1 test scene: a tiled floor, one hero creature bobbing at the centre and a ring of
/// smaller ones orbiting it. Exercises handles, the typed accessors, fixed-step simulation with
/// render interpolation, sorting by layer and z, and batching across two textures.
/// </summary>
public sealed class SandboxGame : IGame
{
    private const int Orbiters = 48;

    private Handle<Rose.Gpu.Texture> _rosebud;
    private Handle<Rose.Gpu.Texture> _floor;

    // Simulation state, advanced only in FixedUpdate. Previous values are kept for interpolation.
    private float _angle, _previousAngle;

    public void Init(GameContext context)
    {
        _rosebud = context.Assets.LoadTexture(Assets.Sprites.Rosebud);
        _floor = context.Assets.LoadTexture(Assets.Sprites.Floor);
    }

    public void FixedUpdate(in Time time)
    {
        _previousAngle = _angle;
        _angle += 0.6f * time.Fixed;
    }

    public void Update(in Time time) { }

    public void Render(in Time time, Renderer renderer)
    {
        var angle = float.Lerp(_previousAngle, _angle, time.Alpha);
        var (w, h) = renderer.Viewport;
        if (w == 0) (w, h) = (1280, 720);

        // Floor: 32 px tiles covering the view, on the back layer.
        const float tile = 32f;
        var halfW = w / 2f + tile;
        var halfH = h / 2f + tile;
        for (var y = -halfH; y < halfH; y += tile)
            for (var x = -halfW; x < halfW; x += tile)
                renderer.Sprites.Draw(_floor, new Vector2(MathF.Floor(x / tile) * tile, MathF.Floor(y / tile) * tile), new Vector2(tile), layer: -1);

        // Orbiters: half-size rosebuds; ones in the back half of the ring sit further away (larger z).
        for (var i = 0; i < Orbiters; i++)
        {
            var a = angle + i * MathF.Tau / Orbiters;
            var pos = new Vector3(MathF.Cos(a) * 260f, MathF.Sin(a) * 150f, MathF.Sin(a) * 10f);
            var tint = new Vector4(0.75f, 0.75f, 0.85f, 1f);
            renderer.Sprites.Draw(_rosebud, pos, new Vector2(64), color: tint, rotation: MathF.Sin(a * 3f) * 0.2f);
        }

        // Hero at the centre, bobbing.
        var bob = MathF.Sin(angle * 4f) * 8f;
        renderer.Sprites.Draw(_rosebud, new Vector3(0, bob, 0), new Vector2(128), layer: 1);
    }

    public void Shutdown() { }
}
