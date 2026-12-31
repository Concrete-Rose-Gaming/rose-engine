using System.Numerics;

namespace Rose.Scenes;

/// <summary>Something in a scene: a name, a place, and the components that say what it is and does.</summary>
public sealed class SceneObject
{
    private readonly List<Behaviour> _behaviours = new();

    /// <summary>Its number in the scene file. It does not change when the object is renamed.</summary>
    public int Id { get; internal set; }
    /// <summary>What it is called. Scripts find it by this. Several can have the same name.</summary>
    public string Name = "Object";
    /// <summary>Off: not drawn, updated or touched. A template to <see cref="Scene.Spawn(SceneObject, Vector3)"/> copies of is usually off.</summary>
    public bool Active = true;
    /// <summary>
    /// The prefab it is a use of, or null. Its components and most of what hangs on it then come from the prefab's file;
    /// its name, place, and whether it is switched on are its own.
    /// </summary>
    public string? Prefab { get; internal set; }

    /// <summary>It came along with a prefab that is used in the scene, so the scene's file does not have it. Its number is below 0.</summary>
    internal bool IsPart { get; init; }

    /// <summary>
    /// In a 2D scene x is right, y is up and z only sorts (bigger is further back). In a 3D scene z goes forward. An
    /// object with a <see cref="Parent"/> counts from there, turned and scaled with it; <see cref="WorldPosition"/> does not.
    /// </summary>
    public Vector3 Position;
    /// <summary>In degrees around each axis, on top of the parent's. A 2D scene uses z only.</summary>
    public Vector3 Rotation;
    /// <summary>Times the parent's.</summary>
    public Vector3 Scale = Vector3.One;

    /// <summary>
    /// What <see cref="Animations"/> put on top of the three above. It is kept apart, so that animating an object never
    /// loses its own place, and the editor can show an animation without changing the scene.
    /// </summary>
    internal Vector3 Moved, Turned, Grown = Vector3.One;

    /// <summary>What a copy has in common with it, besides its components. Whatever else an object is given of its own belongs in here.</summary>
    internal void CopyPlaceTo(SceneObject copy) =>
        (copy.Name, copy.Active, copy.Position, copy.Rotation, copy.Scale) = (Name, Active, Position, Rotation, Scale);

    /// <summary>The scene that it is in.</summary>
    public Scene Scene { get; internal set; } = null!;
    /// <summary>It is gone from the scene, or will be after this update.</summary>
    public bool Destroyed { get; internal set; }

    /// <summary>
    /// Whose it is, or null. <see cref="PlayerStart"/> sets it; a script on the server can too, for what a player makes: a shot, a
    /// tower. What hangs on it belongs to the same player. When they leave the game, it goes.
    /// </summary>
    public Player? Player
    {
        get => field ?? Parent?.Player;
        set;
    }

    /// <summary>With a player: the server has it no more, or not yet.</summary>
    internal bool Away { get; set; }
    internal Scene.Origin? Origin { get; set; }

    /// <summary>It is <see cref="Rose.Scenes.Online"/>, or hangs on something that is.</summary>
    internal bool IsOnline
    {
        get
        {
            for (var o = this; o is not null; o = o.Parent)
                if (o.Get<Online>() is not null) return true;
            return false;
        }
    }

    /// <summary>Its components, in the order of the Inspector.</summary>
    public IReadOnlyList<Behaviour> Behaviours => _behaviours;

    /// <summary>x and y of the position, for 2D.</summary>
    public Vector2 Position2D
    {
        get => new(Position.X, Position.Y);
        set => Position = new Vector3(value, Position.Z);
    }

    // ---- parents ----

    private int _parentId;

    /// <summary>The number of its parent, or 0. A number and not the object, so undo and scene files can put objects back in any order.</summary>
    internal int ParentId
    {
        get => _parentId;
        set
        {
            if (_parentId == value) return;
            _parentId = value;
            Scene?.TreeChanged();
        }
    }

    /// <summary>
    /// What it hangs on, or null. It moves, turns, grows, switches off and goes away with its parent: a hat on a head, a
    /// lamp on a car. Change it with <see cref="SetParent"/>.
    /// </summary>
    public SceneObject? Parent => _parentId == 0 ? null : Scene?.ById(_parentId);

    /// <summary>What hangs on it, not counting what hangs on that.</summary>
    public IEnumerable<SceneObject> Children => Scene.Tree.Where(n => n.Object.ParentId == Id && n.Object != this).Select(n => n.Object);

    /// <summary>Its children, their children and so on.</summary>
    public IEnumerable<SceneObject> Descendants => Scene.Tree.Select(n => n.Object).Where(o => o.IsUnder(this));

    /// <summary>It hangs on <paramref name="other"/>, directly or through others.</summary>
    /// <param name="other">The object that it may hang on.</param>
    public bool IsUnder(SceneObject other)
    {
        for (var p = Parent; p is not null; p = p.Parent)
            if (p == other) return true;
        return false;
    }

    /// <summary>Hang it on another object, or on nothing with null.</summary>
    /// <param name="stay">Keep it where it is in the scene. Otherwise its position now counts from the new parent.</param>
    /// <param name="parent">What to hang it on, or null.</param>
    public void SetParent(SceneObject? parent, bool stay = true)
    {
        if (parent == Parent) return;
        if (parent is not null && parent.Scene != Scene) throw new InvalidOperationException($"{parent.Name} is in another scene than {Name}");
        if (parent == this || parent?.IsUnder(this) == true) throw new InvalidOperationException($"{Name} cannot hang on {parent!.Name}, which hangs on it");
        var (position, orientation, turn, scale) = (WorldPosition, WorldOrientation, WorldTurn, WorldScale);
        ParentId = parent?.Id ?? 0;
        // It goes away with what it hangs on, also when that is on its way out already.
        if (parent is { Destroyed: true }) Scene.Destroy(this);
        if (!stay) return;
        WorldPosition = position;
        scale = Divide(parent is null ? scale : Divide(scale, parent.WorldScale), Grown);
        for (var i = 0; i < 3; i++)
            if (Grown[i] != 0) Scale[i] = scale[i]; // shrunk to nothing by an animation, it says nothing about its own size
        if (Scene.Is3D) TurnTo(orientation);
        else TurnTo(turn);
    }

    /// <summary>2D: turn it so that <see cref="WorldTurn"/> is this.</summary>
    internal void TurnTo(float degrees) => Rotation.Z = (Parent is { } p ? (degrees - p.WorldTurn) * Flip(p.WorldScale) : degrees) - Turned.Z;

    /// <summary>3D: turn it so that <see cref="WorldOrientation"/> is this.</summary>
    internal void TurnTo(Quaternion orientation) => Rotation = Degrees(Parent is { } p ? Quaternion.Inverse(p.WorldOrientation) * orientation : orientation) - Turned;

    /// <summary>Switched on, and so is everything it hangs on.</summary>
    public bool ActiveInScene
    {
        get
        {
            for (var o = this; o is not null; o = o.Parent)
                if (!o.Active || o.Away) return false;
            return true;
        }
    }

    /// <summary>Where it is in the scene, whatever it hangs on.</summary>
    public Vector3 WorldPosition
    {
        get => Parent is { } p ? p.WorldPosition + Vector3.Transform((Position + Moved) * p.WorldScale, p.WorldOrientation) : Position + Moved;
        set => Position = (Parent is { } p ? Divide(Vector3.Transform(value - p.WorldPosition, Quaternion.Inverse(p.WorldOrientation)), p.WorldScale) : value) - Moved;
    }

    /// <summary>Its size, times that of everything it hangs on. Things are never skewed: each axis only gets longer or shorter.</summary>
    public Vector3 WorldScale => Parent is { } p ? p.WorldScale * Scale * Grown : Scale * Grown;

    /// <summary>2D: how it is turned in the scene, in degrees.</summary>
    public float WorldTurn => Parent is { } p ? p.WorldTurn + (Rotation.Z + Turned.Z) * Flip(p.WorldScale) : Rotation.Z + Turned.Z;

    /// <summary>How it is turned, from what it hangs on.</summary>
    public Quaternion Orientation => FromDegrees(Rotation + Turned);

    /// <summary>How it is turned in the scene, whatever it hangs on.</summary>
    public Quaternion WorldOrientation => Parent is not { } p ? Orientation
        : Scene.Is3D ? p.WorldOrientation * Orientation : FromDegrees(new Vector3(0, 0, WorldTurn));

    /// <summary>The matrix from its own space to the scene.</summary>
    public Matrix4x4 World => Matrix4x4.CreateScale(WorldScale) * Matrix4x4.CreateFromQuaternion(WorldOrientation) * Matrix4x4.CreateTranslation(WorldPosition);

    /// <summary>In a mirrored picture everything turns the other way.</summary>
    private static float Flip(Vector3 scale) => scale.X * scale.Y < 0 ? -1 : 1;

    private static Vector3 Divide(Vector3 a, Vector3 b) => new(b.X == 0 ? 0 : a.X / b.X, b.Y == 0 ? 0 : a.Y / b.Y, b.Z == 0 ? 0 : a.Z / b.Z);

    internal static Quaternion FromDegrees(Vector3 degrees) => Quaternion.CreateFromYawPitchRoll(Radians(degrees.Y), Radians(degrees.X), Radians(degrees.Z));

    internal static Vector3 Degrees(Quaternion q)
    {
        Vector3 right = Vector3.Transform(Vector3.UnitX, q), up = Vector3.Transform(Vector3.UnitY, q), ahead = Vector3.Transform(Vector3.UnitZ, q);
        // Straight up or down, turning and tilting sideways are the same thing: call it all turning.
        var (yaw, roll) = MathF.Abs(ahead.Y) > 0.99999f ? (MathF.Atan2(-right.Z, right.X), 0) : (MathF.Atan2(ahead.X, ahead.Z), MathF.Atan2(right.Y, up.Y));
        var degrees = new Vector3(MathF.Asin(Math.Clamp(-ahead.Y, -1, 1)), yaw, roll) * (180f / MathF.PI);
        // 30.000002 is only noise from the calculation, and ugly in the inspector.
        return new Vector3(MathF.Round(degrees.X, 3), MathF.Round(degrees.Y, 3), MathF.Round(degrees.Z, 3));
    }

    private static float Radians(float degrees) => degrees * (MathF.PI / 180f);

    /// <summary>The first component of a kind, or null.</summary>
    public T? Get<T>() where T : Behaviour
    {
        foreach (var b in _behaviours)
            if (b is T t) return t;
        return null;
    }

    /// <summary>Put a component on it. Throws when the component is on an object already.</summary>
    /// <param name="behaviour">The component, with its fields filled in.</param>
    /// <returns>The same component.</returns>
    public T Add<T>(T behaviour) where T : Behaviour
    {
        ArgumentNullException.ThrowIfNull(behaviour);
        if (behaviour.Object is not null) throw new InvalidOperationException($"{behaviour.DataTypeName} is already on {behaviour.Object.Name}");
        behaviour.Object = this;
        _behaviours.Add(behaviour);
        if (behaviour is Collider) CollidersChanged();
        return behaviour;
    }

    /// <summary>Put a new component of a kind on it.</summary>
    /// <returns>The new component.</returns>
    public T Add<T>() where T : Behaviour, new() => Add(new T());

    /// <summary>Take a component off. Nothing happens when it is not on this object.</summary>
    /// <param name="behaviour">The component.</param>
    public void Remove(Behaviour behaviour)
    {
        if (!_behaviours.Remove(behaviour)) return;
        behaviour.Object = null!;
        if (behaviour is Collider) CollidersChanged();
    }

    /// <summary>Move a component up or down the list, which is the order they run in.</summary>
    internal void Reorder(int from, int to)
    {
        var b = _behaviours[from];
        _behaviours.RemoveAt(from);
        _behaviours.Insert(to, b);
        if (b is Collider) CollidersChanged();
    }

    private void CollidersChanged()
    {
        if (Colliding is not null) Colliding.VolumesStamp = -1;
        Scene?.CollidersChanged();
    }

    /// <summary>Take it, and all that hangs on it, out of the scene at the end of this update.</summary>
    public void Destroy() => Scene.Destroy(this);

    /// <summary>
    /// Move by <paramref name="delta"/>, stopping at solid <see cref="Collider"/>s and sliding along them. What has a
    /// <see cref="Body"/> is pushed. Without a collider of its own the object just moves. Returns which directions were blocked.
    /// </summary>
    /// <param name="delta">How far, in units.</param>
    /// <returns>What was in the way.</returns>
    public Blocked Move(Vector3 delta) => Collisions.Move(this, delta);

    /// <summary>Move in a 2D scene, stopping at solid <see cref="Collider"/>s and sliding along them.</summary>
    /// <param name="delta">How far, in units.</param>
    /// <returns>What was in the way.</returns>
    public Blocked Move(Vector2 delta) => Move(new Vector3(delta, 0));

    /// <summary>
    /// Move like something with feet: it goes up and down slopes of at most 50 degrees at an even pace, stands still on
    /// them, and slides off steeper ones. For this y is up, and <paramref name="step"/>.Y is how far it falls or jumps.
    /// </summary>
    /// <param name="stepHeight">It goes up and down steps that are no higher than this as if they were not there.</param>
    /// <remarks>What it stands on takes it along when that moves or turns.</remarks>
    /// <returns><see cref="Blocked.Below"/> when it stands on something.</returns>
    /// <param name="step">How far, in units. Its y is a jump or a fall.</param>
    /// <returns>What was in the way.</returns>
    public Blocked Walk(Vector3 step, float stepHeight = 0) => Collisions.Walk(this, step, stepHeight);

    /// <summary>The last <see cref="Walk"/> ended on the ground, so the next one follows it downhill.</summary>
    internal bool Standing;
    /// <summary>The last <see cref="Walk"/> did not end on the ground: it jumps or falls.</summary>
    public bool InTheAir { get; internal set; }
    internal bool Rising;
    internal Collisions.Ground? StandsOn;
    /// <summary>How far what it stands on takes it along in a step, evened out, and how far that was altogether.</summary>
    internal Vector3 Carried, Ridden;
    internal Collisions.Made? Colliding;

    public override string ToString() => Name;
}

/// <summary>What stopped a <see cref="SceneObject.Move(Vector3)"/>.</summary>
[Flags]
public enum Blocked
{
    /// <summary>Nothing was in the way.</summary>
    None = 0,
    /// <summary>Something to the left or right.</summary>
    X = 1,
    /// <summary>Something above.</summary>
    Above = 2,
    /// <summary>Something below: it is standing on it.</summary>
    Below = 4,
    /// <summary>Something in front or behind (3D).</summary>
    Z = 8,
}
