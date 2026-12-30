using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

public partial class PressLog : Behaviour
{
    public int Presses, Updates;
    public float Slid = -1;
    public string Entered = "";
    public bool Throws, Always;
    public override bool RunsWhilePaused => Always;
    public override void Update(float seconds) => Updates++;
    public override void OnPress() { Presses++; if (Throws) throw new InvalidOperationException("broken"); }
    public override void OnSlide(float value) => Slid = value;
    public override void OnEnter(string text) => Entered += text + ";";
}

/// <summary>Things on the screen and menus, played without a window: the picture then counts as 1280 by 720.</summary>
public sealed class MenuTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-menus-").FullName;
    private readonly Input _input = new();
    private readonly List<string> _errors = new();
    private readonly SceneHost _host;
    private readonly Scene _scene;
    private bool _quit;

    public MenuTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input) { Quit = () => _quit = true };
        _scene = new Scene(_host) { Name = "test" };
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ScenePlayer Play(Func<string, Scene>? load = null)
    {
        var player = new ScenePlayer(_scene, load ?? (_ => throw new FileNotFoundException()), _errors.Add);
        Frame(player);
        return player;
    }

    private static void Frame(ScenePlayer player) { player.FixedUpdate(1 / 60f); player.Update(1 / 60f); }

    private void Tap(ScenePlayer player, Key key) { _input.SetKey(key, true); Frame(player); _input.SetKey(key, false); Frame(player); }

    private void Click(ScenePlayer player, float x, float y)
    {
        _input.SetPointer(new Vector2(x, y));
        _input.SetMouseButton(MouseButton.Left, true);
        Frame(player);
        _input.SetMouseButton(MouseButton.Left, false);
        Frame(player);
    }

    private T Put<T>(string name, T item, float x = 0, float y = 0, string? on = null) where T : Behaviour
    {
        var o = _scene.Add(name);
        if (on is not null) o.SetParent(_scene.Find(on), stay: false);
        o.Position = new Vector3(x, y, 0);
        return o.Add(item);
    }

    private PressLog Log(Behaviour on) => on.Object.Add(new PressLog());

    [Fact]
    public void KeepsToItsSpotOnTheScreen()
    {
        var corner = Put("a", new Panel { Spot = ScreenSpot.TopRight, Size = new(100, 40) }, -10, -20);
        Assert.Equal((new Vector2(1280 - 60, 720 - 40), new Vector2(100, 40), Vector2.One), corner.Place());
        var middle = Put("b", new Panel { Spot = ScreenSpot.Middle, Size = new(100, 40) }, 5, 6);
        middle.Object.Scale = new Vector3(2, 3, 1);
        Assert.Equal((new Vector2(645, 366), new Vector2(200, 120), new Vector2(2, 3)), middle.Place());
        Assert.Equal((new Vector2(640, 20), new Vector2(1280, 40), Vector2.One), Put("c", new Panel { Spot = ScreenSpot.Bottom, Size = new(0, 40) }).Place());
        Assert.Equal(1.5f, ScreenItem.Unit(new Vector2(1920, 1080)));
        Assert.Equal(0.5f, ScreenItem.Unit(new Vector2(480, 720))); // narrow: made to fit across
    }

    [Fact]
    public void KeepsToASpotOfWhatItHangsOn()
    {
        Put("box", new Panel { Spot = ScreenSpot.Middle, Size = new(400, 200), Layer = 2 }).Object.Scale = new Vector3(0.5f, 0.5f, 1);
        var title = Put("title", new Panel { Spot = ScreenSpot.Top, Size = new(100, 20), Layer = 1 }, 0, -10, on: "box");
        Assert.Equal((new Vector2(640, 360 + 50 - 10), new Vector2(50, 10), new Vector2(0.5f)), title.Place());
        Assert.Equal(new Vector2(200, 100), Put("all", new Panel { Size = default }, on: "box").Place().Size);
        Assert.Equal(3, title.FullLayer);
        Assert.Null(title.Menu);
        title.Object.Parent!.Add(new Menu());
        Assert.False(title.Shown);
        _scene.OpenMenu("box");
        Assert.True(title.Shown);
    }

    [Fact]
    public void ThePlayerTypesInATextBox()
    {
        var box = Put("name", new TextBox { Spot = ScreenSpot.Middle, Size = new(300, 50), MaxLength = 8 });
        var log = Log(box);
        var player = Play();
        var jump = _input.Button("Jump").Bind(Key.Space);
        Write("no");
        Assert.Equal("", box.Text);

        Click(player, 640, 360);
        Assert.True(box.IsTyping);
        Assert.True(_scene.Menus.TakesEscape);
        Write("Rosa");
        Tap(player, Key.Space); // the space itself comes as text
        Assert.False(jump.TakePress());
        Tap(player, Key.Left);
        Tap(player, Key.Backspace);
        Write("i\u0007");
        Assert.Equal("Roia", box.Text);
        Tap(player, Key.Home);
        Tap(player, Key.Delete);
        Tap(player, Key.End);
        Write("\U0001F339 long name");
        Assert.Equal("oia\U0001F339 lo", box.Text);
        for (var i = 0; i < 4; i++) Tap(player, Key.Backspace);
        Assert.Equal("oia", box.Text); // the rose goes in one
        Tap(player, Key.Enter);
        Assert.False(box.IsTyping);
        Assert.Equal("oia;", log.Entered);
        Assert.False(_scene.Menus.TakesEscape);
        Tap(player, Key.Space);
        Assert.True(jump.TakePress());

        // Escape and a click elsewhere end it as well, without telling anybody.
        box.StartTyping();
        Write("x");
        Tap(player, Key.Escape);
        Assert.False(_input.IsTyping);
        box.StartTyping();
        Click(player, 100, 100);
        Assert.False(_input.IsTyping);
        Assert.Equal("oia;", log.Entered);
        Assert.Empty(_errors);

        void Write(string text) { _input.Type(text); Frame(player); }
    }

    [Fact]
    public void AClickPressesTheButtonItBeganAndEndedOn()
    {
        var log = Log(Put("b", new Button { Spot = ScreenSpot.Middle, Size = new(100, 50) }));
        var player = Play();
        Click(player, 640, 360);
        Assert.Equal(1, log.Presses);
        Click(player, 800, 360);
        Assert.Equal(1, log.Presses);
        // Pressed on it and let go elsewhere: changed their mind.
        _input.SetPointer(new Vector2(640, 360));
        _input.SetMouseButton(MouseButton.Left, true);
        Frame(player);
        _input.SetPointer(new Vector2(900, 360));
        _input.SetMouseButton(MouseButton.Left, false);
        Frame(player);
        Assert.Equal(1, log.Presses);
        // Down and up between two frames.
        _input.SetPointer(new Vector2(640, 360));
        _input.SetMouseButton(MouseButton.Left, true);
        _input.SetMouseButton(MouseButton.Left, false);
        Frame(player);
        Assert.Equal(2, log.Presses);
    }

    [Fact]
    public void TheTopmostOfTwoButtonsIsPressed()
    {
        var under = Log(Put("under", new Button { Spot = ScreenSpot.Middle }));
        var over = Log(Put("over", new Button { Spot = ScreenSpot.Middle }));
        var player = Play();
        Click(player, 640, 360);
        Assert.Equal((0, 1), (under.Presses, over.Presses));
        under.Object.Get<Button>()!.Layer = 1;
        Click(player, 640, 360);
        Assert.Equal((1, 1), (under.Presses, over.Presses));
    }

    [Fact]
    public void EscapeOpensThePauseMenuAndTheGameStandsStill()
    {
        Put("Pause", new Menu { Escape = true });
        var text = Put("Title", new ScreenText(), on: "Pause");
        var still = Log(Put("game", new Panel()));
        var always = Log(Put("always", new Panel()));
        always.Always = true;
        var player = Play();
        Assert.False(text.Shown);
        Assert.True(_scene.Menus.TakesEscape);
        Tap(player, Key.Escape);
        Assert.Equal("Pause", _scene.OpenedMenu);
        Assert.True(text.Shown && _scene.StandsStill);
        var (updates, ran, seconds) = (still.Updates, always.Updates, _scene.Seconds);
        for (var i = 0; i < 10; i++) Frame(player);
        Assert.Equal((updates, ran + 10, seconds), (still.Updates, always.Updates, _scene.Seconds));
        Tap(player, Key.Escape);
        Assert.Null(_scene.OpenedMenu);
        Assert.True(still.Updates > updates);
    }

    [Fact]
    public void ScreenThingsUnderAMenuCannotBePressed()
    {
        var hud = Log(Put("hud", new Button { Spot = ScreenSpot.Middle }));
        Put("Pause", new Menu());
        var player = Play();
        _scene.OpenMenu("Pause");
        Click(player, 640, 360);
        Assert.Equal(0, hud.Presses);
        Assert.False(_scene.PointerOnMenu);
        _scene.CloseMenu();
        Assert.True(_scene.PointerOnMenu);
    }

    [Fact]
    public void ArrowsAndEnterWorkInAMenuButNotInTheGame()
    {
        var hud = Log(Put("hud", new Button { Spot = ScreenSpot.Top }));
        Put("Title", new Menu { OpenAtStart = true });
        Put("play", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.CloseMenu }, 0, 50, on: "Title");
        Put("more", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.OpenMenu, Target = "Options" }, 0, -50, on: "Title");
        Put("Options", new Menu());
        var volume = Put("slide", new Slider { Spot = ScreenSpot.Middle, Value = 0.5f }, on: "Options");
        var slid = Log(volume);
        var player = Play();
        Assert.Equal("Title", _scene.OpenedMenu);
        Tap(player, Key.Down);
        Tap(player, Key.Down); // stays on the last one
        Tap(player, Key.Enter);
        Assert.Equal("Options", _scene.OpenedMenu);
        Tap(player, Key.Right);
        Assert.Equal(0.6f, volume.Value, 3);
        Assert.Equal(0.6f, slid.Slid, 3);
        Tap(player, Key.Escape); // back, although neither menu opens with Escape
        Assert.Equal("Title", _scene.OpenedMenu);
        Tap(player, Key.Escape);
        Assert.Equal("Title", _scene.OpenedMenu);
        Assert.False(_scene.Menus.TakesEscape);
        Tap(player, Key.Enter); // the first is chosen when a menu shows
        Assert.Null(_scene.OpenedMenu);
        _input.SetPointer(new Vector2(640, 20)); // on the button at the top
        Frame(player);
        Tap(player, Key.Space);
        Assert.Equal(0, hud.Presses);
    }

    [Fact]
    public void SpaceInAMenuIsNotAlsoAJump()
    {
        var player = _scene.Add("Player");
        player.Add(new PlayerControl { Style = ControlStyle.Platformer });
        player.Add(new BoxCollider());
        var floor = _scene.Add("Floor");
        floor.Position = new Vector3(0, -64, 0);
        floor.Add(new BoxCollider { Size = new(500, 64, 1) });
        Put("Pause", new Menu { Escape = true });
        Put("go", new Button { Does = ButtonAction.CloseMenu }, on: "Pause");
        var playing = Play();
        for (var i = 0; i < 10; i++) Frame(playing);
        var height = player.Position.Y;
        Tap(playing, Key.Escape);
        _input.SetKey(Key.Space, true);
        for (var i = 0; i < 5; i++) Frame(playing);
        Assert.Null(_scene.OpenedMenu);
        Assert.Equal(height, player.Position.Y, 2);
        _input.SetKey(Key.Space, false);
        Tap(playing, Key.Space);
        Assert.True(player.Position.Y > height);
    }

    [Fact]
    public void ASliderFollowsTheMouseAndSetsTheVolume()
    {
        var slider = Put("s", new Slider { Spot = ScreenSpot.Middle, Size = new(200, 20), Controls = SliderUse.MusicVolume });
        var before = _host.Audio.GetVolume(SoundBus.Music);
        var player = Play();
        Assert.Equal(before, slider.Value);
        _input.SetPointer(new Vector2(590, 360));
        _input.SetMouseButton(MouseButton.Left, true);
        Frame(player);
        Assert.Equal(0.25f, slider.Value, 3);
        Assert.Equal(0.25f, _host.Audio.GetVolume(SoundBus.Music), 3);
        _input.SetPointer(new Vector2(100, 10)); // off it, still held
        Frame(player);
        Assert.Equal(0, slider.Value);
        _input.SetMouseButton(MouseButton.Left, false);
        Frame(player);
        player.Stop();
        Assert.Equal(before, _host.Audio.GetVolume(SoundBus.Music));
        slider.PlayerMovesIt = false;
        Click(player, 640, 360);
        Assert.Equal(0, slider.Value);
    }

    [Fact]
    public void ButtonsChangeSceneAndQuit()
    {
        var asked = "";
        Put("go", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.GoToScene, Target = "two" });
        Put("quit", new Button { Spot = ScreenSpot.Top, Does = ButtonAction.Quit });
        var player = Play(name => { asked = name; return new Scene(_host) { Name = name }; });
        Click(player, 640, 10);
        Assert.True(_quit);
        Click(player, 640, 360);
        Assert.Equal("two", asked);
        Assert.Equal("two", player.Scene.Name);
    }

    [Fact]
    public void ScriptThatFailsWhenPressedDoesNotStopTheButton()
    {
        Put("Shop", new Menu());
        var log = Log(Put("b", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.OpenMenu, Target = "Shop" }));
        log.Throws = true;
        var player = Play();
        Click(player, 640, 360);
        Assert.Single(_errors);
        Assert.Equal("Shop", _scene.OpenedMenu);
    }

    [Fact]
    public void AMenuThatGoesAwayLetsTheGameGoOn()
    {
        var menu = Put("Pause", new Menu());
        var player = Play();
        _scene.OpenMenu("Nothing"); // only a warning
        Assert.Null(_scene.OpenedMenu);
        _scene.OpenMenu("Pause");
        Assert.True(_scene.StandsStill);
        menu.Object.Destroy();
        Frame(player);
        Frame(player);
        Assert.False(_scene.StandsStill);
    }

    [Fact]
    public void ScreenComponentsAreSavedWithTheScene()
    {
        Put("b", new Button { Text = "Hi", Spot = ScreenSpot.BottomRight, Layer = 3, Does = ButtonAction.Quit });
        var back = SceneFile.Read(SceneFile.Write(_scene), _host, "test").Objects[0].Get<Button>()!;
        Assert.Equal(("Hi", ScreenSpot.BottomRight, 3, ButtonAction.Quit), (back.Text, back.Spot, back.Layer, back.Does));
    }
}
