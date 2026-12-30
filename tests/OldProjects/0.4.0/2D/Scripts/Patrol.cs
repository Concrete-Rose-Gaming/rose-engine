// Goes back and forth, and sends a player it touches back to the start.
public partial class Patrol : Behaviour
{
    [DataTip("How far it goes from where it stands in the scene.")]
    public Vector3 Distance = new(200, 0, 0);
    [DataRange(0.1f, 60)] [DataTip("How long it takes to go there and back.")]
    public float Seconds = 3;

    private Vector3 _start;
    private float _time;

    public override void Start() => _start = Object.Position;

    public override void FixedUpdate(float seconds)
    {
        _time += seconds;
        var way = (1 - MathF.Cos(_time / Seconds * MathF.Tau)) / 2; // 0 to 1 and back, slowing at the ends
        Object.Position = _start + Distance * way;
    }

    public override void OnTouch(SceneObject other) => other.Get<Respawn>()?.GoBack();
}
