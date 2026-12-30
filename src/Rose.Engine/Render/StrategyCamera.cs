using System.Numerics;

namespace Rose.Render;

/// <summary>
/// The camera for map games: it looks at a point on the ground, flattens towards a map view as it
/// zooms out and leans down to the horizon as it zooms in. Call the movement methods from Update,
/// then <see cref="Update"/>, then <see cref="Apply"/>. Movement eases towards its target.
/// </summary>
public sealed class StrategyCamera
{
    private Vector2 _focus, _focusTarget;
    private float _distance = 100f, _distanceTarget = 100f;
    private float _yaw, _yawTarget;

    /// <summary>The closest it can zoom in, in units from the ground it looks at.</summary>
    public float MinDistance { get; set; } = 10f;
    /// <summary>The furthest it can zoom out, in units from the ground it looks at.</summary>
    public float MaxDistance { get; set; } = 1000f;
    /// <summary>Downward angle in radians when closest and when furthest away.</summary>
    public float NearPitch { get; set; } = 0.65f;
    /// <summary>How steeply it looks down when it is zoomed out, in radians.</summary>
    public float FarPitch { get; set; } = 1.2f;
    /// <summary>The focus stays inside this ground rectangle (x, z).</summary>
    public (Vector2 Min, Vector2 Max) Bounds { get; set; } = (new(float.MinValue), new(float.MaxValue));
    /// <summary>How quickly movement settles; larger is snappier.</summary>
    public float Response { get; set; } = 12f;

    /// <summary>The ground point (x, z) at the centre of the view.</summary>
    public Vector2 Focus => _focus;
    /// <summary>How far it is now from the ground it looks at.</summary>
    public float Distance => _distance;
    /// <summary>Radians clockwise from north (+z), seen from above.</summary>
    public float Yaw => _yaw;
    /// <summary>0 when closest, 1 when furthest, on a scale where every zoom step feels the same.</summary>
    public float ZoomLevel
    {
        get
        {
            var min = MathF.Max(MinDistance, 1e-3f);
            return MaxDistance <= min ? 0f : Math.Clamp(MathF.Log(MathF.Max(_distance, min) / min) / MathF.Log(MaxDistance / min), 0f, 1f);
        }
    }
    /// <summary>How steeply it looks down now, in radians.</summary>
    public float Pitch => float.Lerp(NearPitch, FarPitch, ZoomLevel);

    /// <summary>Go there at once, without easing.</summary>
    /// <param name="focus">The place on the ground to look at, as x and z.</param>
    /// <param name="distance">How far from it.</param>
    /// <param name="yaw">Which way it looks, in radians.</param>
    public void Snap(Vector2 focus, float distance, float yaw)
    {
        MoveTo(focus, distance, yaw);
        (_focus, _distance, _yaw) = (_focusTarget, _distanceTarget, _yawTarget);
    }

    /// <summary>Glide there.</summary>
    /// <param name="focus">The place on the ground to look at, as x and z.</param>
    /// <param name="distance">How far from it. Null: as it is.</param>
    /// <param name="yaw">Which way it looks, in radians. Null: as it is.</param>
    public void MoveTo(Vector2 focus, float? distance = null, float? yaw = null)
    {
        _focusTarget = Vector2.Clamp(focus, Bounds.Min, Bounds.Max);
        if (distance is { } d) _distanceTarget = Math.Clamp(d, MinDistance, MaxDistance);
        if (yaw is { } y)
        {
            // The short way round.
            _yawTarget = y;
            _yaw = y - MathF.IEEERemainder(y - _yaw, MathF.Tau);
        }
    }

    /// <summary>Keyboard panning: x is right, y is up the screen. Faster when zoomed out.</summary>
    /// <param name="direction">Which way, at most 1 long.</param>
    /// <param name="seconds">The time since the last frame.</param>
    public void Pan(Vector2 direction, float seconds)
    {
        var local = direction * (_distanceTarget * 0.9f * seconds);
        var (s, c) = MathF.SinCos(_yaw);
        var world = new Vector2(local.X * c + local.Y * s, local.Y * c - local.X * s);
        _focusTarget = Vector2.Clamp(_focusTarget + world, Bounds.Min, Bounds.Max);
    }

    /// <summary>Turn around the focus, in radians.</summary>
    /// <param name="radians">How far.</param>
    public void Rotate(float radians) => _yawTarget += radians;

    /// <summary>Zoom by wheel steps (positive is closer), holding the ground point <paramref name="towards"/> roughly in place.</summary>
    /// <param name="steps">How many steps of the wheel.</param>
    /// <param name="towards">A place on the ground, as x and z. Null: the middle.</param>
    public void Zoom(float steps, Vector2? towards = null)
    {
        var before = _distanceTarget;
        _distanceTarget = Math.Clamp(before * MathF.Pow(0.85f, steps), MinDistance, MaxDistance);
        if (towards is { } anchor)
            _focusTarget = Vector2.Clamp(_focusTarget + (anchor - _focusTarget) * (1f - _distanceTarget / before), Bounds.Min, Bounds.Max);
    }

    /// <summary>Grab the map: the ground under <paramref name="from"/> moves to <paramref name="to"/> (screen pixels).</summary>
    /// <param name="from">Where the mouse was.</param>
    /// <param name="to">Where it is now.</param>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public void Drag(Vector2 from, Vector2 to, float viewportWidth, float viewportHeight)
    {
        var camera = new Camera();
        Apply(camera);
        if (Ground(camera, from, viewportWidth, viewportHeight) is not { } a || Ground(camera, to, viewportWidth, viewportHeight) is not { } b) return;
        // Immediate, so the map stays under the pointer; capped, because points near the horizon are very far away.
        var move = a - b;
        if (move.Length() > _distance) move *= _distance / move.Length();
        _focus = _focusTarget = Vector2.Clamp(_focus + move, Bounds.Min, Bounds.Max);
    }

    /// <summary>The ground point (x, z at height 0) under a screen pixel, if the pixel is below the horizon.</summary>
    /// <param name="camera">The camera that it is seen through.</param>
    /// <param name="screen">The pixel.</param>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public static Vector2? Ground(Camera camera, Vector2 screen, float viewportWidth, float viewportHeight)
    {
        var ray = camera.ScreenToRay(screen, viewportWidth, viewportHeight);
        if (!ray.TryHitHeight(0, out var distance)) return null;
        var p = ray.At(distance);
        return new Vector2(p.X, p.Z);
    }

    /// <summary>Glide on towards where it is going. Call it once a frame.</summary>
    /// <param name="seconds">The time since the last frame.</param>
    public void Update(float seconds)
    {
        var t = 1f - MathF.Exp(-Response * Math.Max(0f, seconds));
        _focus = Vector2.Lerp(_focus, _focusTarget, t);
        _distance = float.Lerp(_distance, _distanceTarget, t);
        _yaw = float.Lerp(_yaw, _yawTarget, t);
    }

    /// <summary>Point a camera from here, in perspective, with clip planes that fit the distance.</summary>
    /// <param name="camera">The camera to change.</param>
    public void Apply(Camera camera)
    {
        camera.Orthographic = false;
        camera.Rotation = Quaternion.CreateFromYawPitchRoll(_yaw, Pitch, 0f);
        camera.Position = new Vector3(_focus.X, 0, _focus.Y) - camera.Forward * _distance;
        camera.Near = Math.Max(0.05f, _distance * 0.02f);
        camera.Far = _distance * 4f + 2000f;
    }
}
