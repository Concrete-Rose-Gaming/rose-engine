using System.Numerics;
using Jitter2.Collision;
using Jitter2.LinearMath;

namespace Rose.Scenes;

/// <summary>What a look along a line met: <see cref="Scene.Look(Vector3, Vector3, float, SceneObject?)"/>.</summary>
/// <param name="Object">The object whose collider it is.</param>
/// <param name="Point">Where the line meets it.</param>
/// <param name="Normal">Which way its surface faces there, one unit long.</param>
/// <param name="Distance">How far that is from the start.</param>
public readonly record struct Seen(SceneObject Object, Vector3 Point, Vector3 Normal, float Distance);

/// <summary>
/// The colliders of a scene against each other, wherever the objects are now: moving, looking along a line, and who touches
/// whom. <see cref="Physics"/> moves what has a <see cref="Body"/>.
/// </summary>
internal static class Collisions
{
    internal enum Form { Box, Ramp, Capsule }

    /// <summary>
    /// A collider in the world, measured in the physics library's units (<see cref="Unit"/>). A ball is a capsule without length.
    /// </summary>
    internal readonly struct Volume : ISupportMappable
    {
        internal readonly Form Form;
        /// <summary>Half the size of a box or ramp.</summary>
        internal readonly Vector3 Half;
        /// <summary>Of a capsule: its radius, and half the length between the middles of its round ends.</summary>
        internal readonly float Radius, Reach;
        internal readonly Vector3 Center, Min, Max;
        internal readonly Quaternion Turn;
        internal readonly Collider Collider;

        /// <summary>How much of it there is, for where a thing of several parts balances. Depth does not count in 2D.</summary>
        internal float Amount => Form != Form.Capsule ? (Form == Form.Box ? 4 : 2) * Half.X * Half.Y * (Collider.Scene.Is3D ? 2 * Half.Z : 1)
            : Collider.Scene.Is3D ? MathF.PI * Radius * Radius * (2 * Reach + 4 / 3f * Radius) : 2 * Radius * (2 * Reach + MathF.PI * 0.5f * Radius);
        internal SceneObject Object => Collider.Object;

        public Volume(Collider c, Vector3 position, Quaternion turn, Vector3 scale)
        {
            var is3D = c.Scene.Is3D;
            var unit = Unit(c.Scene);
            var size = Vector3.Abs(scale) * unit;
            Collider = c;
            Turn = turn;
            Center = position * unit + Vector3.Transform(c.Offset * scale * unit, turn);
            Vector3 around;
            switch (c)
            {
                case BoxCollider or RampCollider:
                    Form = c is BoxCollider ? Form.Box : Form.Ramp;
                    Half = Vector3.Max(Vector3.Abs(SizeOf(c)) * size * 0.5f, new Vector3(Thinnest));
                    // Flat things are given a depth, more than they could ever sink into each other sideways.
                    if (!is3D) Half.Z = 2 * MathF.Max(Half.X, Half.Y);
                    Vector3 x = Vector3.Transform(Vector3.UnitX, turn), y = Vector3.Transform(Vector3.UnitY, turn), z = Vector3.Transform(Vector3.UnitZ, turn);
                    around = Vector3.Abs(x) * Half.X + Vector3.Abs(y) * Half.Y + Vector3.Abs(z) * Half.Z;
                    break;
                case BallCollider ball:
                    Form = Form.Capsule;
                    Radius = MathF.Max(MathF.Abs(ball.Radius) * MathF.Max(MathF.Max(size.X, size.Y), is3D ? size.Z : 0), Thinnest);
                    around = new Vector3(Radius);
                    break;
                case CapsuleCollider capsule:
                    Form = Form.Capsule;
                    Radius = MathF.Max(MathF.Abs(capsule.Radius) * MathF.Max(size.X, is3D ? size.Z : 0), Thinnest);
                    Reach = MathF.Max(0, MathF.Abs(capsule.Height) * size.Y * 0.5f - Radius);
                    around = Vector3.Abs(Vector3.Transform(Vector3.UnitY, turn)) * Reach + new Vector3(Radius);
                    break;
                default: throw new NotSupportedException(c.DataTypeName);
            }
            if (!is3D) Center.Z = 0; // 2D has no depth: everything reaches everything
            (Min, Max) = (Center - around, Center + around);
        }

        private Volume(in Volume v, Vector3 by, float thinner)
        {
            this = v;
            Center += by;
            Min += by;
            Max += by;
            Half = Vector3.Max(Half - new Vector3(thinner), new Vector3(Thinnest * 0.5f));
            Radius = MathF.Max(Radius - thinner, Thinnest * 0.5f);
        }

        public Volume MovedBy(Vector3 by) => new(this, by, 0);
        public Volume ThinnedBy(float skin) => new(this, default, skin);

        public void SupportMap(in JVector direction, out JVector result)
        {
            if (Form == Form.Box)
            {
                result = new JVector(MathF.CopySign(Half.X, direction.X), MathF.CopySign(Half.Y, direction.Y), MathF.CopySign(Half.Z, direction.Z));
                return;
            }
            var d = (Vector3)direction;
            if (Form == Form.Ramp)
            {
                // Its thin edge is low, at the back or in 2D on the left. Along the other two sides it is a box.
                var is3D = Collider.Scene.Is3D;
                var (along, across) = is3D ? (d.Z, d.X) : (d.X, d.Z);
                var (reach, width) = is3D ? (Half.Z, Half.X) : (Half.X, Half.Z);
                float low = -reach * along - Half.Y * d.Y, corner = reach * along - Half.Y * d.Y, high = reach * along + Half.Y * d.Y;
                var (l, y) = low > corner && low > high ? (-reach, -Half.Y) : corner > high ? (reach, -Half.Y) : (reach, Half.Y);
                var w = MathF.CopySign(width, across);
                result = is3D ? new JVector(w, y, l) : new JVector(l, y, w);
                return;
            }
            var length = d.Length();
            var end = length > 0 ? d * (Radius / length) : new Vector3(0, Radius, 0);
            end.Y += MathF.CopySign(Reach, d.Y);
            result = end;
        }

        public void GetCenter(out JVector point) => point = Form != Form.Ramp ? JVector.Zero
            : Collider.Scene.Is3D ? new JVector(0, -Half.Y / 3, Half.Z / 3) : new JVector(Half.X / 3, -Half.Y / 3, 0);

        /// <summary>The corners of a box or ramp, from its middle: bit 0 is x, bit 1 y, bit 2 z. A ramp's upper corners at the thin end lie on the lower ones.</summary>
        internal Vector3[] Corners()
        {
            var corners = new Vector3[8];
            for (var i = 0; i < 8; i++)
            {
                var c = Half * new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1);
                if (Form == Form.Ramp && (Collider.Scene.Is3D ? c.Z : c.X) < 0) c.Y = -Half.Y;
                corners[i] = c;
            }
            return corners;
        }
    }

    private const float Thinnest = 0.002f;

    /// <summary>The steepest ground that can be walked on: the up part of its normal, for 50 degrees.</summary>
    private const float Walkable = 0.642f;

    /// <summary>The physics library expects things around one unit big. In a 2D scene, where a unit is a pixel, 100 of them count as one.</summary>
    internal static float Unit(Scene scene) => scene.Is3D ? 1 : 0.01f;

    /// <summary>
    /// What moves is this much thinner than it looks, but stops this much earlier. So it ends up touching, and does not
    /// catch on the seams between the tiles it slides over.
    /// </summary>
    private static float Skin(Scene scene) => scene.Is3D ? 0.001f : 0.0005f;

    /// <summary>The volumes made for an object last time, and what they were made from.</summary>
    internal sealed class Made
    {
        public Vector3 Position, Rotation, Scale;
        public int Parent;
        /// <summary>Another number whenever the object, or something it hangs on, is somewhere else.</summary>
        public int Stamp;
        public int VolumesStamp = -1;
        public (Collider Collider, Vector3 Offset, Vector3 Size)[] From = [];
        public Volume[] Volumes = [];
    }

    private static int _stamps;

    private static int Stamp(SceneObject o)
    {
        var made = o.Colliding ??= new Made();
        var parent = o.Parent is { } p ? Stamp(p) : 0;
        var (position, rotation, scale) = (o.Position + o.Moved, o.Rotation + o.Turned, o.Scale * o.Grown);
        if (made.Stamp != 0 && made.Parent == parent && made.Position == position && made.Rotation == rotation && made.Scale == scale) return made.Stamp;
        (made.Parent, made.Position, made.Rotation, made.Scale) = (parent, position, rotation, scale);
        return made.Stamp = Interlocked.Increment(ref _stamps);
    }

    /// <summary>
    /// An object's colliders in the world. Scripts change places and sizes without telling, so everything is compared with
    /// last time, but most of it stands still, and then nothing is calculated.
    /// </summary>
    internal static ReadOnlySpan<Volume> VolumesOf(SceneObject o)
    {
        var count = 0;
        for (var i = 0; i < o.Behaviours.Count; i++)
            if (o.Behaviours[i] is Collider) count++;
        if (count == 0 || o.Destroyed || !o.ActiveInScene) return default;

        var stamp = Stamp(o);
        var made = o.Colliding!;
        var same = made.VolumesStamp == stamp && made.From.Length == count;
        for (int i = 0, k = 0; same && i < o.Behaviours.Count; i++)
            if (o.Behaviours[i] is Collider c) same = made.From[k++] == (c, c.Offset, SizeOf(c));
        if (!same) Make(o, made, stamp);
        return made.Volumes;
    }

    private static void Make(SceneObject o, Made made, int stamp)
    {
        var (position, turn, scale) = (o.WorldPosition, o.WorldOrientation, o.WorldScale);
        made.VolumesStamp = stamp;
        made.From = o.Behaviours.OfType<Collider>().Select(c => (c, c.Offset, SizeOf(c))).ToArray();
        // A script divided by zero: such an object is nowhere.
        var nowhere = !float.IsFinite((position + scale).LengthSquared() + turn.LengthSquared()) || made.From.Any(f => !float.IsFinite((f.Offset + f.Size).LengthSquared()));
        made.Volumes = nowhere ? [] : made.From.Select(f => new Volume(f.Collider, position, turn, scale)).ToArray();
    }

    private static Vector3 SizeOf(Collider c) => c switch
    {
        BoxCollider box => box.Size,
        RampCollider ramp => ramp.Size,
        BallCollider ball => new Vector3(ball.Radius),
        CapsuleCollider capsule => new Vector3(capsule.Radius, capsule.Height, 0),
        _ => throw new NotSupportedException(c.DataTypeName),
    };

    // ---- moving ----

    public static Blocked Move(SceneObject o, Vector3 delta)
    {
        if (!float.IsFinite(delta.LengthSquared())) return Blocked.None;
        var mover = new Mover(o, delta);
        if (!mover.Collides) { o.WorldPosition += delta; return Blocked.None; }
        mover.GetOut();
        mover.Slide(mover.Wanted);
        return mover.Done(o.Scene.Is3D ? 0 : delta.Z);
    }

    public static Blocked Walk(SceneObject o, Vector3 step)
    {
        if (!float.IsFinite(step.LengthSquared())) return Blocked.None;
        var mover = new Mover(o, step);
        if (!mover.Collides) { o.WorldPosition += step; return Blocked.None; }
        mover.GetOut();
        o.Standing = mover.Walk(o.Standing);
        var blocked = mover.Done(o.Scene.Is3D ? 0 : step.Z);
        (o.InTheAir, o.Rising) = ((blocked & Blocked.Below) == 0, step.Y > 0);
        return blocked;
    }

    private sealed class Mover
    {
        private readonly SceneObject _object;
        private readonly Scene _scene;
        private readonly float _unit, _skin;
        private readonly List<Volume> _me = new(), _walls = new();
        private Vector3 _moved;
        private Blocked _blocked;

        public Vector3 Wanted { get; }
        public bool Collides => _me.Count > 0;

        public Mover(SceneObject o, Vector3 delta)
        {
            (_object, _scene, _unit, _skin) = (o, o.Scene, Unit(o.Scene), Skin(o.Scene));
            if (!_scene.Is3D) delta.Z = 0;
            Wanted = delta * _unit;
            // With a solid collider, others on it are there to notice things, and do not stop it.
            var own = VolumesOf(o);
            foreach (ref readonly var v in own)
                if (v.Collider.Solid) _me.Add(v);
            if (_me.Count == 0) _me.AddRange(own);
            if (_me.Count == 0) return;
            Vector3 min = _me[0].Min, max = _me[0].Max;
            foreach (var v in _me) (min, max) = (Vector3.Min(min, v.Min), Vector3.Max(max, v.Max));
            // Room for sliding, for following the ground downhill, and for being let out of a wall.
            var room = new Vector3(Wanted.Length() * 2.5f) + (max - min) * 0.5f + new Vector3(_skin);
            (min, max) = (min - room, max + room);
            foreach (var other in _scene.Objects)
            {
                if (other == o) continue;
                foreach (ref readonly var w in VolumesOf(other))
                    // What hangs on it comes along, and is not in its way.
                    if (Overlap(min, max, w.Min, w.Max) && w.Collider.Solid && !other.IsUnder(o)) _walls.Add(w);
            }
            for (var i = 0; i < _me.Count; i++) _me[i] = _me[i].ThinnedBy(_skin);
        }

        /// <summary>Put the object where this went.</summary>
        public Blocked Done(float z)
        {
            if (_moved != default || z != 0) _object.WorldPosition += _moved / _unit + new Vector3(0, 0, z);
            return _blocked;
        }

        private void Advance(Vector3 by)
        {
            _moved += by;
            for (var i = 0; i < _me.Count; i++) _me[i] = _me[i].MovedBy(by);
        }

        /// <summary>In 2D the sideways part is only noise from the calculation.</summary>
        private Vector3 Flat(JVector normal)
        {
            var n = (Vector3)normal;
            if (!_scene.Is3D) n.Z = 0;
            var length = n.Length();
            return length > 1e-6f ? n / length : default;
        }

        /// <summary>It was put, turned or grown into something: out by the shortest way.</summary>
        public void GetOut()
        {
            for (var i = 0; i < 4; i++)
            {
                var deepest = 0f;
                Vector3 way = default;
                foreach (var me in _me)
                    foreach (var w in _walls)
                    {
                        if (!Overlap(me.Min, me.Max, w.Min, w.Max) || !Into(w, me, out var n, out var depth) || depth <= deepest) continue;
                        (deepest, way) = (depth, n);
                    }
                if (deepest <= 0) return;
                Advance(way * (deepest + _skin));
            }
        }

        private bool Into(in Volume wall, in Volume me, out Vector3 normal, out float depth)
        {
            var hit = NarrowPhase.MprEpa(wall, me, (JQuaternion)wall.Turn, (JQuaternion)me.Turn, JVector.Zero, (JVector)(me.Center - wall.Center), out _, out _, out var n, out depth);
            normal = Flat(n);
            return hit && normal != default;
        }

        /// <summary>The first thing in the way.</summary>
        /// <param name="part">How much of the way is free, 0 to 1.</param>
        /// <param name="normal">Which way the surface it meets faces.</param>
        private bool Meets(Vector3 way, out float part, out Vector3 normal, out Volume wall)
        {
            (part, normal, wall) = (1, default, default);
            var met = false;
            foreach (var me in _me)
            {
                Vector3 min = Vector3.Min(me.Min, me.Min + way), max = Vector3.Max(me.Max, me.Max + way);
                foreach (var w in _walls)
                {
                    if (!Overlap(min, max, w.Min, w.Max)) continue;
                    if (!NarrowPhase.Sweep(w, me, (JQuaternion)w.Turn, (JQuaternion)me.Turn, JVector.Zero, (JVector)(me.Center - w.Center), JVector.Zero, (JVector)way, out _, out _, out var hit, out var at)) continue;
                    var n = Flat(hit);
                    float free;
                    if (n == default)
                    {
                        // Inside it already: it can go out, but no deeper.
                        if (!Into(w, me, out n, out _) || Vector3.Dot(way, n) >= -1e-7f) continue;
                        free = 0;
                    }
                    else
                    {
                        var closing = -Vector3.Dot(way, n);
                        if (closing <= 1e-9f) continue;
                        free = MathF.Max(0, at - _skin / closing);
                    }
                    if (free >= part) continue;
                    (part, normal, wall, met) = (free, n, w, true);
                }
            }
            return met;
        }

        /// <summary>Go as far as possible, along whatever is in the way.</summary>
        public void Slide(Vector3 left)
        {
            Span<Vector3> met = stackalloc Vector3[6];
            for (var i = 0; i < met.Length && left.LengthSquared() > 1e-14f; i++)
            {
                if (!Meets(left, out var part, out var n, out var wall)) { Advance(left); return; }
                Advance(left * part);
                left *= 1 - part;
                _blocked |= Side(n);
                Push(wall, n);
                left = Along(left, n, met[..i]);
                met[i] = n;
            }
        }

        /// <summary>What is left of a move after it met a surface: along it, and not back into the ones met before.</summary>
        private Vector3 Along(Vector3 left, Vector3 normal, ReadOnlySpan<Vector3> before)
        {
            left -= normal * Vector3.Dot(left, normal);
            foreach (var b in before)
            {
                if (Vector3.Dot(left, b) >= -1e-7f) continue;
                // In a corner of two walls there is only the way along both.
                var crease = Vector3.Cross(b, normal);
                if (!_scene.Is3D || crease.LengthSquared() < 1e-6f) return default;
                left = crease * (Vector3.Dot(left, crease) / crease.LengthSquared());
                foreach (var other in before)
                    if (Vector3.Dot(left, other) < -1e-6f) return default;
                return left;
            }
            return left;
        }

        /// <returns>It ended up standing on something.</returns>
        public bool Walk(bool stood)
        {
            var from = _moved;
            var left = Wanted with { Y = 0 };
            Span<Vector3> met = stackalloc Vector3[6];
            for (var i = 0; i < met.Length && left.LengthSquared() > 1e-14f; i++)
            {
                if (!Meets(left, out var part, out var n, out var wall)) { Advance(left); break; }
                Advance(left * part);
                left *= 1 - part;
                if (n.Y >= Walkable)
                {
                    // Uphill, as fast as on the flat.
                    left.Y = -(n.X * left.X + n.Z * left.Z) / n.Y;
                    met[i] = n;
                    continue;
                }
                // Too steep: a wall, however it leans.
                var upright = new Vector3(n.X, 0, n.Z);
                if (upright.LengthSquared() < 1e-6f || (n.Y < -0.01f && left.Y > 0)) break;
                upright = Vector3.Normalize(upright);
                _blocked |= Side(upright);
                Push(wall, upright);
                left = Along(left, upright, met[..i]);
                met[i] = upright;
            }
            if (Wanted.Y > 0)
            {
                Slide(new Vector3(0, Wanted.Y, 0));
                return false;
            }

            // Standing before this step, it follows the ground downhill instead of flying off it.
            var gone = _moved - from;
            var follow = stood ? 1.2f * new Vector2(gone.X, gone.Z).Length() + MathF.Max(0, gone.Y) + 2 * _skin : 0;
            var down = new Vector3(0, Wanted.Y - follow, 0);
            if (down.Y < 0 && Meets(down, out var fall, out var ground, out _) && ground.Y >= Walkable)
            {
                Advance(down * fall);
                _blocked |= Blocked.Below;
                return true;
            }
            var before = _moved.Y;
            var sides = _blocked;
            Slide(new Vector3(0, Wanted.Y, 0));
            _blocked = (_blocked & ~Blocked.Below) | sides;
            // Wedged between two slopes, it stands as well.
            if (Wanted.Y < 0 && before - _moved.Y < -Wanted.Y * 0.1f) _blocked |= Blocked.Below;
            return (_blocked & Blocked.Below) != 0;
        }

        /// <summary>What has a body gives way, the heavier the slower.</summary>
        private void Push(in Volume wall, Vector3 normal)
        {
            if (Physics.BodyOf(wall.Object) is not { } body) return;
            // As fast as it wanted to go, not only what was left of the way: it may have been a hair behind.
            var speed = -Vector3.Dot(Wanted, normal) / _unit / _scene.StepSeconds / MathF.Max(1, body.Mass);
            var has = -Vector3.Dot(body.Velocity, normal);
            if (has < speed) body.Velocity -= normal * (speed - has);
        }

        private static Blocked Side(Vector3 n) =>
            n.Y >= Walkable ? Blocked.Below : n.Y <= -Walkable ? Blocked.Above : MathF.Abs(n.X) >= MathF.Abs(n.Z) ? Blocked.X : Blocked.Z;
    }

    private static bool Overlap(in Vector3 minA, in Vector3 maxA, in Vector3 minB, in Vector3 maxB) =>
        minA.X <= maxB.X && maxA.X >= minB.X && minA.Y <= maxB.Y && maxA.Y >= minB.Y && minA.Z <= maxB.Z && maxA.Z >= minB.Z;

    // ---- looking ----

    public static Seen? Look(Scene scene, Vector3 from, Vector3 direction, float distance, SceneObject? except)
    {
        var length = direction.Length();
        if (!(length > 0) || !float.IsFinite(length + distance + from.LengthSquared()) || distance <= 0) return null;
        var unit = Unit(scene);
        direction /= length;
        if (!scene.Is3D) from.Z = 0;
        Vector3 start = from * unit, way = direction * (distance * unit);
        Vector3 min = Vector3.Min(start, start + way), max = Vector3.Max(start, start + way);
        var nearest = 1f;
        Seen? seen = null;
        foreach (var o in scene.Objects)
        {
            foreach (ref readonly var v in VolumesOf(o))
            {
                if (!Overlap(min, max, v.Min, v.Max) || !v.Collider.Solid || o == except || (except is not null && o.IsUnder(except))) continue;
                if (!NarrowPhase.RayCast(v, (JQuaternion)v.Turn, (JVector)v.Center, (JVector)start, (JVector)way, out var at, out var normal)) continue;
                // At 0 the line starts inside it, and looks out.
                if (at <= 0 || at > nearest) continue;
                nearest = at;
                seen = new Seen(o, from + direction * (distance * at), normal, distance * at);
            }
        }
        return seen;
    }

    // ---- touching ----

    /// <summary>Every pair of objects whose colliders overlap or rest against each other. A pair can be in it more than once.</summary>
    public static void Pairs(Scene scene, List<(SceneObject A, SceneObject B)> into)
    {
        into.Clear();
        var skin = 2 * Skin(scene);
        var room = new Vector3(skin);
        var all = new List<Volume>();
        foreach (var o in scene.Objects) all.AddRange(VolumesOf(o));
        // Sorted by left edge, so each only looks at those that start before it ends.
        var order = Enumerable.Range(0, all.Count).ToArray();
        Array.Sort(all.Select(v => v.Min.X).ToArray(), order);
        for (var i = 0; i < order.Length; i++)
        {
            var a = all[order[i]];
            for (var k = i + 1; k < order.Length; k++)
            {
                var b = all[order[k]];
                if (b.Min.X > a.Max.X + skin) break;
                if (a.Object == b.Object || !Overlap(a.Min, a.Max + room, b.Min - room, b.Max + room)) continue;
                if (a.Object.IsUnder(b.Object) || b.Object.IsUnder(a.Object)) continue; // parts of one thing
                if (!Touch(a, b, skin)) continue;
                into.Add(a.Object.Id < b.Object.Id ? (a.Object, b.Object) : (b.Object, a.Object));
            }
        }
    }

    private static bool Touch(in Volume a, in Volume b, float skin)
    {
        // Straight boxes fill the space that was already compared.
        if (a.Form == Form.Box && b.Form == Form.Box && a.Turn.IsIdentity && b.Turn.IsIdentity) return true;
        var apart = NarrowPhase.Distance(a, b, (JQuaternion)a.Turn, (JQuaternion)b.Turn, JVector.Zero, (JVector)(b.Center - a.Center), out _, out _, out _, out var distance);
        return !apart || distance <= skin;
    }
}
