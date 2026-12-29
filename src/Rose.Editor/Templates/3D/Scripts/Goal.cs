// The end of the level: opens once every coin is collected.
public partial class Goal : Behaviour
{
    [DataTip("The scene to go to. Empty starts this one again.")]
    public string NextScene = "";
    [DataTip("Heard when the level is finished. It rings on into the next scene.")]
    public AssetId Sound;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        var left = Scene.All<Coin>().Count();
        if (left > 0)
        {
            Log.Info($"Collect the other {left} coins first");
            return;
        }
        Audio.Play(Sound);
        Scene.Load(NextScene.Length > 0 ? NextScene : Scene.Name);
    }
}
