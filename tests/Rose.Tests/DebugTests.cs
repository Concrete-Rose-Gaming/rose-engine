using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>What helps to find out what a game is doing: lines and values from scripts, what scripts remember, and what takes the time.</summary>
public sealed class DebugTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-debug-").FullName;
    private readonly SceneHost _host;

    public DebugTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), new Input()) { ShowsDebug = true };
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ScenePlayer Play(bool is3D = false)
    {
        var scene = new Scene(_host) { Name = "test", Is3D = is3D };
        scene.Add("me").Add(new DebugPointer());
        scene.Add("target").Position = new(5, 0, 0);
        return new(scene, _ => throw new FileNotFoundException(), e => throw new Xunit.Sdk.XunitException(e));
    }

    [Fact]
    public void WhatAScriptShowsLastsUntilItsNextTurn()
    {
        var player = Play();
        var debug = player.Scene.Debug;
        player.Update(0.1f);
        player.FixedUpdate(0.02f);
        Assert.Equal(2 + 32, debug.Lines.Count);
        Assert.Contains(debug.Lines, l => l.To == new Vector3(5, 0, 0));

        // A frame without a fixed step keeps what the last step showed.
        for (var i = 0; i < 3; i++) player.Update(0.1f);
        Assert.Equal(2 + 32, debug.Lines.Count);
        Assert.Single(debug.Texts);
        for (var i = 0; i < 3; i++) player.FixedUpdate(0.02f);
        Assert.Equal(2 + 32, debug.Lines.Count);

        // The one that was given a second is gone after it.
        for (var i = 0; i < 10; i++) player.Update(0.1f);
        Assert.Equal(1 + 32, debug.Lines.Count);
        Assert.Equal(["angle: 1.25", "target: target"], debug.Values.Select(v => $"{v.Key}: {v.Value}"));
    }

    [Fact]
    public void AFinishedGameShowsNothing()
    {
        _host.ShowsDebug = false;
        var player = Play();
        player.Update(0.1f);
        player.FixedUpdate(0.02f);
        Assert.False(player.Scene.Debug.Shown);
        Assert.Empty(player.Scene.Debug.Lines);
        Assert.Empty(player.Scene.Debug.Texts);
        Assert.Empty(player.Scene.Debug.Values);
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 12)]
    public void ABoxHasAllItsEdges(bool is3D, int edges)
    {
        var debug = new Scene(_host) { Is3D = is3D }.Debug;
        debug.Box(new(1, 2, 3), new(2, 4, 6));
        Assert.Equal(edges, debug.Lines.Count);
        Assert.Equal(edges, debug.Lines.Select(l => (l.From, l.To)).Distinct().Count());
        Assert.All(debug.Lines, l => Assert.Equal(1, new[] { l.From.X != l.To.X, l.From.Y != l.To.Y, l.From.Z != l.To.Z }.Count(d => d)));
    }

    [Fact]
    public void AScriptThatShowsFarTooMuchIsCutShort()
    {
        var debug = new Scene(_host).Debug;
        for (var i = 0; i < 50000; i++) { debug.Line(default, Vector3.One); debug.Value($"v{i}", i); }
        Assert.InRange(debug.Lines.Count, 1000, 20000);
        Assert.Equal(100, debug.Values.Count);
        debug.Value("v3", "still changes");
        Assert.Equal("still changes", debug.Values["v3"]);
    }

    [Fact]
    public void WhatAScriptRemembersCanBeRead()
    {
        var player = Play();
        player.Update(0.1f);
        var list = new StateList(player.Scene);
        player.Scene.Find("me")!.Behaviours[0].VisitState(list);
        var lines = list.Lines.Select(l => $"{l.Name.Trim()}: {l.Value}").ToList();
        Assert.Contains(lines, l => l.EndsWith("(target)", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith(": 1.25", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith(": yes", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith(": 2 things", StringComparison.Ordinal));
        Assert.Contains("1: 5", lines);
        // Reading changes nothing.
        Assert.Equal("target", ((DebugPointer)player.Scene.Find("me")!.Behaviours[0]).TargetName);
    }

    [Fact]
    public void TimeIsCountedForEachKindOfComponent()
    {
        var player = Play();
        var timings = player.Timings = new SceneTimings();
        player.Update(0.1f);
        player.FixedUpdate(0.02f);
        player.FixedUpdate(0.02f);
        Assert.True(timings.Physics > 0);
        var (name, script, cost) = Assert.Single(timings.Take());
        Assert.Equal((nameof(DebugPointer), true), (name, script));
        Assert.True(cost.Calls >= 3);
        Assert.True(cost.Ticks > 0);
        Assert.Empty(timings.Take());
    }

    [Theory]
    [InlineData("Coin.cs, line 12: ; expected", "Coin.cs", 12)]
    [InlineData("Coin on 'Coin 3' stopped: Oops (at Coin.Update(Single s) in /home/me/My game/Scripts/Coin.cs:line 7)", "Coin.cs", 7)]
    [InlineData(@"(at Big Coin.Start() in C:\My games\Try\Scripts\Big Coin.cs:line 130)", "Big Coin.cs", 130)]
    [InlineData("12 assets are ready", null, 0)]
    public void AMessageLeadsToItsLine(string text, string? file, int line)
    {
        var place = EditorApp.PlaceInScript().Match(text);
        Assert.Equal(file is not null, place.Success);
        if (file is not null) Assert.Equal((file, line.ToString()), (place.Groups[1].Value.Trim(), place.Groups[2].Value));
    }

    [Theory]
    [InlineData(1, "one")]
    [InlineData(2, "zwölf")]
    [InlineData(3, "")]
    [InlineData(4, "four")]
    [InlineData(99, "four")]
    public void ALineIsFoundInBytes(int line, string expected)
    {
        const string text = "one\nzwölf\n\nfour";
        var (from, to) = EditorApp.LineAt(text, line);
        Assert.Equal(expected, System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(text)[from..to]));
    }
}

public sealed partial class DebugPointer : Behaviour
{
    private SceneObject? _target;
    private float _angle = 1.25f;
    private bool _awake = true;
    private List<int> _seen = [3, 5];

    internal string? TargetName => _target?.Name;

    public override void Start()
    {
        _target = Scene.Find("target");
        Debug.Line(default, Vector3.One, seconds: 1);
    }

    public override void Update(float seconds)
    {
        Debug.Line(Object.Position, _target!.Position);
        Debug.Text(Object.Position, "here");
        Debug.Value("angle", _angle);
        Debug.Value("target", _target.Name);
    }

    public override void FixedUpdate(float seconds) => Debug.Circle(Object.Position, _seen.Count + (_awake ? 1 : 0));
}
