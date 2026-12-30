using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>Saving a game in the middle and going on from there, as scripts see it.</summary>
public sealed class SaveTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-save-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;

    public SaveTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
        _host.Saves.Folder = Path.Combine(_folder, "Saves");
        _host.Prefabs.Folder = Directory.CreateDirectory(Path.Combine(_folder, "Prefabs")).FullName;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Scene NewScene(bool is3D = false) => new(_host) { Name = "level", Is3D = is3D };

    private static ScenePlayer Play(Scene scene, List<string>? errors = null) =>
        new(scene, _ => throw new FileNotFoundException("no such scene"), e => (errors ?? throw new Xunit.Sdk.XunitException(e)).Add(e));

    private static void Run(ScenePlayer player, float seconds)
    {
        for (var i = 0; i < seconds * 60 - 0.5f; i++) { player.Update(1 / 60f); player.FixedUpdate(1 / 60f); }
    }

    [Fact]
    public void EverythingAScriptRemembersComesBack()
    {
        var scene = NewScene();
        var friend = scene.Add("friend");
        var spin = friend.Add(new Spin());
        var script = scene.Add("me").Add(new Rememberer());
        var bare = scene.Add("other").Add(new Rememberer());
        var play = Play(scene);
        Run(play, 0.1f);
        script.Fill(friend, spin);
        var before = script.Tell();
        Assert.True(scene.SaveGame());
        Assert.Equal(before, script.Tell()); // saving changes nothing
        script.Forget();
        friend.Name = "someone else";
        Assert.NotEqual(before, script.Tell());

        scene.LoadGame();
        Run(play, 0.1f);
        Assert.NotSame(scene, play.Scene);
        Assert.Equal("level", play.Scene.Name);
        var back = play.Scene.Find("me")!.Get<Rememberer>()!;
        Assert.Equal(before, back.Tell());
        Assert.Same(play.Scene.Find("friend"), back.Friend);
        Assert.Equal((1, 1, 0), (script.Starts, back.Loads, back.Unsaved));
        Assert.Equal(bare.Tell(), play.Scene.Find("other")!.Get<Rememberer>()!.Tell());
    }

    /// <summary>It is asked of the scene each time, so it is no setting: it is not written, and nothing asks before there is a scene.</summary>
    [Fact]
    public void WhatAScriptWorksOutIsNotASetting()
    {
        var scene = NewScene();
        scene.Add("me").Add(new Wounded { Armor = 3 });
        var text = SceneFile.Write(scene);
        Assert.Contains("Armor", text);
        Assert.DoesNotContain("Health", text);
        var back = SceneFile.Read(text, _host, "level", w => Assert.Fail(w)).Find("me")!.Get<Wounded>()!;
        Assert.Equal((3, 100), (back.Armor, back.Health));
        back.Health = 40;
        Assert.Equal(40, back.Scene.Progress.Get("health", 0));
    }

    [Fact]
    public void TheGameGoesOnExactlyAsItWouldHave()
    {
        var scene = NewScene();
        void Box(string name, Vector3 at, Vector3 size, params Behaviour[] more)
        {
            var o = scene.Add(name);
            o.Position = at;
            o.Add(new BoxCollider { Size = size });
            foreach (var b in more) o.Add(b);
        }
        Box("floor", new(0, -20, 0), new(2000, 40, 1));
        Box("me", new(0, 200, 0), new(40, 40, 1), new PlayerControl { Style = ControlStyle.Platformer });
        Box("crate", new(200, 300, 0), new(40, 40, 1), new Body { Velocity = new(100, 0, 0), Tumbles = false });
        var play = Play(scene);
        Run(play, 0.2f);
        Assert.True(scene.SaveGame("in the air"));
        Run(play, 0.2f);
        var (me, crate) = (scene.Find("me")!.Position, scene.Find("crate")!.Position);
        Assert.InRange(me.Y, 21, 199);

        play.Scene.LoadGame("in the air");
        play.Update(0);
        Run(play, 0.2f);
        Assert.InRange(Vector3.Distance(me, play.Scene.Find("me")!.Position), 0, 0.01f);
        // A fifth of a pixel: a new body gets the fall of its first step at once, one that was falling in four parts.
        Assert.InRange(Vector3.Distance(crate, play.Scene.Find("crate")!.Position), 0, 0.2f);
        Assert.Equal(0.4, play.Scene.Seconds, 2);
    }

    [Fact]
    public void WhatIsGoneStaysGoneAndPrefabsKeepWhatHappenedToThem()
    {
        var maker = NewScene();
        var gun = maker.Add("Tower");
        gun.Add(new Spin { Speed = new(0, 0, 1) });
        var barrel = maker.Add("barrel");
        barrel.SetParent(gun);
        barrel.Add(new Rememberer());
        File.WriteAllText(Path.Combine(_host.Prefabs.Folder!, "Tower.prefab"), SceneFile.WritePrefab(gun));

        var scene = NewScene();
        scene.Add("coin");
        scene.Add("late").Active = false;
        scene.Find("coin")!.Add(new Rememberer());
        scene.FindTemplate("late")!.Add(new Rememberer());
        var one = scene.Spawn("Tower", new Vector2(5, 0));
        var play = Play(scene);
        Run(play, 0.1f);
        var two = scene.Spawn("Tower", new Vector2(9, 0));
        Run(play, 0.1f);
        one.Get<Spin>()!.Speed = new(0, 0, 77);
        two.Children.Single().Position = new(1, 2, 3);
        two.Children.Single().Get<Rememberer>()!.Fill(one, one.Get<Spin>()!);
        scene.Find("coin")!.Destroy();
        scene.SaveGame();
        scene.LoadGame();
        Run(play, 0.1f);

        var now = play.Scene;
        Assert.Null(now.Find("coin"));
        var towers = now.Objects.Where(o => o.Name == "Tower").ToList();
        Assert.Equal([5f, 9f], towers.Select(t => t.Position.X));
        Assert.Equal(77, towers[0].Get<Spin>()!.Speed.Z);
        Assert.Equal(new Vector3(1, 2, 3), towers[1].Children.Single().Position);
        Assert.Same(towers[0], towers[1].Children.Single().Get<Rememberer>()!.Friend);
        Assert.Equal("Tower", towers[1].Prefab);
        // It had not started when the game was saved, so it starts when it is switched on.
        now.FindTemplate("late")!.Active = true;
        Run(play, 0.1f);
        Assert.Equal((1, 0), (now.Find("late")!.Get<Rememberer>()!.Starts, now.Find("late")!.Get<Rememberer>()!.Loads));
        // New things get numbers of their own.
        now.Add("new");
        now.Spawn("Tower", default(Vector2));
        Assert.Equal(now.Objects.Count, now.Objects.Select(o => o.Id).Distinct().Count());
    }

    [Fact]
    public void ProgressLastsFromSceneToSceneAndIsPartOfTheSave()
    {
        var scene = NewScene();
        var play = new ScenePlayer(scene, name => new Scene(_host) { Name = name });
        scene.Progress.Set("gold", 5);
        scene.Progress.Set("name", "Rose");
        scene.Progress.Set("met the king", true);
        scene.Load("next");
        Run(play, 0.1f);
        Assert.Equal(("next", 5, 5f, "Rose", true), (play.Scene.Name, play.Scene.Progress.Get("gold", 0), play.Scene.Progress.Get("gold", 0f), play.Scene.Progress.Get("name", ""), play.Scene.Progress.Get("met the king", false)));
        play.Scene.SaveGame();
        play.Scene.Progress.Set("gold", 99);
        play.Scene.Progress.Set("extra", 1);
        play.Scene.LoadGame();
        Run(play, 0.1f);
        Assert.Equal((5, false), (play.Scene.Progress.Get("gold", 0), play.Scene.Progress.Has("extra")));
        Assert.Equal(3, play.Scene.Progress.Get("name", 3)); // of another kind
        Play(NewScene());
        Assert.Empty(_host.Progress.Names);
    }

    [Fact]
    public void SavedGamesAreListedReplacedAndDeleted()
    {
        var scene = NewScene();
        Assert.Empty(scene.SavedGames);
        Assert.False(scene.HasGame());
        Assert.True(scene.SaveGame("first"));
        Thread.Sleep(20);
        Assert.True(scene.SaveGame("second one"));
        Assert.Equal(["second one", "first"], scene.SavedGames.Select(g => g.Name));
        Assert.Equal("level", scene.SavedGames[0].Scene);
        Assert.InRange(DateTime.Now - scene.SavedGames[0].When, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Thread.Sleep(20);
        Assert.True(scene.SaveGame("first"));
        Assert.Equal(["first", "second one"], scene.SavedGames.Select(g => g.Name));
        scene.DeleteGame("first");
        scene.DeleteGame("never was");
        Assert.False(scene.HasGame("first"));
        Assert.Single(Directory.GetFiles(_host.Saves.Folder!));
    }

    [Theory]
    [InlineData("../out")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("")]
    [InlineData("dot.")]
    public void ANameNeverLeavesTheFolder(string name)
    {
        Assert.False(NewScene().SaveGame(name));
        Assert.False(Directory.Exists(_host.Saves.Folder));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{ "version": 99 }""")]
    [InlineData(null)]
    public void AGameThatCannotBeLoadedLeavesThisOneRunning(string? text)
    {
        if (text is not null)
        {
            Directory.CreateDirectory(_host.Saves.Folder!);
            File.WriteAllText(Path.Combine(_host.Saves.Folder!, "bad.save"), text);
        }
        var scene = NewScene();
        scene.Progress.Set("gold", 5);
        var errors = new List<string>();
        var play = Play(scene, errors);
        scene.Progress.Set("gold", 5);
        Assert.False(scene.HasGame("bad"));
        scene.LoadGame("bad");
        Run(play, 0.1f);
        Assert.Contains("'bad'", Assert.Single(errors));
        Assert.Same(scene, play.Scene);
        Assert.Equal(5, scene.Progress.Get("gold", 0));
    }

    [Fact]
    public void AnOldSaveStillLoadsAfterItsScriptsChanged()
    {
        var scene = NewScene();
        scene.Add("me").Add(new Rememberer());
        var play = Play(scene);
        Run(play, 0.1f);
        scene.Get().Fill(null, null);
        scene.SaveGame();
        var path = Path.Combine(_host.Saves.Folder!, "save.save");
        var text = File.ReadAllText(path);
        Assert.Contains("\"_count\"", text);
        File.WriteAllText(path, text.Replace("\"_count\"", "\"_renamed\"").Replace("\"_words\"", "\"_other\""));
        scene.LoadGame();
        Run(play, 0.1f);
        Assert.Equal(3.5f, play.Scene.Get().Speed);
        Assert.Equal(0, play.Scene.Get().Count);
    }

    /// <summary>A scene, a saved game and an animation from before the script and its fields were called something else.</summary>
    [Fact]
    public void WhatWasRenamedKeepsWhatItHad()
    {
        static string Before(string text) => text.Replace("Rose.Tests.Shopkeeper", "Rose.Tests.Trader").Replace("\"Gold\"", "\"Money\"").Replace("\"Name\": \"sword\"", "\"Label\": \"sword\"")
            .Replace("\"_visits", "\"_calls").Replace("\"_met", "\"_known").Replace("Shopkeeper.Gold", "Trader.Coins");
        var scene = NewScene();
        var o = scene.Add("shop");
        o.Add(new Shopkeeper { Gold = 40, Goods = [new ShopItem { Name = "sword", Price = 3 }] });
        o.Add(new Animations { Clips = [new AnimationClip { Name = "earn", Length = 1, Tracks = [new AnimationTrack { What = "Shopkeeper.Gold", Keys = [new AnimationKey { Value = new Vector4(7, 0, 0, 0) }] }] }] });
        var text = Before(SceneFile.Write(scene));
        Assert.Contains("Trader.Coins", text);
        var warnings = new List<string>();
        var again = SceneFile.Read(text, _host, "level", warnings.Add);
        Assert.Empty(warnings);
        var keeper = Assert.Single(again.All<Shopkeeper>());
        Assert.Equal((40, "sword", 3), (keeper.Gold, keeper.Goods[0].Name, keeper.Goods[0].Price));
        Assert.Contains("\"Gold\"", SceneFile.Write(again));

        var play = Play(again);
        Run(play, 0.1f);
        (keeper.Visits, keeper.Met["Ann"]) = ("two", 2);
        again.SaveGame();
        var path = Path.Combine(_host.Saves.Folder!, "save.save");
        File.WriteAllText(path, Before(File.ReadAllText(path)));
        again.LoadGame();
        Run(play, 0.1f);
        keeper = Assert.Single(play.Scene.All<Shopkeeper>());
        Assert.Equal((40, "two", 2), (keeper.Gold, keeper.Visits, keeper.Met["Ann"]));
        keeper.Object.Get<Animations>()!.Play("earn");
        Assert.Equal(7, keeper.Gold);
    }

    [Fact]
    public void WhatTouchedWhenItWasSavedIsNotTouchedAgain()
    {
        var scene = NewScene();
        var plate = scene.Add("plate");
        plate.Add(new BoxCollider { Solid = false });
        var log = plate.Add(new Rememberer());
        scene.Add("me").Add(new BoxCollider());
        var play = Play(scene);
        Run(play, 0.1f);
        Assert.Equal(1, log.Touches);
        scene.SaveGame();
        scene.LoadGame();
        Run(play, 0.1f);
        var now = play.Scene.Find("plate")!.Get<Rememberer>()!;
        Assert.Equal(1, now.Touches);
        play.Scene.Find("me")!.Position = new(500, 0, 0);
        Run(play, 0.1f);
        play.Scene.Find("me")!.Position = default;
        Run(play, 0.1f);
        Assert.Equal(2, now.Touches);
    }

    [Fact]
    public void ButtonsSaveLoadAndBeginAgain()
    {
        var scene = NewScene();
        var menu = scene.Add("menu");
        menu.Add(new Menu { OpenAtStart = true });
        void Button(string name, float y, ButtonAction does, string target = "")
        {
            var o = scene.Add(name);
            o.SetParent(menu);
            o.Position = new(0, y, 0);
            o.Add(new Button { Spot = ScreenSpot.Middle, Does = does, Target = target });
        }
        Button("save", 100, ButtonAction.SaveGame);
        Button("load", 0, ButtonAction.LoadGame);
        Button("new", -100, ButtonAction.NewGame, "level");
        var play = new ScenePlayer(scene, name => new Scene(_host) { Name = "new " + name }, e => throw new Xunit.Sdk.XunitException(e));
        Run(play, 0.1f);
        scene.Progress.Set("gold", 5);
        // Nothing is saved yet, so there is nothing to load: the keys pass over it.
        Press(Key.Down);
        Press(Key.Up);
        Press(Key.Enter);
        Assert.True(scene.HasGame());
        Press(Key.Down);
        scene.Progress.Set("gold", 6);
        Press(Key.Enter);
        Assert.NotSame(scene, play.Scene);
        Assert.Equal(5, play.Scene.Progress.Get("gold", 0));
        Assert.Null(play.Scene.OpenedMenu); // the game goes on, not its menu
        play.Scene.OpenMenu("menu");
        Press(Key.Down);
        Press(Key.Down);
        Press(Key.Enter);
        Assert.Equal("new level", play.Scene.Name);
        Assert.False(play.Scene.Progress.Has("gold"));

        void Press(Key key)
        {
            _input.SetKey(key, true);
            play.Update(1 / 60f);
            _input.SetKey(key, false);
            play.Update(1 / 60f);
        }
    }
}

internal static class SaveTestScene
{
    public static Rememberer Get(this Scene scene) => scene.Find("me")!.Get<Rememberer>()!;
}

/// <summary>One of every kind of thing a script can remember.</summary>
[DataWas("Trader")]
public partial class Shopkeeper : Behaviour
{
    [DataWas("Coins"), DataWas("Money")] public int Gold;
    public List<ShopItem> Goods = new();
    [DataWas("_calls")] private string? _visits;
    [DataWas("_known")] private Dictionary<string, int> _met = new();

    [DataIgnore] public string? Visits { get => _visits; set => _visits = value; }
    [DataIgnore] public Dictionary<string, int> Met => _met;
}

[DataStruct]
public partial struct ShopItem
{
    [DataWas("Label")] public string Name;
    public int Price;
}

public partial class Rememberer : Behaviour
{
    private enum Mood { Calm, Angry }

    public float Speed = 1;
    [DataIgnore] public SceneObject? Friend;
    [DataIgnore] public int Score { get; set; }
    public int Count { get => _count; }
    public int Hits { get; private set; }
    protected string? Said { get; set; }
    private int _count;
    private float _best = float.PositiveInfinity;
    private byte _small;
    private string _word = "";
    private string? _nothing = "something";
    private Vector3? _target;
    private bool? _maybe = true;
    private Mood _mood;
    private Spin? _spin;
    private int[] _numbers = [];
    private List<string>? _words;
    private readonly List<SceneObject> _friends = new();
    private readonly HashSet<int> _seen = new();
    private Dictionary<string, int> _bag = new();
    private readonly Dictionary<int, Vector2?> _places = new() { [7] = null };
    private List<List<float>> _deep = new();
    [DataIgnore] private int _unsaved;
    private Action? _cannotBeSaved;
    private readonly Random _norThis = new();

    public int Starts { get; private set; }
    public int Loads { get; private set; }
    public int Touches { get; private set; }
    public int Unsaved => _unsaved;

    public override void Start() => Starts++;
    public override void OnLoaded() => Loads++;
    public override void OnTouch(SceneObject other) => Touches++;

    public void Fill(SceneObject? friend, Spin? spin)
    {
        (Speed, Friend, Score, Hits, Said) = (3.5f, friend, 12, 3, "hi \"you\"");
        (_count, _best, _small, _word, _nothing, _target, _maybe, _mood, _spin) = (42, float.NegativeInfinity, 200, "wörd", null, new(1, 2, 3), null, Mood.Angry, spin);
        (_numbers, _words) = ([3, 1, 2], ["a", "b"]);
        if (friend is not null) _friends.AddRange([friend, friend]);
        _seen.UnionWith([5, 6]);
        _bag = new() { ["apple"] = 3, ["pear"] = 1 };
        _places.Clear();
        _places[1] = new(1, 2);
        _places[2] = null;
        _deep = [[1, 2], [], [3]];
        _unsaved = 9;
        _cannotBeSaved = Forget;
    }

    public void Forget() => (_count, _best, _word, _numbers, _deep, _target, Friend) = (_norThis.Next(1, 9), 0, "", [], [], null, null);

    public string Tell() => string.Join(" | ", Speed, Friend?.Id, Score, Hits, Said, _count, _best, _small, _word, _nothing ?? "null", _target, _maybe, _mood, _spin?.Object.Id,
        string.Join(",", _numbers), _words is null ? "null" : string.Join(",", _words), string.Join(",", _friends.Select(f => f.Id)), string.Join(",", _seen),
        string.Join(",", _bag), string.Join(",", _places), string.Join("/", _deep.Select(d => string.Join(",", d))), _cannotBeSaved is null ? "" : "");
}

public partial class Wounded : Behaviour
{
    public int Armor { get; set; }
    public int Health
    {
        get => Scene.Progress.Get("health", 100);
        set => Scene.Progress.Set("health", value);
    }
}
