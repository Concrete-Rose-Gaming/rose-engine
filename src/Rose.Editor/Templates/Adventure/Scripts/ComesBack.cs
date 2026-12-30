// Something that is needed, such as a crate for a plate: it can be put back where it began.
public partial class ComesBack : Behaviour
{
    private Vector3 _start, _turn;

    public override void Start() => (_start, _turn) = (Object.Position, Object.Rotation);

    public void GoBack()
    {
        (Object.Position, Object.Rotation) = (_start, _turn);
        // What physics moves would go on falling as fast as before.
        if (Object.Get<Body>() is { } body) body.Velocity = Vector3.Zero;
    }
}
