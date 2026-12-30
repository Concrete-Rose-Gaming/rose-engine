using System.Numerics;
using Rose.Animation;
using Rose.Formats;

namespace Rose.Scenes;

/// <summary>Notices whether something moves, how fast, and whether it is in the air, whatever moves it.</summary>
internal sealed class Motion
{
    private Vector3? _last;
    private float _still = 1, _since, _air;
    private bool _fast;

    public bool Moving => _still < 0.1f;
    /// <summary>Along the ground, in units per second, evened out over a few ticks.</summary>
    public float Speed { get; private set; }
    /// <summary>For how long it has been in the air. A step down that takes a moment is not a fall.</summary>
    public float AirSeconds => MathF.Max(0, _air - Wait);
    public bool InTheAir => _air > Wait;
    private const float Wait = 0.08f;

    public void Update(SceneObject o, float seconds)
    {
        // Being taken along by a platform is not walking.
        var position = (o.WorldPosition - o.Ridden) with { Y = 0 };
        var gone = _last is { } last ? Vector3.Distance(last, position) : 0;
        // Positions change on fixed ticks, which not every drawn frame has: a short wait keeps it from flickering.
        _still = gone > 1e-4f ? 0 : _still + seconds;
        _since += seconds;
        if (gone > 1e-4f)
        {
            Speed = float.Lerp(Speed, gone / _since, 1 - MathF.Exp(-20 * _since));
            _since = 0;
        }
        else if (!Moving) (Speed, _since) = (0, 0);
        _last = position;
        // Jumping counts at once.
        _air = !o.InTheAir ? 0 : _air == 0 && o.Rising ? Wait + 0.001f : _air + seconds;
    }

    /// <summary>The clip that goes with how it moves. An empty name leaves it to the one before.</summary>
    public string Choose(string still, string moving, string fast, float fastSpeed, string air)
    {
        if (InTheAir && air.Length > 0) return air;
        if (!Moving) return still;
        // At just about that speed it does not go back and forth.
        _fast = Speed >= fastSpeed * (_fast ? 0.9f : 1);
        return _fast && fast.Length > 0 ? fast : moving.Length > 0 ? moving : still;
    }
}

/// <summary>A clip that a script plays over the others, once.</summary>
internal struct Once
{
    public string Clip;
    public double Start;
    /// <summary>When it begins to go: just before its end, or never, or when it was stopped.</summary>
    public double End;
    public float Fade;

    public Once(string clip, double now, double length, float fade, bool stay)
    {
        (Clip, Start) = (clip, now);
        Fade = (float)Math.Min(MathF.Max(0, fade), length / 2);
        End = stay ? double.PositiveInfinity : now + length - Fade;
    }

    public readonly bool Over(double now) => now >= End + Fade;

    /// <summary>How much of it there is: it comes and goes gently.</summary>
    public readonly float Weight(double now) =>
        Fade <= 0 ? (now >= End ? 0 : 1) : ClipMixer.Gently((float)Math.Clamp(Math.Min((now - Start) / Fade, 1 - (now - End) / Fade), 0, 1));
}

/// <summary>Goes over from one clip of a model into the next, and puts clips that are played once over them.</summary>
internal sealed class ClipMixer(ModelFile file)
{
    /// <param name="Start">When it was at its beginning.</param>
    /// <param name="From">When it began to take the place of the one before.</param>
    private readonly record struct Layer(string Name, ModelClip? Clip, double Start, double From, bool Loop);

    private readonly List<Layer> _layers = new();
    private readonly List<(Once Once, ModelClip Clip, bool[]? Only)> _once = new();
    private readonly ModelPose _pose = new(file), _other = new(file);
    private (double Now, string Name, int Played) _made = (double.NaN, "", 0);
    private int _played;

    public ModelFile File => file;

    public static float Gently(float t) => t * t * (3 - 2 * t);

    /// <summary>The clip that was played last, while it goes on.</summary>
    public string? Playing(double now) => _once.Count > 0 && _once[^1].Once is var last && now < last.End ? last.Clip : null;

    public void Play(ModelClip clip, double now, float fade, bool stay, bool[]? only)
    {
        _once.Add((new Once(clip.Name, now, clip.Duration, fade, stay), clip, only));
        _played++;
    }

    public void Stop(double now)
    {
        for (var i = 0; i < _once.Count; i++)
            if (now < _once[i].Once.End) _once[i] = _once[i] with { Once = _once[i].Once with { End = now } };
        _played++;
    }

    /// <summary>The node with a name and all that hangs on it, or null when there is none.</summary>
    public bool[]? Under(string node)
    {
        var under = new bool[file.Nodes.Count];
        var found = false;
        for (var i = 0; i < under.Length; i++)
        {
            if (!found && file.Nodes[i].Name == node) found = under[i] = true;
            else under[i] = file.Nodes[i].Parent is >= 0 and var parent && under[parent];
        }
        return found ? under : null;
    }

    /// <param name="name">The clip that it should be in.</param>
    /// <param name="fade">Seconds to go over into it.</param>
    /// <param name="loop">Otherwise it stays at its end.</param>
    /// <param name="steps">It is a kind of walking: from one of those into another the feet stay where they are in their step.</param>
    public ModelPose Pose(double now, string name, float fade, bool loop = true, bool steps = false)
    {
        if (_made == (now, name, _played)) return _pose;
        _made = (now, name, _played);

        if (_layers.Count == 0 || now < _layers[^1].From) // the first, or the scene has begun again
        {
            _layers.Clear();
            _layers.Add(new(name, file.FindClip(name), 0, double.NegativeInfinity, loop));
        }
        else if (_layers[^1] is var last && last.Name != name)
        {
            var clip = file.FindClip(name);
            var start = now;
            if (steps && _steps && last.Clip is { Duration: > 0 } before && clip is not null)
                start = now - ModelPose.ClipTime(before, (float)(now - last.Start), true) / before.Duration * clip.Duration;
            // Before a game runs its time stands still, and there it changes at once.
            _layers.Add(new(name, clip, start, now <= 0 || !(fade > 0) ? double.NegativeInfinity : now, loop));
        }
        _steps = steps;

        // What is under a layer that is there all the way is not seen any more.
        for (var i = _layers.Count - 1; i > 0; i--)
            if (Weight(_layers[i]) >= 1) { _layers.RemoveRange(0, i); break; }
        _once.RemoveAll(o => o.Once.Over(now));

        Put(_pose, _layers[0].Clip, _layers[0].Start, _layers[0].Loop);
        for (var i = 1; i < _layers.Count; i++)
        {
            Put(_other, _layers[i].Clip, _layers[i].Start, _layers[i].Loop);
            _pose.Blend(_other, Weight(_layers[i]));
        }
        foreach (var (once, clip, only) in _once)
        {
            Put(_other, clip, once.Start, loop: false);
            _pose.Blend(_other, once.Weight(now), only);
        }
        return _pose;

        float Weight(in Layer layer) => double.IsNegativeInfinity(layer.From) ? 1 : Gently((float)Math.Clamp((now - layer.From) / Math.Max(fade, 1e-6), 0, 1));

        void Put(ModelPose pose, ModelClip? clip, double start, bool loop)
        {
            pose.Reset();
            if (clip is not null) pose.Sample(clip, (float)(now - start), loop);
        }
    }

    private bool _steps;
}
