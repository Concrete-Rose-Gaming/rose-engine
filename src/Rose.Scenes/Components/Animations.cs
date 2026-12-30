using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>How something gets from one key to the next.</summary>
public enum Ease
{
    /// <summary>Starts and arrives gently.</summary>
    Smooth,
    /// <summary>The same speed all the way.</summary>
    Even,
    /// <summary>Slow at first: something that falls.</summary>
    SpeedUp,
    /// <summary>Slow at the end: something thrown up.</summary>
    SlowDown,
    /// <summary>Stays as it is, and is at once the next at its time.</summary>
    Jump,
}

/// <summary>What something is at one moment of a clip.</summary>
[DataStruct]
public partial struct AnimationKey
{
    /// <summary>Seconds from the start of the clip.</summary>
    public float At;
    /// <summary>As many of the numbers as what is animated has. On and off are 1 and 0.</summary>
    public Vector4 Value;
    /// <summary>For a picture, a model or another asset, in place of <see cref="Value"/>.</summary>
    public AssetId Asset;
    /// <summary>The way from this key to the next.</summary>
    public Ease Ease;
}

/// <summary>One thing that changes during a clip, and its keys.</summary>
[DataStruct]
public partial struct AnimationTrack
{
    /// <summary>The name of an object that hangs on the one with the <see cref="Animations"/>. Empty is that object itself.</summary>
    public string Object;
    /// <summary>
    /// <c>Position</c>, <c>Rotation</c> or <c>Scale</c>, which come on top of the object's own; <c>Active</c>; or a field of a
    /// component, such as <c>Sprite.Color</c>.
    /// </summary>
    public string What;
    /// <summary>In the order of their time.</summary>
    public List<AnimationKey> Keys;

    /// <summary>What it is at a moment. Before the first key it is as at that, and after the last as at the last.</summary>
    /// <param name="steps">Of something with nothing in between, such as a picture.</param>
    /// <param name="seconds">The moment in the clip.</param>
    public readonly (Vector4 Value, AssetId Asset) At(float seconds, bool steps = false)
    {
        if (Keys is not { Count: > 0 }) return default;
        var next = 0;
        while (next < Keys.Count && Keys[next].At <= seconds) next++;
        var a = Keys[Math.Max(0, next - 1)];
        if (next == 0 || next == Keys.Count || steps || a.Ease == Ease.Jump) return (a.Value, a.Asset);
        var b = Keys[next];
        var t = (seconds - a.At) / (b.At - a.At);
        t = a.Ease switch { Ease.Smooth => t * t * (3 - 2 * t), Ease.SpeedUp => t * t, Ease.SlowDown => t * (2 - t), _ => t };
        return (Vector4.Lerp(a.Value, b.Value, t), a.Asset);
    }
}

/// <summary>A short piece of movement: a door that opens, a coin that bobs.</summary>
[DataStruct]
public partial struct AnimationClip
{
    /// <summary>What it is called. Scripts play it by this name.</summary>
    public string Name;
    /// <summary>In seconds.</summary>
    public float Length;
    /// <summary>Starts again when it is over.</summary>
    public bool Loop;
    /// <summary>What it moves, each with its keys.</summary>
    public List<AnimationTrack> Tracks;

    /// <summary>Put an object, and what hangs on it, as the clip has it at a moment.</summary>
    /// <param name="replaced">Told what a component's field was before. The place of an object needs no such thing: that is kept apart from its own.</param>
    /// <param name="fields">Also the fields of components and what is active; otherwise only places.</param>
    internal readonly void Apply(SceneObject root, float seconds, List<(Behaviour On, string Field, Vector4 Value, AssetId Asset)>? replaced = null, bool fields = true, List<Vector4?>? from = null, float part = 1)
    {
        var index = -1;
        if (Tracks is null) return;
        foreach (ref readonly var track in CollectionsMarshal.AsSpan(Tracks))
        {
            index++;
            if (track.Keys is not { Count: > 0 } || Target(root, track.Object) is not { } o) continue;
            var value = track.At(seconds).Value;
            if (part < 1 && from?[index] is { } was0) value = Vector4.Lerp(was0, value, part);
            switch (track.What)
            {
                case "Position": o.Moved = value.AsVector3(); break;
                case "Rotation": o.Turned = value.AsVector3(); break;
                case "Scale": o.Grown = value.AsVector3(); break;
                case "Active":
                    // The object itself has to stay on, or nothing would ever move it again. The editor does not hide things that are being worked on.
                    if (fields && o != root && replaced is null) o.Active = track.At(seconds, steps: true).Value.X >= 0.5f;
                    break;
                default:
                    if (!fields || Field(o, track.What) is not var (on, field)) break;
                    var was = FieldReach.Get(on, field);
                    var steps = was.Kind is FieldKind.Asset or FieldKind.Switch;
                    var (to, asset) = track.At(seconds, steps);
                    if (!steps) to = value;
                    replaced?.Add((on, field, was.Value, was.Asset));
                    FieldReach.Set(on, field, to, asset);
                    break;
            }
        }
    }

    /// <summary>What each track's thing is now, to go on from there. Null where nothing is in between, such as for a picture.</summary>
    internal readonly List<Vector4?> Now(SceneObject root)
    {
        var all = new List<Vector4?>();
        foreach (var track in Tracks ?? [])
        {
            var o = Target(root, track.Object);
            all.Add(o is null ? null : track.What switch
            {
                "Position" => new Vector4(o.Moved, 0),
                "Rotation" => new Vector4(o.Turned, 0),
                "Scale" => new Vector4(o.Grown, 0),
                "Active" => null,
                _ => Field(o, track.What) is var (on, field) && FieldReach.Get(on, field) is { Kind: not (FieldKind.Asset or FieldKind.Switch) } was ? was.Value : null,
            });
        }
        return all;
    }

    /// <summary>The object a track is about: the first with the name that hangs on <paramref name="root"/>.</summary>
    internal static SceneObject? Target(SceneObject root, string? name)
    {
        if (string.IsNullOrEmpty(name)) return root;
        var under = false;
        var depth = 0;
        foreach (var (o, d) in root.Scene.Tree)
        {
            if (o == root) (under, depth) = (true, d);
            else if (under && d <= depth) break;
            else if (under && o.Name == name && !o.Destroyed) return o;
        }
        return null;
    }

    /// <summary>"Sprite.Color" as the sprite of an object and the name of its field.</summary>
    internal static (Behaviour On, string Field)? Field(SceneObject o, string? what)
    {
        if (what is null || what.IndexOf('.') is not (> 0 and var dot)) return null;
        foreach (var b in o.Behaviours)
            if (what.AsSpan(0, dot).SequenceEqual(FieldReach.NameOf(b))) return (b, what[(dot + 1)..]);
        // Its class may have been renamed since.
        if (DataTypes.TryFind(what[..dot], out var type, out _))
            foreach (var b in o.Behaviours)
                if (b.GetType() == type) return (b, what[(dot + 1)..]);
        return null;
    }
}

/// <summary>
/// Moves, turns, grows and colours its object and what hangs on it, over time. The clips are made in the editor's Animation
/// panel; a script starts one with <c>Object.Get&lt;Animations&gt;()!.Play("open")</c>. Movement comes on top of the object's own
/// place, so every copy of a coin bobs where it stands, and a script can still walk an object that is animated.
/// </summary>
public sealed partial class Animations : Behaviour
{
    /// <summary>The clip that plays by itself when the scene starts. Empty: none, until a script plays one.</summary>
    [DataTip("The clip that plays by itself when the scene starts. Empty: none, until a script plays one.")]
    public string StartWith = "";
    /// <summary>Goes on while a menu makes the game stand still: for animations of the menu itself.</summary>
    [DataTip("Goes on while a menu makes the game stand still: for animations of the menu itself.")]
    public bool WhilePaused;
    /// <summary>The animations of this object.</summary>
    public List<AnimationClip> Clips = new();

    private string? _playing;
    private float _time, _fade, _since;
    [DataIgnore] private List<Vector4?>? _from;

    /// <summary>The clip that is playing, or null when none is, or it is over.</summary>
    public string? Playing => _playing;
    /// <summary>How far the clip is, in seconds.</summary>
    public float Time => _time;

    public override bool RunsWhilePaused => WhilePaused;

    /// <summary>
    /// Play a clip from its start, instead of the one that is playing. What the new one does not move stays as the last one
    /// left it: a door that has opened stays open.
    /// </summary>
    /// <param name="fade">Seconds to go over into it from how things are now, without a jump.</param>
    /// <param name="clip">The name of the clip. One that is not there writes a warning, and nothing changes.</param>
    public void Play(string clip, float fade = 0)
    {
        if (Find(clip) < 0)
        {
            Log.Warn($"{Object.Name} has no animation called '{clip}'");
            return;
        }
        (_playing, _time, _fade, _since) = (clip, 0, fade, 0);
        _from = fade > 0 ? Clips[Find(clip)].Now(Object) : null;
        Mix(Clips[Find(clip)]);
    }

    private void Mix(in AnimationClip clip) =>
        clip.Apply(Object, _time, from: _from, part: _from is null || _since >= _fade ? 1 : ClipMixer.Gently(_since / _fade));

    /// <summary>Stop where it is.</summary>
    public void Stop() => _playing = null;

    private int Find(string clip) => Clips.FindIndex(c => c.Name == clip);

    /// <summary>What is Online itself is moved by the server; what hangs on it moves with each player.</summary>
    public override RunsOn RunsOn => Object?.Get<Online>() is not null ? RunsOn.Server : RunsOn.Players;

    public override void Start()
    {
        if (StartWith.Length > 0 && _playing is null) Play(StartWith);
    }

    public override void Update(float seconds)
    {
        if (_playing is null) return;
        if (Find(_playing) is not (>= 0 and var index)) { _playing = null; return; }
        var clip = Clips[index];
        _time += seconds;
        _since += seconds;
        if (_time >= clip.Length)
        {
            if (clip.Loop && clip.Length > 0) _time %= clip.Length;
            else (_playing, _time, _since) = (null, clip.Length, float.MaxValue);
        }
        Mix(clip);
    }
}

internal enum FieldKind { None, Number, Whole, Switch, Two, Three, Four, Asset }

/// <summary>Reads or changes one field of a component by its name, through the same code that saves it.</summary>
internal sealed class FieldReach : IDataVisitor
{
    private string _wanted = "";
    private bool _set;
    private FieldKind _kind;
    private Vector4 _value;
    private AssetId _asset;
    private List<(string, FieldKind)>? _all;
    [ThreadStatic] private static FieldReach? _shared;

    public static ReadOnlySpan<char> NameOf(Behaviour b)
    {
        var name = b.DataTypeName;
        return name.AsSpan(name.LastIndexOf('.') + 1);
    }

    public static (FieldKind Kind, Vector4 Value, AssetId Asset) Get(Behaviour b, string field)
    {
        var reach = Reach(b, field, set: false, default, default);
        return (reach._kind, reach._value, reach._asset);
    }

    public static void Set(Behaviour b, string field, Vector4 value, AssetId asset) => Reach(b, field, set: true, value, asset);

    /// <summary>Every field that can be animated.</summary>
    public static List<(string Name, FieldKind Kind)> All(Behaviour b)
    {
        var reach = new FieldReach { _all = new() };
        b.VisitData(reach);
        return reach._all;
    }

    private static FieldReach Reach(Behaviour b, string field, bool set, Vector4 value, AssetId asset)
    {
        var reach = _shared ??= new FieldReach();
        (reach._wanted, reach._set, reach._kind, reach._value, reach._asset) = (field, set, FieldKind.None, value, asset);
        b.VisitData(reach);
        return reach;
    }

    public void Was(string label, string before)
    {
        if (before == _wanted) _wanted = label;
    }

    /// <summary>Whether this field is the one.</summary>
    private bool Is(string label, FieldKind kind)
    {
        _all?.Add((label, kind));
        if (_all is not null || label != _wanted) return false;
        _kind = kind;
        return true;
    }

    public void Field(string label, ref float value)
    {
        if (!Is(label, FieldKind.Number)) return;
        if (_set) value = _value.X;
        else _value.X = value;
    }

    public void Field(string label, ref int value)
    {
        // A bigger one would come back a little different from the editor's preview.
        if (value is > 1 << 24 or < -(1 << 24) || !Is(label, FieldKind.Whole)) return;
        if (_set) value = (int)MathF.Round(_value.X);
        else _value.X = value;
    }

    public void Field(string label, ref bool value)
    {
        if (!Is(label, FieldKind.Switch)) return;
        if (_set) value = _value.X >= 0.5f;
        else _value.X = value ? 1 : 0;
    }

    public void Field(string label, ref Vector2 value)
    {
        if (!Is(label, FieldKind.Two)) return;
        if (_set) value = _value.AsVector2();
        else _value = new Vector4(value, 0, 0);
    }

    public void Field(string label, ref Vector3 value)
    {
        if (!Is(label, FieldKind.Three)) return;
        if (_set) value = _value.AsVector3();
        else _value = new Vector4(value, 0);
    }

    public void Field(string label, ref Vector4 value)
    {
        if (!Is(label, FieldKind.Four)) return;
        if (_set) value = _value;
        else _value = value;
    }

    public void Field(string label, ref AssetId value)
    {
        if (!Is(label, FieldKind.Asset)) return;
        if (_set) value = _asset;
        else _asset = value;
    }

    // These are not animated.
    public void Field(string label, ref double value) { }
    public void Field(string label, ref long value) { }
    public void Field(string label, ref string value) { }
    public void Enum(string label, ref long value, DataEnum info) { }
    public void Reference<T>(string label, ref T? value) where T : DataAsset { }
    public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> { }
    public void List<T>(string label, ref List<T> list, ItemVisitor<T> item) { }
}
