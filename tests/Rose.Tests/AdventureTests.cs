using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>The bigger example, played from the title screen to the end without a window. It fails when a way is blocked or a script no longer does its part.</summary>
[Collection("scripts")] // the scripts of a project are known to all while they are loaded
public sealed class AdventureTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-adventure-").FullName;
    private readonly Input _input = new();
    private ScenePlayer _game = null!;
    private float _seconds;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Scene Scene => _game.Scene;
    private SceneObject Hero => Scene.Find("Hero") ?? throw new Xunit.Sdk.XunitException($"there is no hero in {Scene.Name}");
    private bool Has(string what) => Scene.Progress.Get(what, false);

    [Fact]
    public void TheAdventureCanBePlayedToItsEnd()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Lantern", Path.Combine(AppContext.BaseDirectory, "Built", "Editor", "Templates", "Adventure"));
        var build = project.Build();
        Assert.True(build.Succeeded, string.Join("\n", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
        var scripts = new ScriptHost();
        scripts.Load(build.Scripts, build.Tools);
        var host = new SceneHost(new DataStore(project.Built), _input);
        host.Prefabs.Folder = project.Prefabs;
        host.Saves.Folder = Path.Combine(_folder, "saves");
        host.Controls.Define(project.Info.Controls);
        Scene Load(string name) => SceneFile.Load(GameProject.ScenePath(project.Scenes, name), host, m => Assert.Fail(m));
        _game = new ScenePlayer(Load(project.Info.StartScene), Load, e => Assert.Fail(e));

        Wait(0.5f);
        Tap(Key.Enter); // New game
        ArriveIn("town");
        Go(1.8f, -3);
        Talk();
        Assert.True(Has("lantern"));
        Go(0, -9);
        Go(0, -17.5f);
        Tap(Key.E);
        ArriveIn("bayou");
        TheBayou();
        ArriveIn("town");
        Assert.True(Has("Mill key") && Has("Ember of the bayou") && Has("Ember of the old haint"));
        TheShop();
        Go(4, -1);
        Go(10, 1.6f);
        Go(15.3f, 1.5f);
        Tap(Key.E);
        ArriveIn("mill");
        TheMill();
        ArriveIn("town");
        Go(9, 1.5f);
        Go(2, 0.8f);
        Tap(Key.E);
        Assert.True(Has("the lamp is lit"));
        Wait(9);
        Assert.Equal("The end", Scene.OpenedMenu);
        Assert.InRange(Scene.Background.X, 0.9f, 1);

        // What was saved at the end is a town in the morning.
        Scene.LoadGame();
        Wait(1);
        Assert.Equal("town", Scene.Name);
        Assert.True(Has("the lamp is lit"));
        scripts.Unload();
    }

    private void TheShop()
    {
        var coins = Scene.Progress.Get("coins", 0);
        Assert.InRange(coins, 8, 60);
        Go(0, -9);
        Go(3.4f, -4.4f);
        Tap(Key.E);
        while (Scene.OpenedMenu == "Speech") Tap(Key.E);
        Assert.Equal("Shop", Scene.OpenedMenu);
        Tap(Key.Enter);
        Assert.Equal((1, coins - 8), (Scene.Progress.Get("hearts", 0), Scene.Progress.Get("coins", 0)));
        Assert.Equal(4, Scene.Progress.Get("health", 0));
        Tap(Key.S);
        Tap(Key.S);
        Tap(Key.Enter);
        Assert.Null(Scene.OpenedMenu);
    }

    private void TheBayou()
    {
        Go(0, -22);
        Go(-1.2f, -18);
        Go(-3, -10);
        Go(-3, -4);
        Go(-3, 1);
        // West, over the stumps.
        Go(-6.6f, 2.6f);
        Go(-8.6f, 2.6f, jump: true);
        Go(-10.6f, 3.4f, jump: true);
        Go(-12.5f, 2.7f, jump: true);
        Go(-14.3f, 3.8f, jump: true);
        Go(-17, 4, jump: true);
        Go(-20.8f, 4);
        Assert.True(Has("Ember of the bayou"));
        Go(-15.9f, 4);
        Go(-14.3f, 3.8f, jump: true);
        Go(-12.5f, 2.7f, jump: true);
        Go(-10.6f, 3.4f, jump: true);
        Go(-8.6f, 2.6f, jump: true);
        Go(-6, 2.6f, jump: true);
        // East, on the raft, and up to the lookout.
        Go(0.8f, 2.6f);
        var raft = Scene.Find("Raft")!;
        WaitUntil(() => raft.Position.X < 3.35f, "the raft to come");
        Go(3.2f, 2.6f);
        WaitUntil(() => raft.Position.X > 9.2f, "the raft to cross");
        Go(12.5f, 3.2f, jump: true);
        foreach (var (x, z) in new[] { (12.6f, 5.6f), (14.2f, 5.6f), (16, 7), (18.6f, 6.7f), (20.2f, 4.8f), (20.2f, 2.2f), (18.4f, 0.5f), (15.8f, 0.2f) }) Go(x, z, jump: true);
        Assert.True(Has("Mill key"), "the key was not on the lookout");
        Go(13.5f, 1);
        Go(12, 2.6f);
        WaitUntil(() => raft.Position.X > 9.2f, "the raft to come back");
        Go(9.4f, 2.6f, jump: true);
        WaitUntil(() => raft.Position.X < 3.4f, "the raft to cross back");
        Go(0.4f, 2.6f, jump: true);
        // North, to the old haint.
        Go(-0.6f, 4.8f);
        Go(-3, 7.2f);
        Go(-3, 14.5f);
        var old = Scene.Find("Old haint")!;
        // Around the island, always a little ahead of it, with the light going up every second.
        for (var i = 0; i < 90 * 60 && !old.Destroyed; i++)
        {
            var outward = new Vector2(Hero.WorldPosition.X + 3, Hero.WorldPosition.Z - 19.5f);
            var near = new Vector2(old.Position.X, old.Position.Z) - new Vector2(Hero.WorldPosition.X, Hero.WorldPosition.Z);
            var round = Vector2.Normalize(new Vector2(-outward.Y, outward.X)) + outward * (4.6f - outward.Length()) * 0.3f;
            Steer(round, near.Length() < 3.4f);
            Frame();
        }
        Steer(default, false);
        Assert.True(old.Destroyed, "the old haint is still there");
        Go(-3, 20.5f);
        Assert.True(Has("Ember of the old haint"));
        // Home.
        Go(-3, 14);
        Go(-3, 7);
        Go(-0.6f, 4.8f);
        Go(-3, 0);
        Go(-3, -10);
        Go(-1.2f, -18);
        Go(0, -23);
        Go(0, -30.4f);
        Tap(Key.E);
    }

    private void TheMill()
    {
        // The first crate, along the room and then across it.
        Go(-3.6f, 1.6f);
        Go(-2.6f, 1.9f);
        Go(-2.6f, 5);
        Go(-3.9f, 4.2f);
        Go(-3.9f, 5.6f);
        Go(1.9f, 5.6f);
        Wait(2);
        Go(0, 6.4f);
        Go(0, 9.6f);
        // Two rafts.
        Rafts("Lift", 10.4f, "Lift 2", 17.9f);
        Go(0, 18.4f);
        Go(0, 20.4f);
        // One crate on the floor, and one to push off the ledge.
        Go(-1, 25.6f);
        Go(-2.4f, 25.8f);
        Go(-2.4f, 22);
        Go(-1, 21.6f);
        Go(1, 20);
        Go(3.2f, 20);
        Go(3.2f, 25.2f);
        Wait(2.5f);
        Go(0, 25.4f);
        Go(0, 30);
        Assert.True(Has("Ember of the mill"));
        Go(0, 20.6f);
        Rafts("Lift 2", 17.6f, "Lift", 9.8f);
        Go(0, 9.4f);
        Go(0, 0);
        Go(0, -5.3f);
        Tap(Key.E);
    }

    /// <summary>Over the channel on two rafts that go to and fro: onto the first where it turns, and onto the second when they pass each other.</summary>
    private void Rafts(string first, float from, string second, float to)
    {
        SceneObject a = Scene.Find(first)!, b = Scene.Find(second)!;
        Go(-2.4f, from);
        WaitUntil(() => a.Position.X < -2.3f, first);
        Go(-2.3f, a.Position.Z);
        WaitUntil(() => MathF.Abs(a.Position.X - b.Position.X) < 0.5f, "the rafts to pass");
        Go(b.Position.X, b.Position.Z, jump: true);
        WaitUntil(() => MathF.Abs(b.Position.X) > 2.2f, second);
        Go(Hero.WorldPosition.X, to);
    }

    private void Frame()
    {
        _seconds += 1 / 60f;
        // The light of the lantern goes up whenever it can, as somebody who is afraid would do it.
        _input.SetKey(Key.F, Has("lantern") && (int)(_seconds * 60) % 60 == 0);
        _game.Update(1 / 60f);
        _game.FixedUpdate(1 / 60f);
    }

    private void Wait(float seconds)
    {
        for (var i = 0; i < seconds * 60; i++) Frame();
    }

    private void WaitUntil(Func<bool> done, string what, float seconds = 20)
    {
        for (var i = 0; i < seconds * 60; i++)
        {
            if (done()) return;
            Frame();
        }
        Assert.Fail($"waited too long for {what}; the hero is at {Hero.WorldPosition} in {Scene.Name}");
    }

    private void ArriveIn(string scene)
    {
        WaitUntil(() => Scene.Name == scene, scene, 5);
        Wait(1);
    }

    private void Tap(Key key)
    {
        _input.SetKey(key, true);
        Frame();
        _input.SetKey(key, false);
        Frame();
    }

    private void Talk()
    {
        Tap(Key.E);
        Assert.Equal("Speech", Scene.OpenedMenu);
        for (var i = 0; i < 40 && Scene.OpenedMenu is not null; i++) Tap(Key.E);
        Assert.Null(Scene.OpenedMenu);
    }

    private void Steer(Vector2 way, bool walk)
    {
        if (walk) Scene.Find("Camera")!.Rotation = new Vector3(16, MathF.Atan2(way.X, way.Y) * 180 / MathF.PI, 0);
        _input.SetKey(Key.W, walk);
    }

    /// <summary>Look at a place and walk there.</summary>
    private void Go(float x, float z, bool jump = false)
    {
        var from = Hero.WorldPosition;
        _input.SetKey(Key.W, true);
        for (var i = 0; i < 12 * 60; i++)
        {
            var way = new Vector2(x, z) - new Vector2(Hero.WorldPosition.X, Hero.WorldPosition.Z);
            if (way.Length() < 0.2f && !Hero.InTheAir) { _input.SetKey(Key.W, false); Frame(); return; }
            // In the air above the place, there is nothing to do but to come down.
            Steer(way, way.Length() >= 0.2f);
            _input.SetKey(Key.Space, jump && i < 20);
            Frame();
        }
        _input.SetKey(Key.W, false);
        Assert.Fail($"in {Scene.Name}, from {from} to {x}, {z}: the hero got no further than {Hero.WorldPosition}");
    }
}
