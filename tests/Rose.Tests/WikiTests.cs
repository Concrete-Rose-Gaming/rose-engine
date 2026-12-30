using System.Dynamic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Data;
using Rose.Editor;
using Rose.Generators;
using Rose.Scenes;
using Rose.Scripting;

namespace Rose.Tests;

/// <summary>The wiki has to stay true: the C# of its pages fits the engine, and every sample is there in both languages.</summary>
public sealed class WikiTests
{
    internal static string Wiki([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "wiki"));

    internal static IEnumerable<string> Code(string file, string language = "csharp") =>
        Regex.Matches(File.ReadAllText(file).ReplaceLineEndings("\n"), $"^```{language}\n(.*?)^```", RegexOptions.Singleline | RegexOptions.Multiline).Select(m => m.Groups[1].Value);

    internal static string NameOf(string script) => Regex.Match(script, @"^(?:public partial class (?<name>\w+) : Behaviour|local (?<name>\w+) = Script \{)", RegexOptions.Multiline).Groups["name"].Value;

    internal static IEnumerable<string> SampleFiles => [.. Directory.EnumerateFiles(Path.Combine(Wiki(), "scripting"), "*.md"), Path.Combine(Wiki(), "api", "examples.md")];
    internal static IEnumerable<string> RecipeFiles => Directory.EnumerateFiles(Path.Combine(Wiki(), "recipes"), "*.md");

    /// <summary>Whoever reads in one language finds all that is there in the other.</summary>
    [Fact]
    public void EverySampleIsThereInBothLanguages()
    {
        foreach (var file in SampleFiles.Concat(RecipeFiles).Where(f => Path.GetFileName(f) is not ("csharp.md" or "lua.md")))
            Assert.Equal(Code(file).Select(NameOf), Code(file, "lua").Select(NameOf));
        string[] Page(string name, string language) => [.. Code(Path.Combine(Wiki(), "scripting", name), language).Select(NameOf)];
        Assert.Equal(Page("csharp.md", "csharp"), Page("lua.md", "lua"));
    }

    // ---- the engine in C# ----

    public static TheoryData<string> EnginePages => new(Directory.EnumerateFiles(Path.Combine(Wiki(), "engine"), "*.md").Where(f => Code(f).Any()).Select(f => Path.GetFileName(f)));

    /// <summary>All the code of a page together. Lines that are not in a class go into a method that has what such lines speak of.</summary>
    [Theory]
    [MemberData(nameof(EnginePages))]
    public void TheCodeOfAPageCompiles(string page)
    {
        const string usings = """
            global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Numerics;
            global using Rose; global using Rose.Animation; global using Rose.Assets; global using Rose.Data; global using Rose.Formats; global using Rose.Geometry; global using Rose.Gpu;
            global using Rose.Maps; global using Rose.Net; global using Rose.Render; global using Rose.Server; global using Rose.Sim;
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(usings, parse) };
        var program = false;
        foreach (var (code, i) in Code(Path.Combine(Wiki(), "engine", page)).Select((c, i) => (c, i)))
        {
            var types = Regex.IsMatch(code, @"^(public|\[)", RegexOptions.Multiline);
            program |= types && code.Contains("Engine.Run(", StringComparison.Ordinal);
            trees.Add(CSharpSyntaxTree.ParseText(types ? code : $$"""
                internal static class Part{{i}}
                {
                    public static {{(code.Contains("return ", StringComparison.Ordinal) ? "int" : "void")}} Run(string[] args, GameContext context, Renderer renderer)
                    {
                        {{code}}
                    }
                }
                """, parse, $"{page} {i + 1}"));
        }
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("DotGame", trees, references,
            new CSharpCompilationOptions(program ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));
        CSharpGeneratorDriver.Create([new DataAssetGenerator().AsSourceGenerator(), new ReplicationGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out var whole, out var problems);
        Assert.DoesNotContain(problems.Concat(whole.GetDiagnostics()), d => d.Severity == DiagnosticSeverity.Error || d.Severity == DiagnosticSeverity.Warning && d.Id.StartsWith("CS8", StringComparison.Ordinal));
    }
}

/// <summary>The scripts of the wiki in C#.</summary>
[Collection("scripts")] // the scripts of a project are known to all while they are loaded
public sealed class WikiScriptsInCSharp(WikiScripts.Loaded loaded) : WikiScripts(loaded, "csharp", ".cs");

/// <summary>The same scripts in Lua do the same.</summary>
[Collection("scripts")]
public sealed class WikiScriptsInLua(WikiScripts.Loaded loaded) : WikiScripts(loaded, "lua", ".lua");

/// <summary>The recipes and samples of the wiki compile as the editor does it, and do what they say.</summary>
public abstract class WikiScripts : IClassFixture<WikiScripts.Loaded>, IDisposable
{
    /// <summary>The recipes, compiled once for all tests of a class, and unloaded after the last: other projects have a Coin too.</summary>
    public sealed class Loaded : IDisposable
    {
        internal ScriptHost? Recipes { get; set; }
        public void Dispose() => Recipes?.Unload();
    }

    /// <summary>What is public in a script, whichever language it is in.</summary>
    private sealed class Script(Behaviour of) : DynamicObject
    {
        public Behaviour Of => of;

        public override bool TryGetMember(GetMemberBinder binder, out object? result)
        {
            var type = of.GetType();
            if (type.GetField(binder.Name) is { } field) result = field.GetValue(of);
            else if (type.GetProperty(binder.Name) is { } property) result = property.GetValue(of);
            else if (of is not LuaBehaviour lua) throw new MissingMemberException(type.Name, binder.Name);
            else result = lua.Memory[binder.Name] is { Type: not Lua.LuaValueType.Nil } value ? Values.Plain(value) : lua.Call(binder.Name);
            return true;
        }

        public override bool TrySetMember(SetMemberBinder binder, object? value)
        {
            of.GetType().GetField(binder.Name)!.SetValue(of, value);
            return true;
        }

        public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
        {
            result = of is LuaBehaviour lua ? lua.Call(binder.Name, args!) : of.GetType().GetMethod(binder.Name)!.Invoke(of, args);
            return true;
        }
    }

    private readonly string _language, _ending;
    private readonly Loaded _loadedScripts;
    private static IEnumerable<string> SampleFiles => WikiTests.SampleFiles;
    private static string NameOf(string script) => WikiTests.NameOf(script);
    private IEnumerable<string> Code(string file) => WikiTests.Code(file, _language);

    private ScriptHost Compiled(IEnumerable<string> scripts)
    {
        var folder = Directory.CreateTempSubdirectory("rose-wiki-scripts-").FullName;
        try
        {
            foreach (var script in scripts)
            {
                var name = NameOf(script);
                Assert.True(name.Length > 0, "not a whole script, which could be pasted into a new one:\n" + script);
                Assert.False(File.Exists(Path.Combine(folder, name + _ending)), $"two scripts are called {name}");
                File.WriteAllText(Path.Combine(folder, name + _ending), script);
            }
            var (assembly, problems) = ScriptCompiler.Compile([folder]);
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            var host = new ScriptHost();
            host.Load(assembly, null);
            return host;
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---- recipes ----

    // Only Lua can call a function that belongs to a script in Lua as a whole.
    private const string ShowsNumber = """
        local ShowsNumber = Script {}
        function ShowsNumber:Start() FloatingNumber.Show(self.Scene, Vector3.Zero, "-3") end
        return ShowsNumber
        """;

    private ScriptHost Recipes => _loadedScripts.Recipes ??= Compiled(WikiTests.RecipeFiles.SelectMany(Code).Concat(_language == "lua" ? [ShowsNumber] : []));

    private readonly string _folder = Directory.CreateTempSubdirectory("rose-wiki-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;
    private readonly Scene _scene;
    private string? _loaded;

    protected WikiScripts(Loaded loaded, string language, string ending)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        (_loadedScripts, _language, _ending) = (loaded, language, ending);
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
        _host.Prefabs.Folder = _folder;
        _scene = new Scene(_host) { Name = "level" };
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    private object New(string recipe) => new Script(Make(Recipes, recipe));
    private static Behaviour Make(ScriptHost scripts, string name) => (Behaviour)Activator.CreateInstance(scripts.Assembly!.GetType(name, throwOnError: true)!)!;
    private static Behaviour Part(object part) => part is Script script ? script.Of : (Behaviour)part;

    private SceneObject Put(string name, Vector3 at, params object[] behaviours)
    {
        var o = _scene.Add(name);
        o.Position = at;
        foreach (var b in behaviours) o.Add(Part(b));
        return o;
    }

    private void Prefab(string name, params object[] behaviours)
    {
        var workshop = new Scene(_host) { Name = "workshop" };
        var o = workshop.Add(name);
        foreach (var b in behaviours) o.Add(Part(b));
        File.WriteAllText(Path.Combine(_folder, name + Prefabs.Extension), SceneFile.WritePrefab(o));
        _host.Prefabs.Forget();
    }

    private static BoxCollider Box(float x = 40, float y = 40, bool solid = true) => new() { Size = new(x, y, 40), Solid = solid };
    private SceneObject PutPlayer(Vector3 at, params object[] more) => Put("Player", at, [Box(), new PlayerControl { Style = ControlStyle.TopDown }, .. more]);

    private ScenePlayer Play() => new(_scene, name => { _loaded = name; return new Scene(_host) { Name = name }; }, e => throw new Xunit.Sdk.XunitException(e));

    private static void Run(ScenePlayer play, float seconds)
    {
        for (var i = 0; i < seconds * 60 - 0.5f; i++) { play.Update(1 / 60f); play.FixedUpdate(1 / 60f); }
    }

    [Fact]
    public void SpikesHurtAgainAndAgainAndThePlayerStartsOver()
    {
        dynamic health = New("Health");
        health.RestartsScene = true;
        PutPlayer(default, (object)health);
        Put("Spikes", default, Box(solid: false), New("Hurts"));
        var play = Play();
        Run(play, 0.3f);
        Assert.Equal(2, (int)health.Now);
        Run(play, 0.9f);
        Assert.Equal(1, (int)health.Now);
        Run(play, 0.9f);
        Assert.Equal("level", _loaded);
    }

    [Fact]
    public void APotionIsLeftForWhenItIsNeeded()
    {
        dynamic health = New("Health");
        PutPlayer(default, (object)health);
        var potion = Put("Potion", new(300, 0, 0), Box(solid: false), New("Potion"));
        var play = Play();
        Run(play, 0.1f);
        potion.Position = default;
        Run(play, 0.1f);
        Assert.False(potion.Destroyed);
        potion.Position = new(300, 0, 0);
        Run(play, 0.1f);
        health.Hurt(1);
        potion.Position = default;
        Run(play, 0.1f);
        Assert.True(potion.Destroyed);
        Assert.Equal(3, (int)health.Now);
    }

    [Fact]
    public void ShotsHitWhatIsInTheWayAndNotWhoShoots()
    {
        Prefab("Bullet", new BallCollider { Radius = 5, Solid = false }, New("Bullet"));
        PutPlayer(default, New("Shoots"), New("Health"));
        dynamic enemy = New("Health");
        Put("Enemy", new(300, 0, 0), Box(4), (object)enemy); // thinner than a step of the bullet
        _input.Button("Shoot").Bind(Key.F);
        var play = Play();
        Run(play, 0.1f);
        _input.SetKey(Key.F, true);
        Run(play, 0.1f);
        _input.SetKey(Key.F, false);
        Run(play, 1);
        Assert.Equal(2, (int)enemy.Now);
        Assert.Null(_scene.Find("Bullet"));
    }

    [Fact]
    public void ADashIsQuickAndStopsAtAWall()
    {
        var me = PutPlayer(default, New("Dash"));
        Put("Wall", new(150, 0, 0), Box());
        _input.Button("Right").Bind(Key.D);
        _input.Button("Dash").Bind(Key.F);
        var play = Play();
        Run(play, 0.1f);
        _input.SetKey(Key.D, true);
        _input.SetKey(Key.F, true);
        Run(play, 0.12f);
        Assert.InRange(me.Position.X, 90, 111);
        Run(play, 0.5f);
        Assert.InRange(me.Position.X, 105, 111);
    }

    [Fact]
    public void AHunterFollowsWhatItSeesAndNotWhatIsBehindAWall()
    {
        var me = PutPlayer(new(300, 0, 0));
        var hunter = Put("Hunter", default, Box(), New("Hunter"));
        var wall = Put("Wall", new(150, 0, 0), Box(10, 400));
        var play = Play();
        Run(play, 0.5f);
        Assert.Equal(0, hunter.Position.X);
        wall.Destroy();
        Run(play, 1);
        Assert.InRange(hunter.Position.X, 100, 150);
        me.Position = new(0, 5000, 0);
        Run(play, 3);
        var x = hunter.Position.X;
        Run(play, 0.5f);
        Assert.Equal(x, hunter.Position.X);
    }

    [Fact]
    public void AnArcherKeepsItsDistanceAndHits()
    {
        Prefab("Bullet", new BallCollider { Radius = 5, Solid = false }, New("Bullet"));
        dynamic health = New("Health");
        PutPlayer(default, (object)health);
        var archer = Put("Archer", new(150, 0, 0), Box(), New("Archer"));
        var play = Play();
        Run(play, 1);
        Assert.Equal(2, (int)health.Now);
        Assert.InRange(archer.Position.X, 230, 250);
    }

    [Fact]
    public void WavesGrowAndWaitForEachOther()
    {
        Prefab("Enemy", Box());
        dynamic waves = New("Waves");
        waves.Pause = 0.5f;
        Put("Waves", default, (object)waves);
        var play = Play();
        Run(play, 1);
        Assert.Equal(3, _scene.Objects.Count(o => o.Name == "Enemy"));
        foreach (var o in _scene.Objects.Where(o => o.Name == "Enemy").ToList()) o.Destroy();
        Run(play, 0.3f);
        Assert.DoesNotContain(_scene.Objects, o => o.Name == "Enemy");
        Run(play, 0.5f);
        Assert.Equal(5, _scene.Objects.Count(o => o.Name == "Enemy"));
        Assert.Equal(2, (int)waves.Wave);
    }

    [Fact]
    public void ADoorOpensForWhoHasItsKey()
    {
        var me = PutPlayer(default);
        var door = Put("Door", new(39, 0, 0), Box(), New("LockedDoor"));
        var play = Play();
        Run(play, 1);
        Assert.Equal(0, door.Position.Y);
        me.Position = new(-500, 0, 0);
        Put("Key", new(-500, 0, 0), Box(solid: false), New("KeyItem"));
        Run(play, 0.2f);
        Assert.Null(_scene.Find("Key"));
        me.Position = default;
        Run(play, 1);
        Assert.Equal(200, door.Position.Y);
    }

    [Fact]
    public void APlateHoldsAGateOpen()
    {
        var gate = Put("Gate", new(500, 0, 0), Box());
        Put("Plate", default, Box(solid: false), New("Plate"));
        var crate = Put("Crate", default, Box());
        var play = Play();
        Run(play, 0.1f);
        Assert.False(gate.Active);
        crate.Position = new(0, 500, 0);
        Run(play, 0.1f);
        Assert.True(gate.Active);
    }

    [Fact]
    public void WhoFallsComesBackToTheLastCheckpoint()
    {
        var me = PutPlayer(default, New("ComesBack"));
        Put("Flag", new(300, 0, 0), Box(solid: false), New("Checkpoint"));
        var play = Play();
        Run(play, 0.1f);
        me.Position = new(0, -900, 0);
        Run(play, 0.1f);
        Assert.Equal(default, me.Position);
        me.Position = new(310, 0, 0);
        Run(play, 0.1f);
        me.Position = new(0, -900, 0);
        Run(play, 0.1f);
        Assert.Equal(new(300, 0, 0), me.Position);
    }

    [Fact]
    public void ATeleporterDoesNotSendRightBack()
    {
        var me = PutPlayer(new(-200, 0, 0));
        Put("Teleporter 1", default, Box(solid: false), New("Teleporter"));
        dynamic back = New("Teleporter");
        back.To = "Teleporter 1";
        Put("Teleporter 2", new(900, 0, 0), Box(solid: false), (object)back);
        var play = Play();
        Run(play, 0.1f);
        me.Position = default;
        Run(play, 0.5f);
        Assert.Equal(new(900, 0, 0), me.Position);
        me.Position = new(700, 0, 0);
        Run(play, 0.1f);
        me.Position = new(900, 0, 0);
        Run(play, 0.5f);
        Assert.Equal(default, me.Position);
    }

    [Fact]
    public void APlatformFallsAndComesBack()
    {
        var me = PutPlayer(default);
        var platform = Put("Platform", new(0, -39, 0), Box(200), New("FallingPlatform"));
        var play = Play();
        Run(play, 0.5f);
        Assert.Equal(-39, platform.Position.Y);
        Run(play, 1);
        Assert.True(platform.Position.Y < -200);
        me.Position = new(500, 0, 0); // or it would begin again
        Run(play, 3);
        Assert.Equal(-39, platform.Position.Y);
    }

    [Fact]
    public void TheWayOnOpensWithEnoughCoins()
    {
        dynamic next = New("NextScene");
        next.Needs = 2;
        var me = PutPlayer(default);
        Put("Exit", default, Box(solid: false), (object)next);
        var play = Play();
        Run(play, 0.1f);
        Assert.Null(_loaded);
        _scene.Progress.Set("coins", 2);
        me.Position = new(500, 0, 0);
        Run(play, 0.1f);
        me.Position = default;
        Run(play, 0.1f);
        Assert.Equal("level 2", _loaded);
    }

    [Fact]
    public void TheScreenShowsHealthTimeAndSpeech()
    {
        dynamic health = New("Health");
        PutPlayer(default, (object)health);
        var bar = new Slider { PlayerMovesIt = false };
        Put("Bar", default, bar, New("ShowsHealth"));
        var clock = new ScreenText();
        dynamic countdown = New("Countdown");
        countdown.Seconds = 61.5f;
        Put("Clock", default, clock, (object)countdown);
        var said = new ScreenText();
        dynamic speech = New("Speech");
        Put("Speech", default, said, (object)speech);
        Put("Time is up", default, new Menu());
        var play = Play();
        Run(play, 0.1f);
        Assert.InRange(said.Text.Length, 3, 5);
        Assert.StartsWith(said.Text, "Hello there.");
        Assert.Equal("1:02", clock.Text);
        health.Hurt(1);
        Run(play, 1);
        Assert.Equal(2 / 3f, bar.Value, 2);
        Assert.Equal("Hello there.", said.Text);
        Assert.True((bool)speech.Done);
        Assert.Null(_scene.OpenedMenu);
        Run(play, 61);
        Assert.Equal("0:00", clock.Text);
        Assert.Equal("Time is up", _scene.OpenedMenu);
    }

    [Fact]
    public void NumbersFloatUpAndGo()
    {
        Prefab("Number", new Label(), New("FloatingNumber"));
        var play = Play();
        if (_language == "lua") Put("Shows", default, New("ShowsNumber"));
        else Recipes.Assembly!.GetType("FloatingNumber")!.GetMethod("Show")!.Invoke(null, [_scene, default(Vector3), "-3"]);
        Run(play, 0.6f);
        var number = _scene.Find("Number")!;
        Assert.Equal("-3", number.Get<Label>()!.Text);
        Assert.InRange(number.Position.Y, 50, 58);
        Assert.InRange(number.Get<Label>()!.Color.W, 0.4f, 0.6f);
        Run(play, 0.5f);
        Assert.Null(_scene.Find("Number"));
    }

    [Fact]
    public void AShakeEndsWhereItBegan()
    {
        dynamic shake = New("Shake");
        var camera = Put("Camera", default, new GameCamera(), (object)shake);
        camera.Rotation.Z = 10;
        var play = Play();
        Run(play, 0.1f);
        shake.Add(1f);
        var most = 0f;
        for (var i = 0; i < 20; i++) { Run(play, 1 / 60f); most = MathF.Max(most, MathF.Abs(camera.Rotation.Z - 10)); }
        Assert.InRange(most, 0.5f, 4);
        Run(play, 1);
        Assert.Equal(10, camera.Rotation.Z);
    }

    [Fact]
    public void AHitFlashesAndASquashSettles()
    {
        dynamic health = New("Health");
        var sprite = new Sprite { Color = new(1, 0, 0, 1) };
        var me = PutPlayer(default, (object)health, sprite, New("FlashWhenHurt"), New("Squash"));
        var play = Play();
        Run(play, 0.5f);
        Assert.Equal(new(1, 0, 0, 1), sprite.Color);
        Assert.Equal(1, me.Scale.Y, 2);
        health.Hurt(1);
        Run(play, 0.05f);
        Assert.Equal(new(4, 4, 4, 1), sprite.Color);
        Run(play, 0.2f);
        Assert.Equal(new(1, 0, 0, 1), sprite.Color);
    }

    [Fact]
    public void AFadeOpensAndLeadsOn()
    {
        dynamic fade = New("Fade");
        var panel = new Panel();
        Put("Fade", default, panel, (object)fade);
        var play = Play();
        Run(play, 0.6f);
        Assert.Equal(0, panel.Color.W);
        fade.Out("title");
        Run(play, 0.3f);
        Assert.InRange(panel.Color.W, 0.5f, 0.7f);
        Run(play, 0.3f);
        Assert.Equal("title", _loaded);
    }

    [Fact]
    public void ACoinWithASoundIsCollected()
    {
        PutPlayer(default);
        Put("Coin", default, Box(solid: false), New("Coin"));
        Run(Play(), 0.1f);
        Assert.Null(_scene.Find("Coin"));
    }

    // ---- samples: Scripting by example, and the examples of the reference ----

    /// <summary>A page may show a script more than once as it grows, so each round has another version of those.</summary>
    private ScriptHost Samples(int round = int.MaxValue) => Compiled(SampleFiles.SelectMany(Code).GroupBy(NameOf).Select(g => g.ElementAt(Math.Min(round, g.Count() - 1))));

    /// <summary>Every sample, on an object that has one of everything: it is touched, pressed and typed into, and nothing may go wrong.</summary>
    [Fact]
    public void EverySampleRuns()
    {
        foreach (var name in SampleFiles.SelectMany(Code).SelectMany(c => Regex.Matches(c, @"Spawn\(""(\w+)""|Prefab = ""(\w+)""|Bullet = ""(\w+)""|\(""(Gold|Potion|Sword)"",").SelectMany(m => m.Groups.Values.Skip(1))).Where(g => g.Success).Select(g => g.Value).Distinct())
            Prefab(name, new Body { Weight = 0 }, new BallCollider { Radius = 5 });
        foreach (var name in SampleFiles.SelectMany(Code).SelectMany(c => Regex.Matches(c, @"Button\(""(\w+)""\)")).Select(m => m.Groups[1].Value).Distinct()) _input.Button(name).Bind(Key.F);

        Prefab("Guest", new Sprite());

        var most = SampleFiles.SelectMany(f => Code(f).GroupBy(NameOf)).Max(g => g.Count());
        var played = new HashSet<string>();
        for (var round = 0; round < most; round++)
        {
            var scripts = Samples(round);
            try
            {
                foreach (var type in scripts.Assembly!.GetTypes().Where(t => t.IsSubclassOf(typeof(Behaviour)) && !t.IsAbstract))
                {
                    var wrong = new List<string>();
                    var scene = new Scene(_host) { Name = "level" };
                    var it = scene.Add("It");
                    foreach (var part in new Behaviour[]
                    {
                        new Sprite(), new Shape3D(), new Model3D(), new Label(), new Particles(), new Animations(), new GameCamera(), new CameraEffects(), new PictureShader(),
                        new CameraPicture(), new Daylight(), new Spin(), new BoxCollider { Solid = false }, new BallCollider { Solid = false }, new CapsuleCollider { Solid = false },
                        new SoundSource(), new ScreenText(), new Panel(), new Button(), new Slider(), new TextBox(),
                    }) it.Add(part);
                    if (!type.Name.StartsWith("Walk", StringComparison.Ordinal) && type.Name != "FallsDown") it.Add(new Body { Weight = 0 });
                    var script = it.Add((Behaviour)Activator.CreateInstance(type)!);
                    var player = scene.Add("Player");
                    player.Position = new(500, 0, 0);
                    player.Add(new PlayerControl { Style = ControlStyle.TopDown });
                    player.Add(new BoxCollider { Size = new(40, 40, 1) });
                    foreach (var name in (string[])["Crate", "Hat", "Sign", "Lamp"]) { scene.Add(name).Position = new(2000, 0, 0); }
                    foreach (var name in (string[])["Sure?", "Game over"]) scene.Add(name).Add(new Menu { Pauses = false });
                    var start = scene.Add("Start"); // a scene has players only if it has one of these
                    start.Position = new(3000, 0, 0);
                    start.Add(new PlayerStart { Prefab = "Guest" });

                    var play = new ScenePlayer(scene, name => new Scene(_host) { Name = name }, wrong.Add);
                    Run(play, 0.1f);
                    _input.SetKey(Key.F, true);
                    Run(play, 0.1f);
                    _input.SetKey(Key.F, false);
                    player.Position = it.Destroyed ? default : it.Position + new Vector3(1, 1, 0);
                    Run(play, 0.2f);
                    player.Position = new(5000, 0, 0);
                    Run(play, 0.2f);
                    if (!it.Destroyed && play.Scene == scene)
                    {
                        script.OnPress();
                        script.OnSlide(0.7f);
                        script.OnEnter("rose");
                        script.OnJoin(scene.Me!);
                        Run(play, 0.5f);
                    }
                    play.Stop();
                    Assert.True(wrong.Count == 0, $"{type.Name}: {string.Join("\n", wrong)}");
                    played.Add(type.Name);
                }
            }
            finally { scripts.Unload(); }
        }
        Assert.Equal(SampleFiles.SelectMany(Code).Select(NameOf).Distinct().Order(), played.Order());
    }

    /// <summary>The samples do what is said beside them.</summary>
    [Fact]
    public void SamplesDoWhatTheySay()
    {
        var scripts = Samples();
        dynamic New(string name) => new Script(Make(scripts, name));
        SceneObject At(string name, float x, float y, string sample, params object[] others) => Put(name, new(x, y, 0), [.. others, (object)New(sample)]);
        try
        {
            _input.Button("Use").Bind(Key.F);
            _input.Button("Right").Bind(Key.D);
            var player = Put("Player", new(-900, 0, 0), Box(), new PlayerControl { Style = ControlStyle.TopDown, Speed = 0 });
            var counter = new ScreenText();
            At("Counter", 0, 0, "GoldCounter", counter);
            var picture = new Sprite();
            var coin = At("Gold coin", 0, 0, "GoldCoin", Box(solid: false), picture);
            Put("Left wall", new(-100, 1000, 0), Box(20, 100));
            Put("Right wall", new(100, 1000, 0), Box(20, 100));
            var bumps = At("Bumps", 0, 1000, "Bumps", Box(20, 20));
            var byHand = At("By hand", 0, 2000, "WalksByHand", Box());
            var goes = At("Goes", 0, 0, "GoesTo");
            dynamic patrol = New("Patrols"); // a list in Lua begins empty
            patrol.Places = new List<Vector3> { default, new(200, 0, 0), new(200, 100, 0) };
            var patrols = Put("Patrols", default, (object)patrol);
            var flies = At("Flies", 0, 0, "FliesAhead");
            flies.Rotation.Z = 90;
            var looks = At("Looks", -900, -100, "LooksAt");
            Put("Floor", new(0, 2980, 0), Box(400, 40));
            var falls = At("Falls", 100, 3200, "FallsDown", Box());
            var walks = At("Stays", 0, 3021, "StaysOnTop", Box());
            var sign = Put("Sign", default);
            At("Blinker", 0, 0, "Blinks");
            dynamic ticks = New("Ticks"), traffic = New("Traffic"), feeler = New("Feeler");
            Put("Clocks", default, (object)ticks, (object)traffic);
            Put("Feeler", new(-60, 1000, 0), (object)feeler);
            var crate = Put("Crate", new(50, 5000, 0));
            var carrier = At("Carrier", 0, 5000, "Carries");
            var blown = new Body { Weight = 0 };
            Put("Leaf", new(0, 7000, 0), new BallCollider(), blown);
            At("Wind", 0, 7000, "Wind", new BoxCollider { Size = new(500, 500, 1), Solid = false });

            var play = Play();
            _input.SetKey(Key.D, true);
            Run(play, 0.25f);
            Assert.True(sign.Active);
            Assert.Equal("green", (string)traffic.Shows);
            Run(play, 0.5f);
            Assert.False(sign.Active);
            Run(play, 0.27f);
            _input.SetKey(Key.D, false);
            Assert.InRange(byHand.Position.X, 195, 210);
            Assert.InRange(goes.Position.X, 145, 158);
            Assert.InRange(patrols.Position.X, 98, 104);
            Assert.Equal((0, true), (MathF.Round(flies.Position.X), flies.Position.Y is > 195 and < 210));
            Assert.Equal(90, looks.Rotation.Z, 1);
            Assert.InRange(falls.Position.Y, 3019, 3022);
            Assert.Equal(2, (int)ticks.Count);
            Assert.InRange(coin.Rotation.Z, 88, 94);
            Assert.InRange(blown.Velocity.X, 500, 620);
            Assert.Contains((string)feeler.Sees, (string[])["Bumps", "Right wall"]);

            // The crate goes along, and stays where it is put down.
            _input.SetKey(Key.F, true);
            Run(play, 0.05f);
            _input.SetKey(Key.F, false);
            carrier.Position.X += 300;
            Assert.Equal(350, crate.WorldPosition.X);
            Run(play, 0.05f);
            _input.SetKey(Key.F, true);
            Run(play, 0.05f);
            _input.SetKey(Key.F, false);
            carrier.Position.X += 300;
            Assert.Equal(350, crate.WorldPosition.X);

            // The coin counts, is gone, and comes back.
            player.Position = coin.Position;
            Run(play, 0.1f);
            Assert.Equal(("Gold: 1", 0f), (counter.Text, picture.Color.W));
            player.Position = new(-900, 0, 0);
            Run(play, 5);
            Assert.Equal(1, picture.Color.W);
            player.Position = coin.Position;
            Run(play, 0.1f);
            Assert.Equal("Gold: 2", counter.Text);

            Assert.Equal(new(300, 0, 0), goes.Position);
            Assert.Equal("red", (string)traffic.Shows);
            Assert.InRange(bumps.Position.X, -81, 81);
            Run(play, 20);
            Assert.InRange(walks.Position.Y, 3015, 3025); // it never fell off
            Assert.InRange(bumps.Position.X, -81, 81);
        }
        finally { scripts.Unload(); }
    }
}
