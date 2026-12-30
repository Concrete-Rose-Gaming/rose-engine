// Goes up while all plates that name it are down.
public partial class Gate : Behaviour
{
    [DataTip("How far it goes.")]
    public float Rise = 2.4f;
    public float Speed = 2;
    public AssetId Sound;

    private float _start;
    private bool _open;

    public override void Start() => _start = Object.Position.Y;

    public override void FixedUpdate(float seconds)
    {
        var plates = Scene.All<Plate>().Where(p => p.Gate == Object.Name).ToList();
        var open = plates.Count > 0 && plates.All(p => p.Down);
        if (open != _open) Audio.PlayAt(Sound, Object.WorldPosition, reach: 15);
        _open = open;
        var to = _start + (open ? Rise : 0);
        Object.Position.Y += Math.Clamp(to - Object.Position.Y, -Speed * seconds, Speed * seconds);
    }
}
