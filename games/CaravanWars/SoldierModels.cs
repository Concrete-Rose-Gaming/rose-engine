using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Animation;
using Rose.Assets;
using Rose.Formats;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// Realistic soldiers: MakeHuman bodies in each unit's kit (tools/soldiers builds them), animated with Mixamo's
/// rifle clips (or motion capture). A soldier's <see cref="Pose"/> picks the clips: walk, run, sprint and crouch play
/// in step with the distance moved, idle, aim and fire when standing, kneel when hiding, and one of several deaths,
/// falling the way the soldier was hit, when killed. Soldiers in the same clip at nearly the same moment share one
/// pose, so a company costs a few dozen poses, not hundreds.
/// </summary>
internal sealed class SoldierModels
{
    private static readonly string[] Bodies = ["man", "woman"];

    private sealed record Kit(Handle<Model>[] Bodies, int Gun);

    /// <summary>
    /// The skeleton and every clip for one body and rifle. Clips are numbered: the named ones first (in
    /// <see cref="ClipNames"/> order), then each death. Strides are metres a loop travels, 0 for clips that stay put.
    /// </summary>
    private sealed record Library(ModelFile File, ModelClip?[] Clips, float[] Strides, bool[] Loops, int[] FallForward, int[] FallBack);

    private readonly Kit?[] _kits;
    private readonly Library[,] _libraries;
    private readonly int _muzzle;
    private readonly ModelBatch _models;
    private readonly Dictionary<(int Library, int A, int TA, int B, int TB, int W), ModelPose> _poses = new();

    private static readonly string[] ClipNames = ["idle", "walk", "run", "crouch", "aim", "fire", "kneel", "kneel_fire", "sprint", "kneel_die"];
    private const int Idle = 0, Walk = 1, Run = 2, Crouch = 3, Aim = 4, Fire = 5, Kneel = 6, KneelFire = 7, Sprint = 8, KneelDie = 9;
    private static readonly string[] Guns = ["carbine", "ak", "hunting"];

    public bool Ready { get; }

    public SoldierModels(AssetStore assets, ModelBatch models)
    {
        _models = models;
        _kits = new Kit?[Enum.GetValues<UnitKind>().Length];
        _libraries = new Library[Bodies.Length, Guns.Length];
        try
        {
            for (var b = 0; b < Bodies.Length; b++)
            for (var g = 0; g < Guns.Length; g++)
                _libraries[b, g] = Open(assets.LoadModel(assets.Entry($"Game/Models/Soldiers/anims_{Bodies[b]}_{Guns[g]}").Id));
            foreach (var kind in Enum.GetValues<UnitKind>())
            {
                var name = $"Game/Models/Soldiers/soldier_{kind.ToString().ToLowerInvariant()}";
                if (!assets.Manifest.Entries.Any(e => e.Name == name + "_man")) continue;
                var handles = Bodies.Select(b => models.Load(assets, assets.Entry($"{name}_{b}").Id)).ToArray();
                var gun = Array.IndexOf(Guns, GunOf(kind));
                _kits[(int)kind] = new Kit(handles, gun);
            }
            _muzzle = _libraries[0, 0].File.FindNode("muzzle");
            Ready = _kits.Any(k => k is not null);
        }
        catch (KeyNotFoundException ex)
        {
            Log.Warn($"Soldier models are missing ({ex.Message}); drawing the simple figures instead. Run tools/soldiers/build.py.");
            Ready = false;
        }
    }

    /// <summary>
    /// Find the clips by name. A loop that travels is named with its stride ("walk@1.62"). Deaths are every clip
    /// whose name starts with "die"; which way each falls is read off the clip, from where the head ends up.
    /// </summary>
    private static Library Open(ModelFile file)
    {
        var clips = new List<ModelClip?>();
        var strides = new List<float>();
        foreach (var name in ClipNames)
        {
            var c = file.Clips.FirstOrDefault(x => x.Name == name || x.Name.StartsWith(name + "@", StringComparison.Ordinal));
            clips.Add(c);
            strides.Add(c is not null && c.Name.IndexOf('@') is var at and > 0 && float.TryParse(c.Name.AsSpan(at + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var stride) ? stride : 0);
        }
        var loops = Enumerable.Range(0, clips.Count).Select(i => i != KneelDie).ToList();
        var head = file.FindNode("head");
        var forward = new List<int>();
        var back = new List<int>();
        foreach (var c in file.Clips.Where(c => c.Name.StartsWith("die", StringComparison.Ordinal)))
        {
            var pose = new ModelPose(file);
            pose.Sample(c, 0, false);
            var start = head >= 0 ? pose.NodeMatrix(head).Translation.Z : 0;
            pose.Reset();
            pose.Sample(c, c.Duration, false);
            var end = head >= 0 ? pose.NodeMatrix(head).Translation.Z : 0;
            (end >= start ? forward : back).Add(clips.Count);
            clips.Add(c);
            strides.Add(0);
            loops.Add(false);
        }
        return new Library(file, clips.ToArray(), strides.ToArray(), loops.ToArray(), forward.ToArray(), back.ToArray());
    }
    private static string GunOf(UnitKind kind) => kind switch
    {
        UnitKind.BlockGuard or UnitKind.RedGuards or UnitKind.Faithful => "ak",
        UnitKind.Militia or UnitKind.Partisans or UnitKind.Mountaineers => "hunting",
        _ => "carbine",
    };

    public bool Has(UnitKind kind) => Ready && _kits[(int)kind] is not null;

    /// <summary>Called once a frame, before drawing: poses are reused across frames but sampled again each one.</summary>
    public void BeginFrame() => _sampled.Clear();

    private readonly HashSet<(int, int, int, int, int, int)> _sampled = new();

    /// <summary>
    /// Draw one soldier. <paramref name="woman"/> picks the body, <paramref name="lod"/> the detail (0 close,
    /// 2 far). Returns where the muzzle is, for the flash.
    /// </summary>
    public Vector3 Draw(UnitKind kind, bool woman, in Matrix4x4 world, in Pose p, Vector4 paint, Vector4 skin, int lod)
    {
        var kit = _kits[(int)kind] ?? throw new ArgumentException($"No model for {kind}", nameof(kind));
        var body = woman ? 1 : 0;
        var lib = body * Guns.Length + kit.Gun;
        var library = _libraries[body, kit.Gun];
        var clips = library.Clips;
        var (a, ta, b, tb, w) = Choose(p, library);
        // Quantise so that soldiers in nearly the same moment share a pose: 24 steps a loop, 15 a second of a death,
        // 4 blend weights.
        int Step(int clip, float t)
        {
            var c = clips[clip];
            if (c is null || c.Duration <= 0) return 0;
            var loop = library.Loops[clip];
            var steps = loop ? 24 : Math.Max(24, (int)(c.Duration * 15));
            var u = ModelPose.ClipTime(c, t, loop) / c.Duration;
            return Math.Clamp((int)(u * steps), 0, steps);
        }
        float Time(int clip, int step) => clips[clip] is { } c ? step / (library.Loops[clip] ? 24f : Math.Max(24, (int)(c.Duration * 15))) * c.Duration : 0;
        var key = (lib, a, Step(a, ta), b, b < 0 ? 0 : Step(b, tb), b < 0 ? 0 : (int)MathF.Round(w * 4));
        if (!_poses.TryGetValue(key, out var pose)) _poses[key] = pose = new ModelPose(library.File);
        if (_sampled.Add(key))
        {
            pose.Reset();
            if (clips[a] is { } first) pose.Sample(first, Time(a, key.Item3), library.Loops[a]);
            if (b >= 0 && clips[b] is { } second && key.Item6 > 0) pose.Blend(second, Time(b, key.Item5), key.Item6 / 4f, library.Loops[b]);
        }
        _models.Draw(kit.Bodies[body], world, pose, skin: skin, paint: paint, lod: lod);
        return Vector3.Transform(_muzzle >= 0 ? pose.NodeMatrix(_muzzle).Translation : new Vector3(0, 1.35f, 0.6f), world);
    }

    /// <summary>Which clip (and which second one, faded in by w) a pose shows, and at what time in each.</summary>
    private static (int A, float TA, int B, float TB, float W) Choose(in Pose p, Library l)
    {
        var clips = l.Clips;
        var phase = p.Phase;
        var walked = p.Walked;
        bool Has(int clip) => clips[clip] is not null;
        // Loops that travel follow the ground covered, so the feet stay put; the others go round with the phase.
        float Cycle(int clip) => l.Strides[clip] > 0
            ? walked / l.Strides[clip] % 1f * clips[clip]!.Duration
            : phase / MathF.Tau * (clips[clip]?.Duration ?? 1);
        if (p.Fall > 0)
        {
            // Seconds since the fall: deaths play at their own pace. Which one, by the soldier (the phase they died in).
            var seconds = p.Breath;
            if (p.Crouch > 0.5f && Has(KneelDie)) return (KneelDie, seconds, -1, 0, 0);
            var ways = p.Forward ? (l.FallForward.Length > 0 ? l.FallForward : l.FallBack) : (l.FallBack.Length > 0 ? l.FallBack : l.FallForward);
            if (ways.Length == 0) return (Idle, 0, -1, 0, 0);
            return (ways[(int)(phase * 997f) % ways.Length], seconds, -1, 0, 0);
        }
        var moving = p.Stride > 0.15f;
        if (moving)
        {
            if (p.Crouch > 0.5f) return (Crouch, Cycle(Crouch), -1, 0, 0);
            if (p.Low > 0.5f && Has(Sprint)) return (Sprint, Cycle(Sprint), -1, 0, 0);
            if (p.Run > 0.02f && p.Run < 0.98f) return (Walk, Cycle(Walk), Run, Cycle(Run), p.Run);
            var gait = p.Run >= 0.98f || p.Low > 0.5f ? Run : Walk;
            return (gait, Cycle(gait), -1, 0, 0);
        }
        var shooting = p.Kick > 0.05f;
        if (p.Crouch > 0.5f) return (shooting ? KneelFire : Kneel, shooting ? (1 - p.Kick) * 0.25f : p.Breath, -1, 0, 0);
        if (p.Aim > 0.95f) return (shooting ? Fire : Aim, shooting ? (1 - p.Kick) * 0.25f : p.Breath, -1, 0, 0);
        if (p.Aim > 0.05f) return (Idle, p.Breath, Aim, p.Breath, p.Aim);
        return (Idle, p.Breath, -1, 0, 0);
    }
}
