// Puts a player who fell off the island back at the start.
public partial class Respawn : Behaviour
{
    [DataTip("Lower than this counts as fallen.")]
    public float FallLimit = -10;

    private Vector3 _start;

    public override void Start() => _start = Object.Position;

    public override void FixedUpdate(float seconds)
    {
        if (Object.Position.Y < FallLimit) Object.Position = _start;
    }
}
