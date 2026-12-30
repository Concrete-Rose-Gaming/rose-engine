// Puts the player, or a crate, back at the start after a fall.
public partial class Respawn : Behaviour
{
    [DataTip("Lower than this counts as fallen.")]
    public float FallLimit = -600;

    private Vector3 _start, _turn;

    public override void Start() => (_start, _turn) = (Object.Position, Object.Rotation);

    public override void FixedUpdate(float seconds)
    {
        if (Object.Position.Y < FallLimit) GoBack();
    }

    public void GoBack()
    {
        (Object.Position, Object.Rotation) = (_start, _turn);
        // What physics moves would go on falling as fast as before.
        if (Object.Get<Body>() is { } body) body.Velocity = Vector3.Zero;
    }
}
