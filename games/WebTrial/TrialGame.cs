using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Rose;
using Rose.Animation;
using Rose.Assets;
using Rose.Formats;
using Rose.Geometry;
using Rose.Render;

namespace WebTrial;

/// <summary>One animated 3D model on a ground, with its shadow, and a sprite that hops across the screen. Arrow keys move the sprite too.
/// --crowd N adds N more models, --sprites N more sprites.</summary>
public sealed class TrialGame : IGame
{
    private Handle<Model> _model;
    private ModelFile _file = null!;
    private ModelPose _pose = null!;
    private Handle<Mesh> _ground;
    private SpriteSheet _sprite = null!;
    private GameContext _context = null!;
    private float _shift;
    private int _crowd, _sprites;
    private double _busy;
    private int _frames;
    private long _began;

    public void Init(GameContext context)
    {
        _context = context;
        var args = context.Options.Arguments;
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "--crowd") _crowd = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "--sprites") _sprites = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
        }
        var renderer = context.Renderer;
        _model = renderer.Models.Load(context.Assets, context.Assets.Entry("Game/Models/character").Id);
        _file = renderer.Models.Get(_model).File;
        _pose = new ModelPose(_file);
        _sprite = context.Assets.LoadSprite(context.Assets.Entry("Sprites/rosebud").Id);
        var ground = new MeshBuilder();
        var green = new Vector4(0.5f, 0.6f, 0.42f, 1);
        ground.AddQuad(new(-60, 0, -60), new(-60, 0, 60), new(60, 0, 60), new(60, 0, -60), green, green, green, green);
        _ground = renderer.Meshes.Create(ground.Build(), "ground");
        renderer.ClearColor = new Vector4(0.62f, 0.72f, 0.82f, 1);
        renderer.Lighting.HazeColor = new Vector3(0.62f, 0.72f, 0.82f);
        renderer.Lighting.HazeStart = 25;
        renderer.Lighting.HazeEnd = 90;
        renderer.Lighting.Style = args.Contains("--toon") ? LightingStyle.Toon : LightingStyle.Realistic;
        renderer.Lighting.ShadowDistance = 30;
    }

    public void FixedUpdate(in Time time) { }

    public void Update(in Time time)
    {
        _began = Stopwatch.GetTimestamp();
        var input = _context.Input;
        if (input.IsDown(Key.Left)) _shift -= 5;
        if (input.IsDown(Key.Right)) _shift += 5;
    }

    public void Render(in Time time, Renderer renderer)
    {
        if (_ended != 0) { _busy += renderer.TimeLastFrame.Total - renderer.TimeLastFrame.Waiting; }
        var t = (float)time.Total;
        _pose.Reset();
        if ((_file.FindClip("walk") ?? _file.Clips.FirstOrDefault()) is { } clip) _pose.Sample(clip, t);
        var scale = Matrix4x4.CreateScale(1.8f / (_file.BoundsMax.Y - _file.BoundsMin.Y));
        renderer.Models.Draw(_model, scale, _pose);
        var side = (int)MathF.Ceiling(MathF.Sqrt(_crowd));
        for (var i = 0; i < _crowd; i++)
            renderer.Models.Draw(_model, scale * Matrix4x4.CreateTranslation((i % side - side / 2f) * 1.2f, 0, -3 - i / side * 1.2f), _pose);
        renderer.Meshes.Draw(_ground, Matrix4x4.Identity);
        var camera = renderer.Camera;
        (camera.Orthographic, camera.FieldOfViewY, camera.Near, camera.Far) = (false, 0.75f, 0.1f, 200);
        camera.Rotation = Quaternion.CreateFromYawPitchRoll(MathF.PI + t * 0.4f, 0.25f, 0);
        camera.Position = new Vector3(0, 0.9f, 0) - camera.Forward * 5;

        var (width, height) = renderer.ViewSize;
        var frame = (int)(t * 8) % _sprite.Frames.Count;
        var x = width / 2f + MathF.Sin(t) * width * 0.35f + _shift;
        renderer.Ui.Draw(_sprite, frame, new Vector3(x, 60 + MathF.Abs(MathF.Sin(t * 5)) * 60, 0), 160 / _sprite.CanvasSize.Y);
        for (var i = 0; i < _sprites; i++)
            renderer.Ui.Draw(_sprite, (frame + i) % _sprite.Frames.Count, new Vector3((i * 37 + t * 60) % width, i * 53 % height, 0), 32 / _sprite.CanvasSize.Y, layer: -1);
        renderer.Text.Draw(renderer.Ui, "Rose Engine in a browser", new Vector2(24, height - 24), new TextStyle(36), new Vector2(0, 1));
        _busy += Stopwatch.GetElapsedTime(_began).TotalSeconds;
        _frames++;
        _ended = 1;
    }

    private int _ended;

    public string Took()
    {
        var took = string.Create(CultureInfo.InvariantCulture, $"{_busy * 1000 / Math.Max(1, _frames):0.00} {_frames}");
        (_busy, _frames) = (0, 0);
        return took;
    }

    public void Shutdown() { }
}
