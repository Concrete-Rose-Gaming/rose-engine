// Something to collect. On a server it is there once for everybody, so only the first to touch it gets it.
public partial class Coin : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<Collector>() is not { } collector) return;
        collector.Coins++;
        Object.Destroy();
        Scene.Find("Coins")?.Get<CoinMaker>()?.Collected();
    }
}
