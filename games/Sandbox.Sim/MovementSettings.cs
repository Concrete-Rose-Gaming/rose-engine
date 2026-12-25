using System.Numerics;
using Rose.Data;

namespace Sandbox.Sim;

/// <summary>
/// How creatures move: <c>Content/Settings/movement.asset</c>, a data asset. The server and the predicting client must
/// agree on it: the server has the file embedded (see <see cref="PlayerMovement.Settings"/>), the client reads it from its
/// content. In listen mode they share the object, and a change in the inspector (F1, Windows, Data) moves both at once.
/// </summary>
[DataAsset]
public sealed partial class MovementSettings : DataAsset
{
    [DataTip("Pixels per second with the stick pushed all the way")]
    [DataRange(0, 800)]
    public float Speed = 240f;

    [DataTip("Creatures stay within this far of the middle of the arena")]
    public Vector2 ArenaHalfSize = new(600f, 330f);
}
