using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>Writes down what it hears, and has something to share.</summary>
public sealed partial class Townsman : Behaviour
{
    [Shared] public int Gold = 5;
    [Shared] private string _mood = "calm";
    public int Secret = 7;
    [DataIgnore] public List<string> Heard = new();

    public override void OnJoin(Player player) => Heard.Add($"{player.Number} in");
    public override void OnQuit(Player player) => Heard.Add($"{player.Number} out");
    public override void OnAsked(Player player, string message) { Heard.Add($"{player.Number} asks {message}"); _mood = message; TellEveryone("ha"); }
    public override void OnTold(string message) => Heard.Add($"told {message}");
    public override void Update(float seconds) { if (!Heard.Contains("runs")) Heard.Add("runs"); }
    public string Mood => _mood;
}

/// <summary>Scenes with players in them. The same project is played alone, runs on a server, and shows a player what the server says.</summary>
public sealed class OnlineSceneTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-online-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;

    public OnlineSceneTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
        _host.Prefabs.Folder = _folder;
        _host.Saves.Folder = Path.Combine(_folder, "saves");
        var workshop = new Scene(_host) { Name = "workshop" };
        var hero = workshop.Add("Hero");
        hero.Add(new Online());
        hero.Add(new PlayerControl { Speed = 60 });
        var hat = workshop.Add("hat");
        hat.SetParent(hero, stay: false);
        File.WriteAllText(Path.Combine(_folder, "Hero" + Prefabs.Extension), SceneFile.WritePrefab(hero));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Scene Village(SceneRole role = SceneRole.Alone)
    {
        var scene = new Scene(_host) { Name = "village", Role = role };
        foreach (var x in new[] { 100, 200 })
        {
            var start = scene.Add("start");
            start.Position = new(x, 0, 0);
            start.Add(new PlayerStart { Prefab = "Hero" });
        }
        scene.Add("smith").Add(new Townsman());
        var mayor = scene.Add("mayor");
        mayor.Add(new Online());
        mayor.Add(new Townsman());
        return scene;
    }

    private static ScenePlayer Play(Scene scene) => new(scene, _ => throw new FileNotFoundException(), e => throw new Xunit.Sdk.XunitException(e));
    private static List<string> Heard(Scene scene, string who) => scene.Find(who)!.Get<Townsman>()!.Heard;

    [Fact]
    public void WhoPlaysAloneComesInAtTheStart()
    {
        var play = Play(Village());
        var me = play.Scene.Me!;
        Assert.Equal((1, true), (me.Number, me.IsMe));
        Assert.Equal(("Hero", new Vector3(100, 0, 0)), (me.Object!.Name, me.Object.Position));
        Assert.Same(me, me.Object.Children.Single().Player); // the hat is theirs too

        _input.SetKey(Key.D, true);
        for (var i = 0; i < 60; i++) { play.Update(1 / 60f); play.FixedUpdate(1 / 60f); }
        Assert.Equal(160, me.Object.Position.X, 1);
        // Everything runs, and what is asked and told is heard at once.
        play.Scene.Find("mayor")!.Get<Townsman>()!.TellServer("tax");
        Assert.Equal(["1 in", "runs", "1 asks tax", "told ha"], Heard(play.Scene, "mayor"));
        Assert.Equal(["1 in", "runs"], Heard(play.Scene, "smith"));

        me.Object.Destroy();
        play.Update(0);
        Assert.Null(me.Object);
    }

    [Fact]
    public void ASavedGameKnowsWhoseIsWhat()
    {
        var play = Play(Village());
        play.Update(0);
        play.Scene.Me!.Object!.Position = new(5, 6, 0);
        Assert.True(play.Scene.SaveGame());
        play.Scene.LoadGame();
        play.Update(0);
        play.Update(0);
        var me = play.Scene.Me!;
        Assert.Equal(new Vector3(5, 6, 0), me.Object!.Position);
        Assert.Single(play.Scene.Objects, o => o.Name == "Hero"); // no second one came in
        Assert.Same(me, me.Object.Player);
    }

    [Fact]
    public void AServerRunsWhatIsOnlineAndAPlayerTheRest()
    {
        var server = Play(Village(SceneRole.Server));
        server.Update(0);
        Assert.Equal(["runs"], Heard(server.Scene, "mayor"));
        Assert.Empty(Heard(server.Scene, "smith"));
        Assert.Null(server.Scene.Me);
        Assert.True(server.Scene.Decides);

        var player = Play(Village(SceneRole.Player));
        player.Update(0);
        Assert.Empty(Heard(player.Scene, "mayor"));
        Assert.Equal(["runs"], Heard(player.Scene, "smith"));
        Assert.False(player.Scene.Decides);
    }

    [Fact]
    public void OnAServerEveryPlayerHasTheirOwnControls()
    {
        var play = Play(Village(SceneRole.Server));
        var players = Enumerable.Range(1, 3).Select(n =>
        {
            var input = new Input();
            foreach (var c in Control.BuiltIn) input.Button(c.Name).Bind([.. c.Keys]);
            return new Player(n, $"P{n}", input);
        }).ToList();
        foreach (var p in players)
        {
            play.Join(p);
            p.HasInput = true;
        }
        Assert.Equal([100, 200, 100], players.Select(p => p.Object!.Position.X)); // they take turns at the places
        players[1].Input.SetKey(Key.A, true);
        for (var i = 0; i < 60; i++) { play.Update(1 / 60f); play.FixedUpdate(1 / 60f); }
        Assert.Equal([100, 140, 100], players.Select(p => MathF.Round(p.Object!.Position.X)));
        Assert.Equal(["1 in", "2 in", "3 in", "runs"], Heard(play.Scene, "mayor"));
        play.Quit(players[0]);
        Assert.True(players[0].Object is null);
        Assert.Equal("1 out", Heard(play.Scene, "mayor")[^1]);
    }

    [Fact]
    public void OnlyWhatIsMarkedIsShared()
    {
        var from = new Townsman { Gold = 9, Secret = 1 };
        var to = new Townsman();
        var visited = new SharedState(from);
        var text = DataJson.Write(visited);
        Assert.Contains("Gold", text);
        Assert.Contains("_mood", text);
        Assert.DoesNotContain("Secret", text);
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        DataJson.Read(new SharedState(to), doc.RootElement, (_, _) => null);
        Assert.Equal((9, "calm", 7), (to.Gold, to.Mood, to.Secret));
    }
}
