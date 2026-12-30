// A plate in the floor that goes down while somebody or a crate stands on it.
public partial class Plate : Behaviour
{
    [DataTip("The name of the gate it opens. A gate with several plates needs all of them down.")]
    public string Gate = "Gate";
    public AssetId Sound;

    private readonly List<SceneObject> _on = [];
    private float _start;

    public bool Down => _on.Count > 0;

    public override void Start() => _start = Object.Position.Y;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<Hero>() is null && other.Get<Body>() is null) return;
        if (!Down) Audio.PlayAt(Sound, Object.WorldPosition, reach: 15);
        _on.Add(other);
    }

    public override void OnLeave(SceneObject other) => _on.Remove(other);

    public override void Update(float seconds)
    {
        _on.RemoveAll(o => o.Destroyed);
        Object.Position.Y += ((Down ? _start - 0.07f : _start) - Object.Position.Y) * MathF.Min(1, seconds * 12);
    }
}
