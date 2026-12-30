// Something to collect. It goes away when the player touches it.
public partial class Coin : Behaviour
{
    [DataTip("Heard when it is collected.")]
    public AssetId Sound;

    // Any object with a Player Control counts as the player.
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Audio.Play(Sound);
        Object.Destroy();
        Log.Info($"{Scene.All<Coin>().Count()} coins left");
    }
}
