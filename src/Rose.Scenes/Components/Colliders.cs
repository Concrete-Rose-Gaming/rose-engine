using System.Numerics;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>
/// The space an object takes up for others. Solid ones stop whatever moves; others only report being touched, like a coin
/// or a doorway. It turns and grows with the object. An object can have several.
/// </summary>
public abstract partial class Collider : Behaviour
{
    /// <summary>Where its middle is, from the object's. Before the object's scale.</summary>
    [DataTip("Where its middle is, from the object's. Before the object's scale.")]
    public Vector3 Offset;
    /// <summary>Stops moving objects. Turn it off for things to touch or walk into, like coins.</summary>
    [DataTip("Stops moving objects. Turn it off for things to touch or walk into, like coins.")]
    public bool Solid = true;

    /// <summary>All that says how big it is.</summary>
    internal abstract Vector3 Measures { get; }
}

/// <summary>A box: walls, floors, crates, and with the object turned, ramps.</summary>
public sealed partial class BoxCollider : Collider
{
    /// <summary>Before the object's scale. In 2D only x and y count.</summary>
    [DataTip("Before the object's scale. In 2D only x and y count.")]
    public Vector3 Size = new(64, 64, 1);
    internal override Vector3 Measures => Size;
}

/// <summary>A box with a sloping top, which can be walked up: it climbs forwards, like the Ramp shape, and in 2D to the right.</summary>
public sealed partial class RampCollider : Collider
{
    /// <summary>Before the object's scale. In 2D only x and y count.</summary>
    [DataTip("Before the object's scale. In 2D only x and y count.")]
    public Vector3 Size = new(64, 64, 1);
    internal override Vector3 Measures => Size;
}

/// <summary>A ball, or in 2D a circle.</summary>
public sealed partial class BallCollider : Collider
{
    /// <summary>Before the object's scale. A ball stays round: the largest side of the scale counts.</summary>
    [DataTip("Before the object's scale. A ball stays round: the largest side of the scale counts.")]
    public float Radius = 32;
    internal override Vector3 Measures => new(Radius);
}

/// <summary>An upright post with round ends. It slips past corners and over small steps, which suits people and animals.</summary>
public sealed partial class CapsuleCollider : Collider
{
    /// <summary>Before the object's scale.</summary>
    [DataTip("Before the object's scale.")]
    public float Radius = 24;
    /// <summary>From end to end, with the round ends. Before the object's scale.</summary>
    [DataTip("From end to end, with the round ends. Before the object's scale.")]
    public float Height = 64;
    internal override Vector3 Measures => new(Radius, Height, 0);
}
