// The big lamp in the middle of town. With the three embers it burns again, and the night is over.
public partial class GreatLamp : Near
{
    [DataTip("The menu that ends the game.")]
    public string EndMenu = "The end";
    public AssetId LitSound;

    private float _until = -1;

    public override bool Usable => !Story.Has(Scene, Story.LampIsLit);

    public override void Start()
    {
        if (Usable) return;
        Shine(true);
        Scene.All<Dawn>().FirstOrDefault()?.Break(0);
    }

    public override void Use(Hero hero)
    {
        var embers = Story.Embers(Scene);
        if (embers < Story.EmberNames.Length)
        {
            SpeechBox.Say(Scene, "", embers == 0 ? "The glass is cold. Three embers used to burn in there." : $"Room for three embers. You have {embers}.");
            return;
        }
        Story.Give(Scene, Story.LampIsLit);
        Audio.Play(LitSound);
        Shine(true);
        Scene.All<Dawn>().FirstOrDefault()?.Break(6);
        _until = 7;
    }

    public override void Update(float seconds)
    {
        if (_until < 0) return;
        _until -= seconds;
        if (_until >= 0) return;
        Scene.SaveGame();
        Scene.OpenMenu(EndMenu);
    }

    private void Shine(bool on)
    {
        foreach (var part in Object.Children.Where(c => c.Name == "Fire")) part.Active = on;
    }
}
