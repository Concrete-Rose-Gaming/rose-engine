using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Scenes;
using Rose.Tools;

namespace Rose.Editor;

/// <summary>The scene view: moving around, picking, and the handles that move, turn and scale what is selected.</summary>
internal sealed partial class EditorApp
{
    private enum Tool { Move, Turn, Scale }

    // Where the editor looks from. It has nothing to do with the game's camera.
    private Vector3 _eye;
    private float _yaw, _pitch, _viewHeight = 900;

    private Tool _tool = Tool.Move;
    private bool _snap;
    private Vector2 _viewMin, _viewSize; // the scene view in UI units
    private bool _overView;

    // The drag in progress. Handle: 0-2 an axis, 3 everything at once.
    private int? _handle;
    private Vector2 _dragFrom;
    private List<(SceneObject Object, Vector3 World, Vector3 Position, Vector3 Rotation, Vector3 Scale)> _dragged = new();
    private bool _looking, _panning;

    private Render.Camera Camera => _context.Renderer.Camera;
    private IEnumerable<SceneObject> Selection => _scene!.Objects.Where(o => _selected.Contains(o.Id));

    private void ResetEditCamera()
    {
        (_eye, _yaw, _pitch, _viewHeight) = _scene!.Is3D ? (new Vector3(6, 7, -11), -28 * MathF.PI / 180, 28 * MathF.PI / 180, 900f) : (Vector3.Zero, 0f, 0f, 900f);
        // Start where the game will look, so the first thing seen is the level and not empty space.
        if (!_scene.Is3D && _scene.MainCamera is { } c) (_eye, _viewHeight) = (c.Object.WorldPosition, c.ViewHeight * 1.15f);
    }

    private void PlaceEditCamera(Render.Renderer renderer) =>
        GameCamera.Place(renderer.Camera, renderer.ViewSize, _scene!.Is3D, _eye, Quaternion.CreateFromYawPitchRoll(_yaw, _pitch, 0), _viewHeight, 50);

    // ---- between the world and the screen ----

    private Vector2 ToScreen(Vector3 world) => _viewMin + Camera.WorldToScreen(world, _viewSize.X * UnitZoom, _viewSize.Y * UnitZoom) / UnitZoom;
    private bool InFront(Vector3 world) => Camera.IsInFront(world);
    // The camera's zoom is for framebuffer pixels; the UI measures in window units, which on some screens are bigger.
    private float UnitZoom => _context.Renderer.ViewSize.Height / Math.Max(1f, _viewSize.Y);

    private Ray MouseRay(Vector2 mouse)
    {
        var k = UnitZoom;
        return Camera.ScreenToRay((mouse - _viewMin) * k, _viewSize.X * k, _viewSize.Y * k);
    }

    /// <summary>How long something near <paramref name="at"/> must be to look one UI unit long.</summary>
    private float UnitAt(Vector3 at) => _scene!.Is3D
        ? 2 * MathF.Max(0.01f, Vector3.Dot(at - Camera.Position, Camera.Forward)) * MathF.Tan(Camera.FieldOfViewY / 2) / Math.Max(1f, _viewSize.Y)
        : _viewHeight / Math.Max(1f, _viewSize.Y);

    /// <summary>Where the mouse is in the scene: on the plane of a 2D scene, on the ground of a 3D one.</summary>
    private Vector3 MouseInWorld(Vector2 mouse, float height = 0)
    {
        var ray = MouseRay(mouse);
        if (!_scene!.Is3D) return new Vector3(ray.Origin.X, ray.Origin.Y, 0);
        return ray.TryHitHeight(height, out var t) && t < 200 ? ray.At(t) : ray.At(8);
    }

    // ---- the view ----

    /// <summary>The scene that is in the picture: the one being played, or the one being made.</summary>
    private Scene Shown => _playing?.Scene ?? _scene!;

    private void DrawSceneView()
    {
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(_viewMin, _viewMin + _viewSize);
        if (_showGrid) DrawGrid(draw);
        foreach (var o in _scene!.Objects) DrawMarks(draw, o);
        if (_looked is not null && _host.Views.Look(_looked) is { } look)
        {
            var size = new Vector2(look.Width, look.Height) * MathF.Min(0.5f, _viewSize.X * 0.35f / look.Width);
            var corner = _viewMin + _viewSize - size - new Vector2(10);
            draw.AddRectFilled(corner - new Vector2(2), corner + size + new Vector2(2), ImGui.GetColorU32(new Vector4(0.06f, 0.05f, 0.08f, 1)));
            draw.AddImage(ImGuiBackend.TextureRef(look), corner, corner + size);
            draw.AddText(corner + new Vector2(6, 4), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.8f)), _looked.Object.Name);
        }
        var io = ImGui.GetIO();
        var mouse = io.MousePos;
        _overView = !io.WantCaptureMouse && mouse.X >= _viewMin.X && mouse.Y >= _viewMin.Y && mouse.X < _viewMin.X + _viewSize.X && mouse.Y < _viewMin.Y + _viewSize.Y;
        Navigate(io, mouse);
        DrawToolsInScene(draw, mouse);
        Handles(draw, io, mouse);
        draw.PopClipRect();
    }

    private void Navigate(ImGuiIOPtr io, Vector2 mouse)
    {
        if (_overView && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) (_looking, _panning) = (_scene!.Is3D, !_scene.Is3D);
        if (_overView && ImGui.IsMouseClicked(ImGuiMouseButton.Middle)) _panning = true;
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Right) && !ImGui.IsMouseDown(ImGuiMouseButton.Middle)) (_looking, _panning) = (false, false);
        var right = Vector3.Transform(Vector3.UnitX, Camera.Rotation);
        var up = Vector3.Transform(Vector3.UnitY, Camera.Rotation);
        if (_panning)
        {
            var unit = _scene!.Is3D ? UnitAt(Selection.FirstOrDefault()?.WorldPosition is { } p && InFront(p) ? p : Camera.Position + Camera.Forward * 10) : UnitAt(default);
            _eye += (right * -io.MouseDelta.X + up * io.MouseDelta.Y) * unit;
        }
        if (_looking)
        {
            _yaw += io.MouseDelta.X * 0.004f;
            _pitch = Math.Clamp(_pitch + io.MouseDelta.Y * 0.004f, -1.55f, 1.55f);
            // Fly while the right button is held, as in other editors.
            var step = Vector3.Zero;
            if (ImGui.IsKeyDown(ImGuiKey.W)) step += Camera.Forward;
            if (ImGui.IsKeyDown(ImGuiKey.S)) step -= Camera.Forward;
            if (ImGui.IsKeyDown(ImGuiKey.D)) step += right;
            if (ImGui.IsKeyDown(ImGuiKey.A)) step -= right;
            if (ImGui.IsKeyDown(ImGuiKey.E)) step += Vector3.UnitY;
            if (ImGui.IsKeyDown(ImGuiKey.Q)) step -= Vector3.UnitY;
            _eye += step * io.DeltaTime * (io.KeyShift ? 30 : 9);
        }
        if (!_overView || io.MouseWheel == 0) return;
        if (_scene!.Is3D) _eye += MouseRay(mouse).Direction * io.MouseWheel * 1.2f;
        else
        {
            // Keep what is under the mouse under the mouse.
            var before = MouseInWorld(mouse);
            var height = Math.Clamp(_viewHeight * MathF.Pow(0.87f, io.MouseWheel), 10, 200000);
            _eye += (before - _eye with { Z = 0 }) * (1 - height / _viewHeight);
            _viewHeight = height;
        }
    }

    private void FocusSelection()
    {
        if (_scene is null || Selection.Where(o => OnScreen(o) is null).ToList() is not { Count: > 0 } list) return;
        var middle = list.Aggregate(Vector3.Zero, (sum, o) => sum + o.WorldPosition) / list.Count;
        if (!_scene.Is3D) { _eye = middle; return; }
        var size = list.Max(o => Corners(o) is { } c ? (c[7] - c[0]).Length() : 1);
        _eye = middle - Camera.Forward * Math.Clamp(size * 1.8f, 3, 200);
    }

    private void DrawGrid(ImDrawListPtr draw)
    {
        var faint = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.06f));
        var strong = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.16f));
        if (_scene!.Is3D)
        {
            const int reach = 20;
            var (cx, cz) = (MathF.Round(_eye.X), MathF.Round(_eye.Z));
            for (var i = -reach; i <= reach; i++)
            {
                Line3(draw, new(cx + i, 0, cz - reach), new(cx + i, 0, cz + reach), cx + i == 0 ? strong : faint);
                Line3(draw, new(cx - reach, 0, cz + i), new(cx + reach, 0, cz + i), cz + i == 0 ? strong : faint);
            }
            return;
        }
        var step = 64f;
        while (step / UnitAt(default) < 24) step *= 4;
        var half = _viewSize * 0.5f * UnitAt(default);
        for (var x = MathF.Ceiling((_eye.X - half.X) / step) * step; x <= _eye.X + half.X; x += step)
        {
            var s = ToScreen(new Vector3(x, 0, 0)).X;
            draw.AddLine(new(s, _viewMin.Y), new(s, _viewMin.Y + _viewSize.Y), x == 0 ? strong : faint);
        }
        for (var y = MathF.Ceiling((_eye.Y - half.Y) / step) * step; y <= _eye.Y + half.Y; y += step)
        {
            var s = ToScreen(new Vector3(0, y, 0)).Y;
            draw.AddLine(new(_viewMin.X, s), new(_viewMin.X + _viewSize.X, s), y == 0 ? strong : faint);
        }
    }

    /// <summary>A line in the world, cut where it goes behind the camera.</summary>
    private void Line3(ImDrawListPtr draw, Vector3 a, Vector3 b, uint color, float thickness = 1)
    {
        if (Shown.Is3D)
        {
            const float near = 0.15f;
            float da = Vector3.Dot(a - Camera.Position, Camera.Forward) - near, db = Vector3.Dot(b - Camera.Position, Camera.Forward) - near;
            if (da < 0 && db < 0) return;
            if (da < 0) a = Vector3.Lerp(a, b, da / (da - db));
            else if (db < 0) b = Vector3.Lerp(b, a, db / (db - da));
        }
        draw.AddLine(ToScreen(a), ToScreen(b), color, thickness);
    }

    private static (Vector3 Min, Vector3 Max)? LocalBounds(SceneObject o)
    {
        foreach (var b in o.Behaviours)
        {
            // A script's own Bounds may fail before it has started.
            try { if (b.Bounds is { } box) return box; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        return null;
    }

    /// <summary>The eight corners of what an object looks like, in the world. Bit 0 is x, bit 1 y, bit 2 z.</summary>
    private static Vector3[]? Corners(SceneObject o)
    {
        if (LocalBounds(o) is not { } box) return null;
        var world = o.World;
        return Enumerable.Range(0, 8).Select(i => Vector3.Transform(new Vector3((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z), world)).ToArray();
    }

    private void BoxLines(ImDrawListPtr draw, Vector3[] c, uint color, float thickness)
    {
        for (var i = 0; i < 8; i++)
            foreach (var bit in Shown.Is3D ? stackalloc[] { 1, 2, 4 } : [1, 2])
                if ((i & bit) == 0 && (Shown.Is3D || i < 4)) Line3(draw, c[i], c[i | bit], color, thickness);
    }

    /// <summary>The space a collider takes up.</summary>
    private void Outline(ImDrawListPtr draw, in Collisions.Volume volume, uint color)
    {
        var v = volume;
        var unit = Collisions.Unit(Shown);
        Vector3 At(Vector3 local)
        {
            var p = (v.Center + Vector3.Transform(local, v.Turn)) / unit;
            return Shown.Is3D ? p : p with { Z = 0 };
        }
        if (v.Form != Collisions.Form.Capsule)
        {
            BoxLines(draw, v.Corners().Select(At).ToArray(), color, 1);
            return;
        }
        // Two rounds and the lines between them. In 3D it is seen from three sides.
        Around(Vector3.UnitX);
        if (!Shown.Is3D) return;
        Around(Vector3.UnitZ);
        foreach (var y in v.Reach > 0 ? new[] { v.Reach, -v.Reach } : [0])
            for (var i = 0; i < 32; i++) Line3(draw, At(Flat(i, y)), At(Flat(i + 1, y)), color);

        Vector3 Flat(int i, float y) => new(MathF.Cos(i * MathF.Tau / 32) * v.Radius, y, MathF.Sin(i * MathF.Tau / 32) * v.Radius);
        void Around(Vector3 side)
        {
            for (var i = 0; i < 32; i++) Line3(draw, At(Point(i, i < 16)), At(Point(i + 1, i < 16)), color);
            Line3(draw, At(side * v.Radius + Vector3.UnitY * v.Reach), At(side * v.Radius - Vector3.UnitY * v.Reach), color);
            Line3(draw, At(-side * v.Radius + Vector3.UnitY * v.Reach), At(-side * v.Radius - Vector3.UnitY * v.Reach), color);
            Vector3 Point(int i, bool upper) => side * (MathF.Cos(i * MathF.Tau / 32) * v.Radius) + Vector3.UnitY * (MathF.Sin(i * MathF.Tau / 32) * v.Radius + (upper ? v.Reach : -v.Reach));
        }
    }

    private void DrawMarks(ImDrawListPtr draw, SceneObject o)
    {
        var selected = _selected.Contains(o.Id);
        var accent = ImGui.GetColorU32(new Vector4(1f, 0.62f, 0.2f, 1));
        if (OnScreen(o) is { } item)
        {
            if (!selected || !o.ActiveInScene || !item.Shown) return;
            var (from, to) = ScreenBox(item);
            draw.AddRect(from, to, accent, 0, 0, 2);
            return;
        }
        var corners = Corners(o);
        if (selected && corners is not null) BoxLines(draw, corners, accent, 2);
        if (selected)
            foreach (ref readonly var v in Collisions.VolumesOf(o)) Outline(draw, v, ImGui.GetColorU32(new Vector4(0.35f, 0.95f, 0.5f, 0.9f)));
        if (o.Get<GameCamera>() is { } camera && !Shown.Is3D)
        {
            // What the game's window will show.
            var info = _project!.Info;
            var half = new Vector3(camera.ViewHeight * info.Width / info.Height, camera.ViewHeight, 0) * 0.5f;
            draw.AddRect(ToScreen(o.WorldPosition + new Vector3(-half.X, half.Y, 0)), ToScreen(o.WorldPosition + new Vector3(half.X, -half.Y, 0)), ImGui.GetColorU32(new Vector4(0.5f, 0.75f, 1, selected ? 0.9f : 0.35f)));
        }
        if (corners is not null && o.ActiveInScene) return;
        if (o.Get<Menu>() is not null) return; // it has no place in the world: it is found in the list
        if (o.IsPart) return;
        // Nothing to see in the scene itself: a dot and a name, so it can be found and picked.
        if (!InFront(o.WorldPosition)) return;
        var at = ToScreen(o.WorldPosition);
        var color = selected ? accent : ImGui.GetColorU32(new Vector4(0.6f, 0.8f, 1, o.ActiveInScene ? 0.9f : 0.45f));
        draw.AddCircleFilled(at, 5, color);
        draw.AddText(at + new Vector2(9, -8), color, o.ActiveInScene ? o.Name : o.Name + " (off)");
    }

    /// <summary>What an object has on the screen, if it is a thing of the screen and not of the world.</summary>
    private static ScreenItem? OnScreen(SceneObject o) => o.Get<ScreenItem>();

    /// <summary>Its top-left and bottom-right corners in UI units.</summary>
    private (Vector2 From, Vector2 To) ScreenBox(ScreenItem item)
    {
        var (middle, size, _) = item.Place();
        middle.Y = _context.Renderer.ViewSize.Height - middle.Y;
        return (_viewMin + (middle - size * 0.5f) / UnitZoom, _viewMin + (middle + size * 0.5f) / UnitZoom);
    }

    // ---- picking ----

    private SceneObject? Pick(Vector2 mouse)
    {
        SceneObject? best = null;
        var bestScore = float.PositiveInfinity;
        var ray = MouseRay(mouse);
        for (var i = 0; i < Shown.Tree.Length; i++)
        {
            var o = Shown.Tree[i].Object;
            float score;
            if (OnScreen(o) is { } item)
            {
                // Over the whole world, the last drawn on top.
                var (from, to) = ScreenBox(item);
                if (!o.ActiveInScene || !item.Shown || mouse.X < from.X || mouse.Y < from.Y || mouse.X > to.X || mouse.Y > to.Y) continue;
                score = -1e30f * (1 + Shown.Menus.DrawLayer(item) * 1e-3f + i * 1e-6f);
                if (score <= bestScore) (best, bestScore) = (o, score);
                continue;
            }
            if (LocalBounds(o) is not { } box || !o.ActiveInScene)
            {
                if (o.Get<Menu>() is not null) continue;
                if (!InFront(o.WorldPosition) || Vector2.Distance(ToScreen(o.WorldPosition), mouse) > 10) continue;
                score = float.NegativeInfinity;
            }
            else if (Hit(o, box, ray) is not { } distance) continue;
            // 2D: what is drawn last is on top. 3D: what is nearest.
            else score = Shown.Is3D ? distance : -(o.Get<Sprite>()?.Layer ?? o.Get<Label>()?.Layer ?? 0) * 1e5f + o.WorldPosition.Z - i * 1e-3f;
            if (score <= bestScore) (best, bestScore) = (o, score);
        }
        // Part of a prefab: what stands in the scene is the whole of it.
        while (best is { IsPart: true }) best = best.Parent;
        return best;
    }

    private float? Hit(SceneObject o, (Vector3 Min, Vector3 Max) box, Ray ray)
    {
        if (!Matrix4x4.Invert(o.World, out var inverse)) return null;
        var from = Vector3.Transform(ray.Origin, inverse);
        var along = Vector3.TransformNormal(ray.Direction, inverse);
        // Flat things (a sprite, the ground) still need something to hit.
        var pad = (box.Max - box.Min).Length() * 0.002f + 1e-4f;
        var (near, far) = (float.NegativeInfinity, float.PositiveInfinity);
        for (var axis = 0; axis < 3; axis++)
        {
            float min = box.Min[axis] - pad, max = box.Max[axis] + pad;
            if (MathF.Abs(along[axis]) < 1e-9f)
            {
                if (from[axis] < min || from[axis] > max) return null;
                continue;
            }
            float a = (min - from[axis]) / along[axis], b = (max - from[axis]) / along[axis];
            (near, far) = (MathF.Max(near, MathF.Min(a, b)), MathF.Min(far, MathF.Max(a, b)));
        }
        return near <= far && far >= 0 ? near : null;
    }

    // ---- handles ----

    private const float HandleLength = 80;

    private void Handles(ImDrawListPtr draw, ImGuiIOPtr io, Vector2 mouse)
    {
        var target = _scene!.Objects.LastOrDefault(o => _selected.Contains(o.Id) && !_scene.Objects.Any(p => _selected.Contains(p.Id) && o.IsUnder(p)));
        var over = target is not null && OnScreen(target) is null && target.Get<Menu>() is null && InFront(target.WorldPosition) ? DrawHandles(draw, target, mouse) : null;
        if (_handle is not null)
        {
            // An undo or a build may have replaced the objects; the drag then has nothing to hold on to.
            if (target is null || _dragged.Any(d => d.Object.Destroyed)) { _handle = null; _history.End("Move"); return; }
            Drag(target, io, mouse);
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
            _handle = null;
            RecordDrag();
            _history.End(target is not null && OnScreen(target) is not null ? "Move" : _tool switch { Tool.Turn => "Turn", Tool.Scale => "Scale", _ => "Move" });
            return;
        }
        if (!_overView || !ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return;
        if (over is null)
        {
            if (ToolsTakeClick(mouse)) return;
            var picked = Pick(mouse);
            if (io.KeyCtrl)
            {
                if (picked is not null && !_selected.Remove(picked.Id)) _selected.Add(picked.Id);
                return;
            }
            if (picked is null || !_selected.Contains(picked.Id)) Select(picked);
            // Pressing on an object and dragging moves it, without aiming for a handle.
            if (picked is null || (_tool != Tool.Move && OnScreen(picked) is null)) return;
            over = 3;
        }
        _handle = over;
        _dragFrom = mouse;
        CommitInspector();
        // What hangs on something else that is selected comes along by itself.
        var all = Selection.ToList();
        _dragged = all.Where(o => !all.Any(o.IsUnder)).Select(o => (o, o.WorldPosition, o.Position, o.Rotation, o.Scale)).ToList();
        _history.Begin(_recording && _posed is { } root ? Selection.Append(root).Distinct() : Selection);
    }

    private void Select(SceneObject? o)
    {
        CommitInspector();
        _selected.Clear();
        (_selectedData, _selectedAsset) = (null, null);
        if (o is not null) _selected.Add(o.Id);
    }

    /// <summary>The direction a handle works along. Turning goes around the object's own axes, one after the other.</summary>
    private Vector3 Axis(SceneObject o, int axis)
    {
        var on = o.Parent?.WorldOrientation ?? Quaternion.Identity;
        var unit = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
        return _tool switch
        {
            Tool.Move => unit,
            Tool.Scale => Vector3.Transform(unit, o.WorldOrientation),
            _ => axis switch
            {
                0 => Vector3.Transform(unit, on * Quaternion.CreateFromYawPitchRoll((o.Rotation.Y + o.Turned.Y) * MathF.PI / 180, 0, 0)),
                1 => Vector3.Transform(unit, on),
                _ => Vector3.Transform(unit, o.WorldOrientation),
            },
        };
    }

    private static readonly Vector4[] AxisColors = [new(0.95f, 0.35f, 0.35f, 1), new(0.45f, 0.85f, 0.35f, 1), new(0.35f, 0.6f, 1f, 1)];

    /// <summary>Draw the handles for the tool in use, and tell which one the mouse is on.</summary>
    private int? DrawHandles(ImDrawListPtr draw, SceneObject o, Vector2 mouse)
    {
        var center = ToScreen(o.WorldPosition);
        var unit = UnitAt(o.WorldPosition);
        int? over = null;
        for (var pass = 0; pass < 2; pass++) // find what the mouse is on, then draw it lit up
        {
            for (var axis = 0; axis < 3; axis++)
            {
                if (!_scene!.Is3D && (axis == 2) != (_tool == Tool.Turn)) continue;
                var direction = Axis(o, axis);
                var lit = _handle == axis || (_handle is null && over == axis);
                var color = ImGui.GetColorU32(lit ? new Vector4(1, 0.9f, 0.3f, 1) : AxisColors[axis]);
                if (_tool == Tool.Turn)
                {
                    var side = Vector3.Normalize(Vector3.Cross(direction, MathF.Abs(direction.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                    var other = Vector3.Cross(direction, side);
                    Vector2? last = null;
                    for (var i = 0; i <= 48; i++)
                    {
                        var (sin, cos) = MathF.SinCos(i * MathF.Tau / 48);
                        var p = ToScreen(o.WorldPosition + (side * cos + other * sin) * unit * HandleLength);
                        if (last is { } q)
                        {
                            if (pass == 0) { if (DistanceToLine(mouse, q, p) < 6) over ??= axis; }
                            else draw.AddLine(q, p, color, lit ? 3 : 2);
                        }
                        last = p;
                    }
                    continue;
                }
                var tip = ToScreen(o.WorldPosition + direction * unit * HandleLength);
                if (Vector2.Distance(tip, center) < 8) continue; // pointing at the viewer: nothing to pull
                if (pass == 0) { if (DistanceToLine(mouse, center + (tip - center) * 0.2f, tip) < 7) over ??= axis; continue; }
                draw.AddLine(center, tip, color, lit ? 4 : 3);
                if (_tool == Tool.Scale) draw.AddRectFilled(tip - new Vector2(5), tip + new Vector2(5), color);
                else
                {
                    var along = Vector2.Normalize(tip - center);
                    var across = new Vector2(-along.Y, along.X);
                    draw.AddTriangleFilled(tip + along * 9, tip - along * 4 + across * 6, tip - along * 4 - across * 6, color);
                }
            }
            if (_tool == Tool.Turn) continue;
            if (pass == 0) { if (Vector2.Distance(mouse, center) < 9) over = 3; }
            else draw.AddRectFilled(center - new Vector2(6), center + new Vector2(6), ImGui.GetColorU32(_handle == 3 || over == 3 ? new Vector4(1, 0.9f, 0.3f, 1) : new Vector4(0.9f, 0.9f, 0.9f, 1)));
        }
        return _overView ? over : null;
    }

    private static float DistanceToLine(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    private void Drag(SceneObject target, ImGuiIOPtr io, Vector2 mouse)
    {
        // A click that trembles is not a drag.
        if (Vector2.Distance(mouse, _dragFrom) < 3 && _dragged.All(d => d.Object.Position == d.Position)) return;
        var start = _dragged.First(d => d.Object == target);
        var snap = _snap != io.KeyCtrl;
        var handle = _handle!.Value;
        if (OnScreen(target) is not null)
        {
            var moved = (mouse - _dragFrom) * UnitZoom / OnScreen(target)!.Room().Unit;
            var way = new Vector3(moved.X, -moved.Y, 0);
            for (var i = 0; i < 2; i++) way[i] = Round(start.Position[i] + way[i], snap ? 10 : 1) - start.Position[i];
            // Things of the world that happen to be selected too are measured differently, and stay.
            foreach (var d in _dragged) if (OnScreen(d.Object) is not null) d.Object.Position = d.Position + way;
            return;
        }
        if (_tool == Tool.Turn)
        {
            var center = ToScreen(start.World);
            var axis = Axis(target, handle);
            float a = MathF.Atan2(_dragFrom.Y - center.Y, _dragFrom.X - center.X), b = MathF.Atan2(mouse.Y - center.Y, mouse.X - center.X);
            var degrees = (b - a) * 180 / MathF.PI;
            degrees -= 360 * MathF.Round(degrees / 360);
            // The screen's y goes down, and an axis seen from behind turns the other way. In 2D bigger z is away from the viewer but sprites turn anticlockwise.
            if (!_scene!.Is3D || Vector3.Dot(axis, start.World - Camera.Position) < 0) degrees = -degrees;
            foreach (var d in _dragged)
            {
                var r = d.Rotation;
                r[handle] = Round(r[handle] + degrees, snap ? 15 : 0);
                d.Object.Rotation = r;
            }
            return;
        }

        var pulled = Vector3.Zero;
        if (handle == 3 && _tool == Tool.Scale) pulled = new Vector3((mouse.X - _dragFrom.X - (mouse.Y - _dragFrom.Y)) / HandleLength);
        else if (handle == 3)
        {
            // Along the plane of a 2D scene, or level with the ground in a 3D one.
            pulled = MouseInWorld(mouse, start.World.Y) - MouseInWorld(_dragFrom, start.World.Y);
        }
        else
        {
            var center = ToScreen(start.World);
            var tip = ToScreen(start.World + Axis(target, handle) * UnitAt(start.World) * HandleLength);
            var line = tip - center;
            var amount = Vector2.Dot(mouse - _dragFrom, line) / Math.Max(1f, line.LengthSquared());
            pulled[handle] = _tool == Tool.Scale ? amount : amount * UnitAt(start.World) * HandleLength;
        }
        if (_tool == Tool.Scale)
        {
            foreach (var d in _dragged)
            {
                var s = d.Scale;
                for (var i = 0; i < 3; i++)
                    if (pulled[i] != 0) s[i] = Round(s[i] * (1 + pulled[i]), snap ? 0.25f : 0);
                d.Object.Scale = s;
            }
            return;
        }
        var step = snap ? GridStep : 0;
        // The one with the handles lands on the grid; the others keep their distance to it.
        for (var i = 0; i < 3; i++)
            if (pulled[i] != 0) pulled[i] = Round(start.World[i] + pulled[i], step) - start.World[i];
        foreach (var d in _dragged) d.Object.WorldPosition = d.World + pulled;
    }

    private float GridStep => _scene!.Is3D ? 0.5f : 16;

    private static float Round(float value, float step) => step > 0 ? MathF.Round(value / step) * step : value;
}
