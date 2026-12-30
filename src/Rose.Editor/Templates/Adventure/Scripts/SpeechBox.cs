// Shows what somebody says, letter by letter and page by page. It is on the button of the menu called Speech, in the prefab Screen. The
// game stands still while a menu is open, so it says that it runs all the same.
public partial class SpeechBox : Behaviour
{
    [DataTip("Letters in a second.")]
    public float Speed = 55;
    public AssetId LetterSound;

    private List<string> _pages = [];
    private int _page;
    private float _letters;
    private string _gives = "", _menu = "";

    public override bool RunsWhilePaused => true;

    public static void Say(Scene scene, string speaker, string text, string gives = "", string thenMenu = "")
    {
        if (scene.All<SpeechBox>().FirstOrDefault() is not { } box) return;
        box._pages = text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (box._pages.Count == 0) return;
        (box._page, box._letters, box._gives, box._menu) = (0, 0, gives, thenMenu);
        scene.Find("Speaker")!.Get<ScreenText>()!.Text = speaker;
        scene.OpenMenu("Speech");
    }

    public override void Update(float seconds)
    {
        if (Scene.OpenedMenu != "Speech" || _page >= _pages.Count) return;
        var text = _pages[_page];
        var before = (int)_letters;
        _letters = MathF.Min(text.Length, _letters + Speed * seconds);
        if ((int)_letters / 4 != before / 4) Audio.Play(LetterSound, pitch: 0.9f + _letters % 5 * 0.05f);
        Scene.Find("Words")!.Get<ScreenText>()!.Text = text[..(int)_letters];
        Object.Get<Button>()!.Text = _page + 1 < _pages.Count ? "Go on" : "All right";
        if (Input.Button("Use").TakePress()) OnPress();
    }

    // The first press shows the whole page, the next one turns it.
    public override void OnPress()
    {
        if (_page >= _pages.Count) return;
        if (_letters < _pages[_page].Length) { _letters = _pages[_page].Length; return; }
        _letters = 0;
        if (++_page < _pages.Count) return;
        Scene.CloseMenu();
        if (_gives.Length > 0 && !Story.Has(Scene, _gives))
        {
            Story.Give(Scene, _gives);
            Messages.Show(Scene, $"You have the {_gives}.");
        }
        if (_menu.Length > 0) Scene.OpenMenu(_menu);
    }
}
