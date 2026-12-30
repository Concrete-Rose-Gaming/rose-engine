// The player: health, the lantern, and what can be done with things nearby. Player Control on the same object does the walking.
public partial class Hero : Behaviour
{
    [DataTip("How far the light of the lantern reaches when it is raised.")]
    public float Reach = 3;
    [DataTip("Seconds until it can be raised again.")]
    public float Rest = 0.9f;
    [DataTip("Seconds in which nothing can hurt the player again.")]
    public float SafeAfterHurt = 1.5f;
    public AssetId LanternSound;
    public AssetId HurtSound;

    private float _rest, _safe, _heal;
    private Vector3 _firm;   // where the player last stood on firm ground
    private bool _arrived;

    public int MostHealth => 3 + Scene.Progress.Get("hearts", 0);
    public int Health
    {
        get => Math.Min(MostHealth, Scene.Progress.Get("health", MostHealth));
        set => Scene.Progress.Set("health", Math.Clamp(value, 0, MostHealth));
    }

    // What the player could use now: the nearest thing that is close enough.
    public Near? Nearest { get; private set; }

    public bool OnSafeGround => Scene.All<HaintBlue>().Any(b => b.Covers(Object.WorldPosition));

    public override void Start()
    {
        // Come in through the door that leads to where the player was before.
        var from = Scene.Progress.Get("came from", "");
        var door = Scene.All<Doorway>().FirstOrDefault(d => d.LeadsTo == from);
        if (door is not null)
        {
            Object.WorldPosition = door.InFront;
            Object.Rotation.Y = door.Object.Rotation.Y;
        }
        if (Scene.Find("Camera") is { } camera) camera.Rotation = new Vector3(16, Object.Rotation.Y, 0);
        _firm = Object.WorldPosition;
    }

    public override void Update(float seconds)
    {
        if (!_arrived)
        {
            // Saved once everything else has started too, so that "Go on" on the title screen begins at this door.
            _arrived = true;
            Scene.SaveGame();
        }
        _rest -= seconds;
        _safe -= seconds;
        // It flickers while nothing can hurt it.
        if (Object.Get<Model3D>() is { } model) model.Color.W = _safe > 0 && _safe % 0.2f < 0.1f ? 0.35f : 1;
        if (Object.Children.FirstOrDefault(c => c.Name == "Lantern") is { } lantern) lantern.Active = Story.Has(Scene, Story.Lantern);

        Nearest = Scene.All<Near>().Where(n => n.Usable && n.DistanceTo(Object) <= n.Reach).MinBy(n => n.DistanceTo(Object));
        if (Input.Button("Use").TakePress()) Nearest?.Use(this);
        if (Input.Button("Lantern").TakePress() && _rest <= 0 && Story.Has(Scene, Story.Lantern)) RaiseLantern();

        // Haint blue is good for more than keeping haints out.
        _heal = OnSafeGround && Health < MostHealth ? _heal + seconds : 0;
        if (_heal > 2) (Health, _heal) = (Health + 1, 0);
    }

    public override void FixedUpdate(float seconds)
    {
        if (!Object.InTheAir && StandsFirm()) _firm = Object.WorldPosition;
    }

    // Not at an edge, and not on a raft that has gone on by the time it is needed.
    private bool StandsFirm()
    {
        foreach (var side in new[] { new Vector3(0.5f, 0, 0), new(-0.5f, 0, 0), new(0, 0, 0.5f), new(0, 0, -0.5f) })
            if (Scene.Look(Object.WorldPosition + side + new Vector3(0, 0.3f, 0), -Vector3.UnitY, 0.6f, Object) is not { } ground || ground.Object.Get<Ferry>() is not null) return false;
        return true;
    }

    private void RaiseLantern()
    {
        _rest = Rest;
        Audio.Play(LanternSound);
        var reach = Reach + Scene.Progress.Get("reach", 0);
        var light = Scene.Spawn("Lantern light", Object.WorldPosition + new Vector3(0, 0.5f, 0));
        light.Scale = new Vector3(reach * 2);
        foreach (var haint in Scene.All<Haint>().ToList())
            if (Vector3.Distance(haint.Object.WorldPosition, Object.WorldPosition) <= reach + haint.Width) haint.Strike(Object.WorldPosition);
    }

    public void Hurt(int hearts = 1)
    {
        if (_safe > 0) return;
        _safe = SafeAfterHurt;
        Health -= hearts;
        Audio.Play(HurtSound);
        if (Health > 0) return;
        // Nobody dies in this story: somebody always finds the player and carries them home.
        Health = MostHealth;
        Scene.Progress.Set("came from", "");
        Curtain.GoTo(Scene, "town", "You wake up by the big lamp. Somebody carried you home.");
    }

    public void FallIn()
    {
        Scene.Spawn("Splash", Object.WorldPosition);
        Object.WorldPosition = _firm + new Vector3(0, 0.1f, 0);
        Hurt();
    }
}
