// A line at the top of the screen that goes away by itself: what was found, what was bought.
public partial class Messages : Behaviour
{
    [DataTip("How long it stays, in seconds.")]
    public float Seconds = 4;

    private float _left;

    public static void Show(Scene scene, string text)
    {
        if (scene.All<Messages>().FirstOrDefault() is not { } line) return;
        line.Object.Get<ScreenText>()!.Text = text;
        line._left = line.Seconds;
    }

    public override void Start()
    {
        Object.Get<ScreenText>()!.Text = "";
        // One that the last scene left for this one.
        if (Scene.Progress.Get("message", "") is not { Length: > 0 } text) return;
        Scene.Progress.Forget("message");
        Show(Scene, text);
    }

    public override void Update(float seconds)
    {
        _left -= seconds;
        Object.Get<ScreenText>()!.Color.W = Math.Clamp(_left, 0, 1);
    }
}
