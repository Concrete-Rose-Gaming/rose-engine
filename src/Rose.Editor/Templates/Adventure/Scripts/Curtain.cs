// A black panel over the whole screen that goes away when a scene begins, and comes back before the next one.
public partial class Curtain : Behaviour
{
    [DataTip("How long it takes, in seconds.")]
    public float Seconds = 0.6f;

    private string _next = "";
    private float _closed = 1;

    public override bool RunsWhilePaused => true;

    // With a message, it is shown in the scene that comes.
    public static void GoTo(Scene scene, string next, string message = "")
    {
        if (message.Length > 0) scene.Progress.Set("message", message);
        if (scene.All<Curtain>().FirstOrDefault() is not { } curtain) scene.Load(next);
        else if (curtain._next.Length == 0) (curtain._next, scene.Paused) = (next, true);
    }

    public override void Update(float seconds)
    {
        var closes = _next.Length > 0;
        _closed = Math.Clamp(_closed + (closes ? seconds : -seconds) / Seconds, 0, 1);
        Object.Get<Panel>()!.Color.W = _closed;
        if (closes && _closed >= 1) Scene.Load(_next);
    }

    // A saved game begins behind the curtain as well.
    public override void OnLoaded() => (_next, _closed) = ("", 1);
}
