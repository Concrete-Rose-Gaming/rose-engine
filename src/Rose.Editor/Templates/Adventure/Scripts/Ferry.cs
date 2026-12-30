// Goes there and back for ever, and takes along who stands on it.
public partial class Ferry : Behaviour
{
    [DataTip("How far it goes from where it stands in the scene.")]
    public Vector3 Distance = new(5, 0, 0);
    [DataRange(0.5f, 60)] [DataTip("How long it takes to go there and back.")]
    public float Seconds = 8;

    private Vector3 _start;
    private float _time;

    public override void Start() => _start = Object.Position;

    public override void FixedUpdate(float seconds)
    {
        _time += seconds;
        // Slow at the ends, so that there is time to step on.
        var way = (1 - MathF.Cos(_time / Seconds * MathF.Tau)) / 2;
        Object.Position = _start + Distance * way;
    }
}
