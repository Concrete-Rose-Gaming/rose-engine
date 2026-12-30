using System.Numerics;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>
/// Lets physics move the object: it falls, tumbles, bounces, and is pushed by others. It needs a solid
/// <see cref="Collider"/>, on itself or on what hangs on it. Leave it off walls and floors, which stay where they are, and
/// off things that <see cref="PlayerControl"/> or a script moves.
/// </summary>
public sealed partial class Body : Behaviour
{
    /// <summary>A player pushes 1 at walking pace, 2 at half of that. A heavy thing shoves a light one aside.</summary>
    [DataTip("A player pushes 1 at walking pace, 2 at half of that. A heavy thing shoves a light one aside."), DataRange(0.01f, 10000)]
    public float Mass = 1;
    /// <summary>How strongly it falls. 1 is normal, 0 floats: use that for things seen from above.</summary>
    [DataTip("How strongly it falls. 1 is normal, 0 floats: use that for things seen from above."), DataRange(-10, 10)]
    public float Weight = 1;
    /// <summary>0 lands dead, 1 bounces back up to where it came from.</summary>
    [DataTip("0 lands dead, 1 bounces back up to where it came from."), DataRange(0, 1)]
    public float Bounce;
    /// <summary>How well it grips what it slides over. 0 is ice.</summary>
    [DataTip("How well it grips what it slides over. 0 is ice."), DataRange(0, 2)]
    public float Friction = 0.5f;
    /// <summary>How quickly it slows down by itself, in air or seen from above. 0 never does, 5 stops in about a second.</summary>
    [DataTip("How quickly it slows down by itself, in air or seen from above. 0 never does, 5 stops in about a second."), DataRange(0, 100)]
    public float Drag;
    /// <summary>Whether it can tip over and roll.</summary>
    [DataTip("Whether it can tip over and roll.")]
    public bool Tumbles = true;
    /// <summary>Set it to throw the object; read it for how fast it goes.</summary>
    [DataTip("Units per second. What it starts with, and while playing, how fast it goes.")]
    public Vector3 Velocity;
}
