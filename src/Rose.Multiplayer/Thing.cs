using System.Numerics;
using Rose.Data;
using Rose.Scenes;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>An Online object, on the server or with a player: its entity, and what of its components is sent.</summary>
internal sealed class Thing
{
    /// <summary>Of each component, what it said when it was new. Only what differs from that is sent.</summary>
    private readonly byte[]?[] _asMade;
    private readonly bool[] _changed;

    public Thing(SceneObject o)
    {
        Object = o;
        Parts = PartsOf(o).ToArray();
        _asMade = Array.ConvertAll(Parts, b => Shares(b) ? Bytes(w => Write(b, w)) : null);
        _changed = new bool[Parts.Length];
    }

    public SceneObject Object { get; }
    /// <summary>The components on it and on what hangs on it, except on what is Online itself. Both ends have the same, in the same order.</summary>
    public Behaviour[] Parts { get; }
    public Entity Entity { get; set; }
    public byte[]? Shared { get; set; }
    public byte[]? Mine { get; set; }

    /// <summary>With the player whose it is, some of it runs ahead of the server.</summary>
    public bool RunsAhead => Parts.Any(RunsWithOwner);

    private static bool RunsWithOwner(Behaviour b) => b.RunsOn == RunsOn.ServerAndOwner;

    private static IEnumerable<Behaviour> PartsOf(SceneObject o) => o.Behaviours.Concat(o.Children.Where(c => c.Get<Online>() is null).SelectMany(PartsOf));

    /// <summary>The Online object that a component belongs to.</summary>
    public static SceneObject? HolderOf(Behaviour b)
    {
        for (var o = b.Object; o is not null; o = o.Parent)
            if (o.Get<Online>() is not null) return o;
        return null;
    }

    private static bool Shares(Behaviour b) => IsBuiltIn(b) || Bytes(w => b.VisitShared(new ValueWriter(w))).Length > 0;

    /// <summary>Of the engine's own components all fields are shared: a script on the server that changes a text or a colour needs do no more.</summary>
    private static bool IsBuiltIn(Behaviour b) => b.GetType().Assembly == typeof(Behaviour).Assembly && !RunsWithOwner(b)
        && b is not (Online or Body or TextBox or MissingBehaviour);

    private static void Write(Behaviour b, BitWriter w)
    {
        var values = new ValueWriter(w);
        if (IsBuiltIn(b)) b.VisitData(values);
        b.VisitShared(values);
    }

    private static byte[] Bytes(Action<BitWriter> write)
    {
        var w = new BitWriter();
        write(w);
        return w.ToArray();
    }

    /// <summary>On the server: what everybody gets to know of its components.</summary>
    public byte[] WriteShared() => Bytes(w =>
    {
        for (var i = 0; i < Parts.Length; i++)
        {
            if (_asMade[i] is not { } was) continue;
            var changed = !Bytes(w => Write(Parts[i], w)).AsSpan().SequenceEqual(was);
            w.WriteBool(changed);
            if (changed) Write(Parts[i], w);
        }
    });

    public void ReadShared(byte[] bytes, DataStore data)
    {
        var from = new ValueReader(bytes, data);
        for (var i = 0; i < Parts.Length; i++)
        {
            if (_asMade[i] is not { } was) continue;
            var changed = from.Bool();
            if (changed) Read(Parts[i], from);
            else if (_changed[i]) Read(Parts[i], new ValueReader(was, data));
            _changed[i] = changed;
        }

        static void Read(Behaviour b, ValueReader from)
        {
            if (IsBuiltIn(b)) b.VisitData(from);
            b.VisitShared(from);
        }
    }

    /// <summary>All that decides what its owner's controls do to it next: written on both sides after the same tick, it is the same.</summary>
    public byte[] WriteMine() => Bytes(w =>
    {
        var o = Object;
        foreach (var v in (ReadOnlySpan<Vector3>)[o.Position, o.Rotation, o.Scale, o.Carried, o.Ridden]) ValueWriter.Write(w, v);
        w.WriteBool(o.Standing);
        w.WriteBool(o.InTheAir);
        w.WriteBool(o.Rising);
        w.WriteBool(o.StandsOn is not null);
        if (o.StandsOn is { } on)
        {
            w.WriteVarInt(on.Object.Id);
            w.WriteBool(Collisions.Stamp(on.Object) == on.Stamp);
            ValueWriter.Write(w, on.There);
            w.WriteFloat(on.Facing);
            ValueWriter.Write(w, on.Place);
        }
        var values = new ValueWriter(w);
        foreach (var b in Parts.Where(RunsWithOwner))
        {
            b.VisitData(values);
            b.VisitState(values);
        }
    });

    public void ReadMine(byte[] bytes, DataStore data)
    {
        var o = Object;
        var from = new ValueReader(bytes, data);
        (o.Position, o.Rotation, o.Scale, o.Carried, o.Ridden) = (from.Vector(), from.Vector(), from.Vector(), from.Vector(), from.Vector());
        (o.Standing, o.InTheAir, o.Rising) = (from.Bool(), from.Bool(), from.Bool());
        o.StandsOn = null;
        if (from.Bool())
        {
            var on = o.Scene.ById((int)from.Whole());
            var stood = from.Bool(); // it had not moved since
            var (there, facing, place) = (from.Vector(), from.Float(), from.Vector());
            if (on is not null) o.StandsOn = new Collisions.Ground(on, stood ? Collisions.Stamp(on) : -1, there, facing, place);
        }
        foreach (var b in Parts.Where(RunsWithOwner))
        {
            b.VisitData(from);
            b.VisitState(from);
        }
    }
}
