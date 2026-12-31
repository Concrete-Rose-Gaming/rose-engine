using System.Numerics;
using Rose.Data;
using Rose.Formats;
using Rose.Gpu;
using Rose.Render;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>Throws while it is made, as a script does that reads the scene in its constructor.</summary>
public partial class BornBroken : Behaviour
{
    public static bool Breaks;
    public int Kept = 1;
    public BornBroken() { if (Breaks) _ = Object.Name; }
}

public partial class Removes : Behaviour
{
    public Behaviour? What;
    public bool AtStart, OnPressed;
    public int Updates;
    public override void Start() { if (AtStart) Object.Remove(this); }
    public override void Update(float seconds) { Updates++; if (!OnPressed && What is { Object: not null } w) w.Object.Remove(w); }
    public override void OnPress() { if (OnPressed && What is { Object: not null } w) w.Object.Remove(w); }
}

/// <summary>What once ended the program, or the game of everybody in it.</summary>
public sealed class CrashTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-crash-").FullName;
    private readonly Input _input = new();
    private readonly List<string> _errors = new();
    private readonly SceneHost _host;
    private readonly Scene _scene;

    public CrashTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Manifest.FileName))) new Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
        _host.Saves.Folder = Path.Combine(_folder, "Saves");
        _scene = new Scene(_host) { Name = "test" };
    }

    public void Dispose()
    {
        BornBroken.Breaks = false;
        Directory.Delete(_folder, recursive: true);
    }

    private ScenePlayer Play()
    {
        var player = new ScenePlayer(_scene, _ => throw new FileNotFoundException(), _errors.Add);
        Frame(player);
        return player;
    }

    private static void Frame(ScenePlayer player) { player.FixedUpdate(1 / 60f); player.Update(1 / 60f); }

    private void Mouse(ScenePlayer player, bool down)
    {
        _input.SetPointer(new Vector2(130, 28));
        _input.SetMouseButton(MouseButton.Left, down);
        Frame(player);
    }

    [Fact]
    public void AFrameThatCannotBeShownIsTriedAgainButNotForEver()
    {
        var failures = new PresentFailures();
        var problem = new IOException("no picture");
        for (var i = 0; i < PresentFailures.Most; i++) failures.Failed(problem);
        failures.Worked();
        for (var i = 0; i < PresentFailures.Most; i++) failures.Failed(problem);
        Assert.Same(problem, Assert.Throws<IOException>(() => failures.Failed(problem)));
    }

    [Fact]
    public void TooMuchForOneFrameSaysSo()
    {
        Assert.Equal(16, StagingUploader.NextOffset(3, 100));
        Assert.Contains("2 GB", Assert.Throws<InvalidOperationException>(() => StagingUploader.NextOffset(1_200_000_000, 1_200_000_000)).Message);
    }

    [Fact]
    public void AScriptThatFailsWhileItIsMadeIsKeptAndDoesNothing()
    {
        _scene.Add("a").Add(new BornBroken { Kept = 7 });
        var text = SceneFile.Write(_scene);
        var warnings = new List<string>();
        BornBroken.Breaks = true;
        var scene = SceneFile.Read(text, _host, "test", warnings.Add);
        Assert.Contains("fails while it is made", Assert.Single(warnings));
        Assert.IsType<MissingBehaviour>(Assert.Single(scene.Objects[0].Behaviours));
        // Once it is put right it has its values back.
        BornBroken.Breaks = false;
        Assert.Equal(7, SceneFile.Read(SceneFile.Write(scene), _host, "test").Objects[0].Get<BornBroken>()!.Kept);
    }

    [Theory]
    [InlineData("\"position\": [", "\"position\": [1, 2], \"was\": [")]
    [InlineData("\"background\": [", "\"background\": [1], \"was\": [")]
    public void ASceneWithTooFewNumbersIsRefused(string from, string to)
    {
        _scene.Add("a").Position = new Vector3(1, 2, 3);
        var text = SceneFile.Write(_scene);
        Assert.Contains(from, text);
        Assert.Throws<InvalidDataException>(() => SceneFile.Read(text.Replace(from, to), _host, "test"));
    }

    [Fact]
    public void AButtonMayGoWhileItIsHeldAndWhenItIsPressed()
    {
        var button = _scene.Add("a").Add(new Button { Does = ButtonAction.SaveGame });
        var remover = _scene.Add("b").Add(new Removes());
        var player = Play();
        Mouse(player, down: true);
        remover.What = button;
        Mouse(player, down: true);
        Mouse(player, down: false);
        Assert.Null(button.Object);
        Assert.False(_scene.HasGame()); // it was gone before it was let go of

        button = _scene.Add("c").Add(new Button { Does = ButtonAction.SaveGame });
        button.Object.Add(new Removes { OnPressed = true, What = button });
        Frame(player);
        Mouse(player, down: true);
        Mouse(player, down: false);
        Assert.Null(button.Object);
        Assert.True(_scene.HasGame()); // it was pressed, so it does what it is for
        Assert.Empty(_errors);
    }

    [Fact]
    public void NothingWhereAWordShouldBeIsNoWord()
    {
        var button = _scene.Add("a").Add(new Button { Does = ButtonAction.LoadGame, Target = null! });
        var box = _scene.Add("b").Add(new TextBox { Text = null!, Holds = TextBoxUse.PlayerName });
        box.Object.Position = new Vector3(0, 300, 0);
        var picture = _scene.Add("c").Add(new CameraPicture { Camera = null! });
        var player = Play();
        box.Text = null!;
        box.StartTyping();
        Frame(player);
        Assert.False(button.Usable);
        Assert.Null(picture.Source);
        Assert.Empty(_errors);
    }

    [Fact]
    public void EveryButtonActionIsThere()
    {
        // A new one without a line in the table would do nothing.
        foreach (var action in Enum.GetValues<ButtonAction>())
            Assert.True(action == ButtonAction.Nothing || ButtonActions.Knows(action), action.ToString());
    }

    [Fact]
    public void AComponentTakenOffIsNotAFault()
    {
        var itself = _scene.Add("a").Add(new Removes { AtStart = true });
        var o = _scene.Add("b");
        var first = o.Add(new Removes());
        var second = o.Add(new Removes());
        var player = Play();
        first.What = second;
        var before = second.Updates;
        Frame(player);
        Frame(player);
        Assert.Equal(before, second.Updates);
        Assert.False(second.Faulted || itself.Faulted);
        Assert.Empty(_errors);
        _scene.Role = SceneRole.Server;
        Assert.False(_scene.Runs(second)); // on a server this ended the game for all
    }

    [Fact]
    public void ABodyWithImpossibleNumbersStillFalls()
    {
        _scene.Is3D = true;
        var o = _scene.Add("a");
        o.Position = new Vector3(0, 80, 0);
        o.Add(new BoxCollider());
        o.Add(new Body { Friction = float.PositiveInfinity, Bounce = float.NaN, Drag = float.NaN, Weight = float.NaN, Mass = float.NaN });
        var floor = _scene.Add("floor");
        floor.Add(new BoxCollider());
        floor.Scale = new Vector3(1e8f, 1, 1e8f);
        var player = Play();
        for (var i = 0; i < 300; i++) Frame(player);
        Assert.InRange(o.Position.Y, 63.9f, 64.1f); // on the floor, however wide that is: both are 64 high
        Assert.Empty(_errors);
    }

    [Fact]
    public void ASavedGameIsForOne()
    {
        Assert.True(_scene.SaveGame());
        _scene.Role = SceneRole.Player;
        _scene.LoadGame();
        Assert.Null(_scene.NextGame);
        _scene.Role = SceneRole.Alone;
        _scene.LoadGame();
        Assert.NotNull(_scene.NextGame);
    }

    [Fact]
    public void WhatIsHungOnSomethingGoneGoesWithIt()
    {
        var (parent, child) = (_scene.Add("a"), _scene.Add("b"));
        var player = Play();
        parent.Destroy();
        child.SetParent(parent);
        Assert.True(child.Destroyed);
        Frame(player);
        Assert.Empty(_scene.Objects);
    }

    [Fact]
    public void WithoutAScreenItSaysSo()
    {
        Assert.False(_host.HasScreen);
        Assert.Contains("server", Assert.Throws<InvalidOperationException>(() => _host.Renderer).Message);
        Assert.Throws<InvalidOperationException>(() => _host.Assets);
    }

    [Theory]
    [InlineData(250, true)]
    [InlineData(20_000, false)]
    public void GroupsInsideGroupsHaveAnEnd(int deep, bool fine)
    {
        var file = new AsepriteWriter(4, 4).Frame();
        for (var i = 0; i < deep; i++) file.Layer("g", type: 1, level: i);
        if (fine) Forge.Aseprite.Parse(file.ToArray());
        else Assert.Contains("groups", Assert.Throws<InvalidDataException>(() => Forge.Aseprite.Parse(file.ToArray())).Message);
    }

    [Fact]
    public void AFileIsReplacedWholeOrNotAtAll()
    {
        var path = Path.Combine(_folder, "a.txt");
        AtomicFile.WriteAllText(path, "one");
        AtomicFile.WriteAllText(path, "two");
        Assert.Equal("two", File.ReadAllText(path));
        Directory.CreateDirectory(path + ".new"); // in the way, as a full disk would be
        Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(path, "three"));
        Assert.Equal("two", File.ReadAllText(path));
        Directory.Delete(path + ".new");
    }

    [Fact]
    public void LookingAtAScriptDoesNotChangeIt()
    {
        string? text = null;
        List<int>? list = null;
        var seen = new Editor.StateList(_scene);
        seen.Field("text", ref text!);
        seen.List("list", ref list!, static (IDataVisitor v, string label, ref int i) => v.Field(label, ref i));
        Assert.Null(text);
        Assert.Null(list);
        Assert.Equal([("text", "(nothing)"), ("list", "0 things")], seen.Lines);
    }
}
