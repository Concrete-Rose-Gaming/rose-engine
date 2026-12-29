using System.Numerics;

namespace Rose.Scenes;

/// <summary>
/// Box against box, straight up and down: an object's turn is ignored. Enough for walls, floors, pickups and triggers;
/// a game that needs more brings a physics library.
/// </summary>
internal static class Collisions
{
    internal readonly record struct Box(Vector3 Min, Vector3 Max);

    /// <summary>Boxes closer than this count as touching, and resting against a wall does not block sliding along it.</summary>
    private static float Skin(Scene scene) => scene.Is3D ? 0.001f : 0.05f;

    public static Box? BoxOf(SceneObject o)
    {
        if (o.Destroyed || o.Get<BoxCollider>() is not { } c || !o.ActiveInScene) return null;
        var scale = o.WorldScale;
        var half = Vector3.Abs(c.Size * scale) * 0.5f;
        var center = o.WorldPosition + c.Offset * scale;
        // 2D has no depth: everything reaches everything.
        if (!o.Scene.Is3D) (half.Z, center.Z) = (1e6f, 0);
        return new Box(center - half, center + half);
    }

    public static Blocked Move(SceneObject o, Vector3 delta)
    {
        if (!float.IsFinite(delta.X + delta.Y + delta.Z)) return Blocked.None;
        if (BoxOf(o) is null) { o.WorldPosition += delta; return Blocked.None; }
        var walls = new List<Box>();
        foreach (var other in o.Scene.Objects)
            // What hangs on it comes along, and is not in its way.
            if (other != o && other.Get<BoxCollider>() is { Solid: true } && !other.IsUnder(o) && BoxOf(other) is { } b) walls.Add(b);
        var skin = Skin(o.Scene);
        var blocked = Blocked.None;
        for (var axis = 0; axis < 3; axis++)
        {
            var wanted = delta[axis];
            if (wanted == 0) continue;
            var me = BoxOf(o)!.Value;
            var allowed = wanted;
            foreach (var w in walls)
            {
                int a = (axis + 1) % 3, b = (axis + 2) % 3;
                if (me.Max[a] <= w.Min[a] + skin || me.Min[a] >= w.Max[a] - skin || me.Max[b] <= w.Min[b] + skin || me.Min[b] >= w.Max[b] - skin) continue;
                var gap = wanted > 0 ? w.Min[axis] - me.Max[axis] : me.Min[axis] - w.Max[axis];
                // Already deep inside (it was placed there): let it out rather than hold it.
                if (gap < -skin * 2) continue;
                allowed = wanted > 0 ? MathF.Min(allowed, MathF.Max(0, gap)) : MathF.Max(allowed, -MathF.Max(0, gap));
            }
            var step = Vector3.Zero;
            step[axis] = allowed;
            o.WorldPosition += step;
            if (allowed != wanted) blocked |= axis switch { 0 => Blocked.X, 2 => Blocked.Z, _ => wanted > 0 ? Blocked.Above : Blocked.Below };
        }
        return blocked;
    }

    /// <summary>Every pair of colliders that overlap or rest against each other.</summary>
    public static void Pairs(Scene scene, List<(SceneObject A, SceneObject B)> into)
    {
        into.Clear();
        var skin = Skin(scene);
        var boxes = new List<(Box Box, SceneObject Object)>();
        foreach (var o in scene.Objects)
            if (BoxOf(o) is { } b) boxes.Add((b, o));
        // Sorted by left edge, so each only looks at those that start before it ends.
        boxes.Sort(static (x, y) => x.Box.Min.X.CompareTo(y.Box.Min.X));
        for (var i = 0; i < boxes.Count; i++)
        {
            var (a, first) = boxes[i];
            for (var k = i + 1; k < boxes.Count && boxes[k].Box.Min.X <= a.Max.X + skin; k++)
            {
                var (b, second) = boxes[k];
                if (a.Min.Y > b.Max.Y + skin || a.Max.Y + skin < b.Min.Y || a.Min.Z > b.Max.Z + skin || a.Max.Z + skin < b.Min.Z) continue;
                if (first.IsUnder(second) || second.IsUnder(first)) continue; // parts of one thing
                into.Add(first.Id < second.Id ? (first, second) : (second, first));
            }
        }
    }
}
