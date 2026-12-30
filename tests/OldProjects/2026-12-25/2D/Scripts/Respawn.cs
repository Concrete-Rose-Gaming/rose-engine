// Puts the player back at the start after a fall.
public partial class Respawn : Behaviour
{
    [DataTip("Lower than this counts as fallen.")]
    public float FallLimit = -600;

    private Vector3 _start;

    public override void Start() => _start = Object.Position;

    public override void FixedUpdate(float seconds)
    {
        if (Object.Position.Y < FallLimit) GoBack();
    }

    public void GoBack() => Object.Position = _start;
}
