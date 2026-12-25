using System.Numerics;

namespace Rose.Scenes;

/// <summary>Something in a scene: a name, a place, and the components that say what it is and does.</summary>
public sealed class SceneObject
{
    private readonly List<Behaviour> _behaviours = new();

    /// <summary>Its number in the scene file. It does not change when the object is renamed.</summary>
    public int Id { get; internal set; }
    public string Name = "Object";
    /// <summary>Off: not drawn, updated or touched. A template to <see cref="Scene.Spawn"/> copies of is usually off.</summary>
    public bool Active = true;
    /// <summary>In a 2D scene x is right, y is up and z only sorts (bigger is further back). In a 3D scene z goes forward.</summary>
    public Vector3 Position;
    /// <summary>In degrees around each axis. A 2D scene uses z only.</summary>
    public Vector3 Rotation;
    public Vector3 Scale = Vector3.One;

    public Scene Scene { get; internal set; } = null!;
    public bool Destroyed { get; internal set; }
    public IReadOnlyList<Behaviour> Behaviours => _behaviours;

    /// <summary>x and y of the position, for 2D.</summary>
    public Vector2 Position2D
    {
        get => new(Position.X, Position.Y);
        set => Position = new Vector3(value, Position.Z);
    }

    public Quaternion Orientation => Quaternion.CreateFromYawPitchRoll(Radians(Rotation.Y), Radians(Rotation.X), Radians(Rotation.Z));

    public Matrix4x4 World => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Orientation) * Matrix4x4.CreateTranslation(Position);

    private static float Radians(float degrees) => degrees * (MathF.PI / 180f);

    /// <summary>The first component of a kind, or null.</summary>
    public T? Get<T>() where T : Behaviour
    {
        foreach (var b in _behaviours)
            if (b is T t) return t;
        return null;
    }

    public T Add<T>(T behaviour) where T : Behaviour
    {
        ArgumentNullException.ThrowIfNull(behaviour);
        if (behaviour.Object is not null) throw new InvalidOperationException($"{behaviour.DataTypeName} is already on {behaviour.Object.Name}");
        behaviour.Object = this;
        _behaviours.Add(behaviour);
        return behaviour;
    }

    public T Add<T>() where T : Behaviour, new() => Add(new T());

    public void Remove(Behaviour behaviour)
    {
        if (_behaviours.Remove(behaviour)) behaviour.Object = null!;
    }

    /// <summary>Move a component up or down the list, which is the order they run in.</summary>
    internal void Reorder(int from, int to)
    {
        var b = _behaviours[from];
        _behaviours.RemoveAt(from);
        _behaviours.Insert(to, b);
    }

    /// <summary>Take it out of the scene at the end of this update.</summary>
    public void Destroy() => Scene.Destroy(this);

    /// <summary>
    /// Move by <paramref name="delta"/>, stopping at solid <see cref="BoxCollider"/>s and sliding along them. Without a
    /// collider of its own the object just moves. Returns which directions were blocked.
    /// </summary>
    public Blocked Move(Vector3 delta) => Collisions.Move(this, delta);

    public Blocked Move(Vector2 delta) => Move(new Vector3(delta, 0));

    public override string ToString() => Name;
}

/// <summary>What stopped a <see cref="SceneObject.Move(Vector3)"/>.</summary>
[Flags]
public enum Blocked
{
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
