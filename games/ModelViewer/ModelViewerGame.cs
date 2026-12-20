using System.Numerics;
using Rose;
using Rose.Animation;
using Rose.Formats;
using Rose.Geometry;
using Rose.Render;

[assembly: RoseGame(typeof(ModelViewer.ModelViewerGame))]

namespace ModelViewer;

/// <summary>
/// Shows every model in the content (glTF files dropped into Content/Models, or a folder given to
/// scripts/run-modelviewer.sh --extra) side by side, each playing its clips in turn with a short fade between.
/// Options: --crowd N   N copies of the first model marching behind, sharing a handful of poses;
///          --yaw DEG   hold the camera at one angle instead of circling;
///          --clip NAME play only this clip.
/// </summary>
public sealed class ModelViewerGame : IGame
{
    private const float Height = 1.8f, Spacing = 2.4f, ClipSeconds = 4f, Fade = 0.3f;

    private sealed record Shown(Handle<Model> Handle, ModelFile File, ModelPose Pose, float Scale, Vector3 Lift, string Name);

    private readonly List<Shown> _shown = new();
    private ModelPose[] _crowdPoses = [];
    private Handle<Mesh> _ground;
    private int _crowd;
    private float? _yaw;
    private string? _clip;
    private double _now;

    public void Init(GameContext context)
    {
        var args = context.Options.Arguments;
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "--crowd") _crowd = Math.Clamp(int.Parse(args[i + 1]), 0, 20000);
            if (args[i] == "--yaw") _yaw = float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture) * MathF.PI / 180f;
            if (args[i] == "--clip") _clip = args[i + 1];
        }
        var renderer = context.Renderer;
        foreach (var entry in context.Assets.Manifest.Entries.Where(e => e.Kind == AssetKind.Model).OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            var handle = renderer.Models.Load(context.Assets, entry.Id);
            var file = renderer.Models.Get(handle).File;
            // Every model stands the same height and on the ground, whatever units it was made in.
            var size = file.BoundsMax - file.BoundsMin;
            var scale = size.Y > 1e-4f ? Height / size.Y : 1f;
            var lift = new Vector3(-(file.BoundsMin.X + file.BoundsMax.X) * 0.5f, -file.BoundsMin.Y, -(file.BoundsMin.Z + file.BoundsMax.Z) * 0.5f) * scale;
            _shown.Add(new Shown(handle, file, new ModelPose(file), scale, lift, entry.Name));
            Log.Info($"{entry.Name}: {file.TriangleCount} triangles, {file.Bones.Count} bones, clips: {string.Join(", ", file.Clips.Select(c => $"{c.Name} {c.Duration:0.##}s"))}");
        }
        if (_shown.Count == 0) Log.Warn("No models in the content: put .glb or .gltf files in games/ModelViewer/Content/Models");
        if (_crowd > 0 && _shown.Count > 0)
            _crowdPoses = Enumerable.Range(0, 8).Select(_ => new ModelPose(_shown[0].File)).ToArray();

        var ground = new MeshBuilder();
        var half = 60f;
        ground.AddQuad(new(-half, 0, -half), new(-half, 0, half), new(half, 0, half), new(half, 0, -half),
            new(0.55f, 0.6f, 0.45f, 1), new(0.55f, 0.6f, 0.45f, 1), new(0.5f, 0.56f, 0.42f, 1), new(0.5f, 0.56f, 0.42f, 1));
        _ground = renderer.Meshes.Create(ground.Build(), "ground");
        renderer.ClearColor = new Vector4(0.62f, 0.72f, 0.82f, 1);
        renderer.Lighting.HazeColor = new Vector3(0.62f, 0.72f, 0.82f);
        renderer.Lighting.HazeStart = 25f;
        renderer.Lighting.HazeEnd = 90f;
    }

    public void FixedUpdate(in Time time) { }

    public void Update(in Time time) => _now = time.Total;

    /// <summary>Clips one after another, each faded in over the last.</summary>
    private void Animate(ModelPose pose, ModelFile file, float t)
    {
        pose.Reset();
        var only = _clip is null ? null : file.FindClip(_clip);
        if (only is not null) { pose.Sample(only, t); return; }
        if (file.Clips.Count == 0) return;
        var index = (int)(t / ClipSeconds);
        var within = t - index * ClipSeconds;
        var current = file.Clips[index % file.Clips.Count];
        var previous = file.Clips[(index + file.Clips.Count - 1) % file.Clips.Count];
        if (within < Fade && index > 0)
        {
            pose.Sample(previous, t);
            pose.Blend(current, within, within / Fade);
        }
        else pose.Sample(current, within);
    }

    public void Render(in Time time, Renderer renderer)
    {
        var t = (float)_now;
        var width = (_shown.Count - 1) * Spacing;
        for (var i = 0; i < _shown.Count; i++)
        {
            var s = _shown[i];
            Animate(s.Pose, s.File, t);
            var place = new Vector3(i * Spacing - width * 0.5f, 0, 0);
            renderer.Models.Draw(s.Handle, Matrix4x4.CreateScale(s.Scale) * Matrix4x4.CreateTranslation(place + s.Lift), s.Pose);
        }
        if (_crowdPoses.Length > 0)
        {
            var lead = _shown[0];
            var walk = lead.File.FindClip(_clip ?? "walk") ?? lead.File.FindClip("run") ?? lead.File.Clips.FirstOrDefault();
            for (var p = 0; p < _crowdPoses.Length; p++)
            {
                _crowdPoses[p].Reset();
                if (walk is not null) _crowdPoses[p].Sample(walk, t + p * walk.Duration / _crowdPoses.Length);
            }
            var side = (int)MathF.Ceiling(MathF.Sqrt(_crowd));
            for (var k = 0; k < _crowd; k++)
            {
                var (row, col) = (k / side, k % side);
                var place = new Vector3((col - side * 0.5f + 0.5f) * 1.1f, 0, -3f - row * 1.2f);
                var tint = new Vector4(0.85f + 0.15f * ((k * 7) % 3) / 2f, 0.9f, 0.85f + 0.15f * ((k * 5) % 2), 1);
                renderer.Models.Draw(lead.Handle, Matrix4x4.CreateScale(lead.Scale) * Matrix4x4.CreateTranslation(place + lead.Lift), _crowdPoses[(k * 5 + row) % _crowdPoses.Length], tint);
            }
        }
        renderer.Meshes.Draw(_ground, Matrix4x4.Identity);

        var cam = renderer.Camera;
        cam.Orthographic = false;
        cam.FieldOfViewY = 0.75f;
        cam.Near = 0.1f;
        cam.Far = 200f;
        var yaw = _yaw ?? MathF.PI + t * 0.25f;
        var depth = _crowd > 0 ? MathF.Ceiling(_crowd / MathF.Ceiling(MathF.Sqrt(_crowd))) * 1.2f : 0f;
        var distance = MathF.Max(5f, width * 0.85f + 3.5f) + depth * 0.9f;
        var pitch = _crowd > 0 ? 0.38f : 0.22f;
        cam.Rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0);
        var target = new Vector3(0, 0.9f, -depth * 0.4f);
        cam.Position = target - cam.Forward * distance;
    }

    public void Shutdown() { }
}
