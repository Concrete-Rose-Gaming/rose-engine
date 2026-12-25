// Something to collect. It goes away when the player touches it.
public partial class Coin : Behaviour
{
    // Any object with a Player Control counts as the player.
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Object.Destroy();
        Log.Info($"{Scene.All<Coin>().Count()} coins left");
    }
}
