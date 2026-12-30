// A coin to pick up. It stays gone: which ones were taken is remembered from scene to scene and in saved games.
public partial class Coin : Behaviour
{
    public int Worth = 1;
    public AssetId Sound;

    private string Taken => $"coin {Object.Id} of {Scene.Name}";

    public override void Start()
    {
        if (Story.Has(Scene, Taken)) Object.Destroy();
    }

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<Hero>() is null || Object.Destroyed) return;
        Story.Give(Scene, Taken);
        Story.AddCoins(Scene, Worth);
        Audio.Play(Sound);
        Object.Destroy();
    }
}
