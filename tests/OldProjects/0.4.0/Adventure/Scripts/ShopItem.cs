// On a button in a shop: takes coins, and counts up something that the hero's script asks for.
public partial class ShopItem : Behaviour
{
    public string Title = "One more heart";
    public int Price = 10;
    [DataTip("What it adds to: \"hearts\", or \"reach\" for the lantern.")]
    public string Adds = "hearts";
    [DataTip("How often it can be bought.")]
    public int Most = 1;
    public AssetId Sound;

    public override bool RunsWhilePaused => true;

    public override void Update(float seconds)
    {
        var button = Object.Get<Button>()!;
        button.Text = Scene.Progress.Get(Adds, 0) >= Most ? $"{Title}: sold out" : $"{Title}: {Price} coins";
        button.TextColor.W = Scene.Progress.Get(Adds, 0) < Most && Story.Coins(Scene) >= Price ? 1 : 0.4f;
    }

    public override void OnPress()
    {
        var has = Scene.Progress.Get(Adds, 0);
        if (has >= Most || Story.Coins(Scene) < Price) return;
        Story.AddCoins(Scene, -Price);
        Scene.Progress.Set(Adds, has + 1);
        // A new heart is a full one.
        if (Adds == "hearts" && Scene.All<Hero>().FirstOrDefault() is { } hero) hero.Health = hero.MostHealth;
        Audio.Play(Sound);
    }
}
