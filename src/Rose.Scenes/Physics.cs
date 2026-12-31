using System.Numerics;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;

namespace Rose.Scenes;

/// <summary>
/// Moves the objects that have a <see cref="Body"/>, with the Jitter library. The scene says where everything is: before
/// each step the library's world is made to match it, and after it the objects are put where their bodies went.
/// </summary>
internal sealed class Physics : IDisposable
{
    /// <summary>How fast things get faster as they fall, in the library's units per second per second. Livelier than on Earth, like most games.</summary>
    private const float Gravity = 18;

    /// <summary>One solid collider as part of a body, so that a change to it is noticed.</summary>
    private readonly record struct Part(Collider Collider, Collisions.Form Form, Vector3 Half, float Radius, float Reach, Vector3 Middle, Quaternion Turn);

    private sealed class Entry
    {
        public required RigidBody Rigid;
        public List<Part> Parts = new();
        /// <summary>Where it balances, from the object's place: the library turns bodies around that point.</summary>
        public Vector3 Balance;
        /// <summary>Where the object was left. Somewhere else means that a script or its parent moved it.</summary>
        public Vector3 Position;
        public Quaternion Turn;
        /// <summary>The velocity the component was left with.</summary>
        public Vector3 Velocity;
        public float Mass;
        public int Seen;
        public bool New = true;
    }

    /// <summary>Half the size of the biggest thing that the library can still work out the weight of. Nobody sees where a wider floor ends.</summary>
    private const float Widest = 5e6f;

    private readonly Scene _scene;
    /// <summary>In one piece per step a pile of crates never stops swaying.</summary>
    private readonly World _world = new() { Gravity = new JVector(0, -Gravity, 0), SubstepCount = 4 };
    private readonly Dictionary<SceneObject, Entry> _entries = new();
    private readonly List<Part> _parts = new();
    private int _step;

    public Physics(Scene scene)
    {
        _scene = scene;
        var contacts = _world.ContactSettings;
        contacts.AllowedPenetration = 0.002f; // a quarter of a pixel in 2D
        _world.ContactSettings = contacts;
    }

    public void Dispose() => _world.Dispose();

    /// <summary>The body that moves this object: its own, or that of the nearest thing it hangs on that has one.</summary>
    public static Body? BodyOf(SceneObject o)
    {
        for (var p = o; p is not null; p = p.Parent)
            if (Moves(p) is { } body) return body;
        return null;
    }

    /// <summary>The body of what physics moves here. With a player, the server moves what is <see cref="Online"/>.</summary>
    private static Body? Moves(SceneObject o) => o.Get<Body>() is { } body && (o.Scene.Role != SceneRole.Player || !o.IsOnline) ? body : null;

    public void Step(float seconds)
    {
        _step++;
        foreach (var group in Solids()) Match(group.Key, group.Value, seconds);
        foreach (var (o, entry) in _entries.Where(e => e.Value.Seen != _step).ToArray())
        {
            _world.Remove(entry.Rigid);
            _entries.Remove(o);
        }
        _world.Step(seconds, multiThread: false);
        foreach (var (o, entry) in _entries) Follow(o, entry);
    }

    /// <summary>The solid colliders that move as one: a body's own and those hanging on it, or else each object for itself.</summary>
    private Dictionary<SceneObject, List<Collisions.Volume>> Solids()
    {
        var groups = new Dictionary<SceneObject, List<Collisions.Volume>>();
        foreach (var (o, _) in _scene.Tree)
        {
            foreach (ref readonly var v in Collisions.VolumesOf(o))
            {
                if (!v.Collider.Solid) continue;
                var whole = BodyOf(o)?.Object ?? o;
                if (!groups.TryGetValue(whole, out var group)) groups[whole] = group = new();
                group.Add(v);
            }
        }
        return groups;
    }

    private void Match(SceneObject o, List<Collisions.Volume> volumes, float seconds)
    {
        var body = Moves(o);
        var unit = Collisions.Unit(_scene);
        Vector3 position = o.WorldPosition * unit;
        if (!_scene.Is3D) position.Z = 0;
        var turn = o.WorldOrientation;

        if (!_entries.TryGetValue(o, out var entry))
        {
            entry = new Entry { Rigid = _world.CreateRigidBody(), Position = position, Turn = turn };
            _entries[o] = entry;
            entry.Rigid.Tag = o;
            // One that becomes dynamic later only wakes up a step after that.
            if (body is null) entry.Rigid.MotionType = MotionType.Static;
        }
        entry.Seen = _step;
        var rigid = entry.Rigid;

        _parts.Clear();
        var back = Quaternion.Inverse(turn);
        foreach (var v in volumes)
            _parts.Add(new Part(v.Collider, v.Form, Vector3.Min(v.Half, new Vector3(Widest)), MathF.Min(v.Radius, Widest), MathF.Min(v.Reach, Widest), Round(Vector3.Transform(v.Center - position, back)), Round(back * v.Turn)));
        if (!_parts.SequenceEqual(entry.Parts))
        {
            Vector3 balance = default;
            var amount = 0f;
            for (var i = 0; i < _parts.Count; i++)
            {
                var much = volumes[i].Amount;
                balance += _parts[i].Middle * much;
                amount += much;
            }
            entry.Balance = balance / amount;
            rigid.ClearShapes(MassInertiaUpdateMode.Preserve);
            for (var i = 0; i < _parts.Count; i++) rigid.AddShape(ShapeOf(_parts[i], volumes[i].Corners(), entry.Balance), MassInertiaUpdateMode.Preserve);
            rigid.Position = entry.Position + Vector3.Transform(entry.Balance, entry.Turn);
            rigid.Orientation = entry.Turn;
            entry.Parts = _parts.ToList();
            entry.Mass = 0;
        }

        if (body is null) Carry(entry, position, turn, seconds);
        else Release(entry, body, position, turn, unit, seconds);
    }

    /// <summary>Too fine a measure would take noise from the calculation for a change.</summary>
    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X, 4), MathF.Round(v.Y, 4), MathF.Round(v.Z, 4));
    private static Quaternion Round(Quaternion q)
    {
        if (q.W < 0) q = -q;
        return new(MathF.Round(q.X, 4), MathF.Round(q.Y, 4), MathF.Round(q.Z, 4), MathF.Round(q.W, 4));
    }

    private static RigidBodyShape ShapeOf(in Part p, Vector3[] corners, Vector3 balance)
    {
        var middle = p.Middle - balance;
        RigidBodyShape shape = p.Form == Collisions.Form.Box ? new BoxShape(p.Half * 2) : p.Form == Collisions.Form.Ramp ? new PointCloudShape(corners.Select(c => (JVector)c)) : p.Reach > 0 ? new CapsuleShape(p.Radius, p.Reach * 2) : new SphereShape(p.Radius);
        return middle == default && p.Turn.IsIdentity ? shape
            : new TransformedShape(shape, (JVector)middle, JMatrix.CreateFromQuaternion((JQuaternion)Quaternion.Normalize(p.Turn)));
    }

    /// <summary>Moved by a script, or not at all: bodies feel it move, but it does not feel them.</summary>
    private static void Carry(Entry entry, Vector3 position, Quaternion turn, float seconds)
    {
        var rigid = entry.Rigid;
        entry.Mass = 0;
        if (position == entry.Position && turn == entry.Turn)
        {
            if (rigid.MotionType == MotionType.Static) return;
            if (rigid.MotionType == MotionType.Dynamic) rigid.MotionType = MotionType.Static; // its Body was taken off
            else rigid.Velocity = rigid.AngularVelocity = JVector.Zero;
            return;
        }
        rigid.MotionType = MotionType.Kinematic;
        var middle = position + Vector3.Transform(entry.Balance, turn);
        var speed = (middle - (Vector3)rigid.Position) / seconds;
        if (speed.Length() > 60)
        {
            // Not a move but a jump to somewhere else, which carries nothing along.
            rigid.Position = middle;
            rigid.Orientation = turn;
            rigid.Velocity = rigid.AngularVelocity = JVector.Zero;
        }
        else
        {
            rigid.Velocity = speed;
            var by = turn * Quaternion.Inverse((Quaternion)rigid.Orientation);
            if (by.W < 0) by = -by;
            var axis = new Vector3(by.X, by.Y, by.Z);
            var length = axis.Length();
            rigid.AngularVelocity = length < 1e-6f ? default : (JVector)(axis * (2 * MathF.Atan2(length, by.W) / (length * seconds)));
        }
        (entry.Position, entry.Turn) = (position, turn);
    }

    private static float Number(float value, float otherwise, float least, float most) => float.IsFinite(value) ? Math.Clamp(value, least, most) : otherwise;

    /// <summary>Moved by physics.</summary>
    private void Release(Entry entry, Body body, Vector3 position, Quaternion turn, float unit, float seconds)
    {
        var rigid = entry.Rigid;
        var mass = Number(body.Mass, 1, 0.01f, 10000);
        if (rigid.MotionType != MotionType.Dynamic || entry.Mass != mass)
        {
            rigid.MotionType = MotionType.Dynamic;
            rigid.SetMassInertia(mass);
            entry.Mass = mass;
        }
        var allowed = (_scene.Is3D ? MotionAxes.Linear : MotionAxes.LinearX | MotionAxes.LinearY)
            | (!body.Tumbles ? MotionAxes.None : _scene.Is3D ? MotionAxes.Angular : MotionAxes.AngularZ);
        if (rigid.AllowedMotion != allowed) rigid.AllowedMotion = allowed;
        // A script may have divided by zero, and the library throws at that.
        rigid.Friction = Number(body.Friction, 0.5f, 0, 1000);
        rigid.Restitution = Number(body.Bounce, 0, 0, 1);
        var weight = Number(body.Weight, 1, -1000, 1000);
        // Nothing rolls for ever.
        var drag = Math.Clamp(1 - MathF.Exp(-Number(body.Drag, 0, 0, 1e6f) * seconds), 0, 1);
        rigid.Damping = (drag, MathF.Max(drag, 0.01f));
        rigid.AffectedByGravity = weight != 0;
        if (weight != 0 && weight != 1) rigid.AddForce(new JVector(0, -Gravity * (weight - 1) * mass, 0), wakeup: false);

        if (position != entry.Position || turn != entry.Turn)
        {
            rigid.Position = position + Vector3.Transform(entry.Balance, turn);
            rigid.Orientation = turn;
        }
        if (body.Velocity != entry.Velocity && float.IsFinite(body.Velocity.LengthSquared())) rigid.Velocity = body.Velocity * unit;
        // The library adds the fall of a step at the end of the one before, which a new body did not have.
        if (entry.New) rigid.Velocity += new JVector(0, -Gravity * weight * seconds, 0);
        entry.New = false;
        // Fast enough to jump over a wall between two steps: look at the whole way.
        rigid.EnableCcd = ((Vector3)rigid.Velocity).Length() * seconds > entry.Parts.Min(p => p.Form != Collisions.Form.Capsule ? MathF.Min(p.Half.X, MathF.Min(p.Half.Y, p.Half.Z)) : p.Radius);
    }

    /// <summary>After a step: the object goes where its body went.</summary>
    private void Follow(SceneObject o, Entry entry)
    {
        var rigid = entry.Rigid;
        if (rigid.MotionType != MotionType.Dynamic) return;
        var unit = Collisions.Unit(_scene);
        if (rigid.IsActive)
        {
            var at = ((Vector3)rigid.Position - Vector3.Transform(entry.Balance, (Quaternion)rigid.Orientation)) / unit;
            if (_scene.Is3D)
            {
                o.WorldPosition = at;
                o.TurnTo((Quaternion)rigid.Orientation);
            }
            else
            {
                o.WorldPosition = at with { Z = o.WorldPosition.Z };
                var q = (Quaternion)rigid.Orientation;
                o.TurnTo(2 * MathF.Atan2(q.Z, q.W) * (180f / MathF.PI));
            }
        }
        var velocity = rigid.IsActive ? (Vector3)rigid.Velocity / unit : default;
        if (o.Get<Body>() is { } body) body.Velocity = velocity;
        // Compared with what the object says, which is rounded: only a script's change counts as one.
        var position = o.WorldPosition * unit;
        if (!_scene.Is3D) position.Z = 0;
        (entry.Position, entry.Turn, entry.Velocity) = (position, o.WorldOrientation, velocity);
    }

    /// <summary>What a body met in the last step, even if it has already bounced off again.</summary>
    public void AddPairs(List<(SceneObject A, SceneObject B)> into)
    {
        foreach (var (o, entry) in _entries)
        {
            if (entry.Rigid.MotionType != MotionType.Dynamic) continue;
            foreach (var contact in entry.Rigid.Contacts)
            {
                if ((contact.Handle.Data.UsageMask & 0xF0) == 0) continue; // near, but it did not come to it
                var other = (SceneObject)(contact.Body1 == entry.Rigid ? contact.Body2 : contact.Body1).Tag!;
                into.Add(o.Id < other.Id ? (o, other) : (other, o));
            }
        }
    }
}
