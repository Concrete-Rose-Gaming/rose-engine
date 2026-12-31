using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

public partial class TouchLog : Behaviour
{
    public int Touches;
    public string Last = "";
    public bool Throws;
    public override void Update(float seconds) { if (Throws) throw new InvalidOperationException("broken"); }
    public override void OnTouch(SceneObject other) { Touches++; Last = other.Name; }
}

/// <summary>Scenes, playing them, and what the editor does with a project, without a window.</summary>
[Collection("scripts")] // the scripts of a project are known to all while they are loaded
public sealed class EditorTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-editor-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;

    public EditorTests()
    {
        var empty = Directory.CreateDirectory(Path.Combine(_folder, "empty")).FullName;
        using (var stream = File.Create(Path.Combine(empty, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(empty), _input);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Scene NewScene(bool is3D = false) => new(_host) { Name = "test", Is3D = is3D };

    private static SceneObject Box(Scene scene, string name, Vector3 at, Vector3 size, bool solid = true)
    {
        var o = scene.Add(name);
        o.Position = at;
        o.Add(new BoxCollider { Size = size, Solid = solid });
        return o;
    }

    private static ScenePlayer Play(Scene scene, List<string>? errors = null, Func<string, Scene>? load = null) =>
        new(scene, load ?? (_ => throw new FileNotFoundException("no such scene")), e => (errors ?? throw new Xunit.Sdk.XunitException(e)).Add(e));

    private static void Run(ScenePlayer player, float seconds)
    {
        for (var i = 0; i < seconds * 60; i++) { player.Update(1 / 60f); player.FixedUpdate(1 / 60f); }
    }

    [Fact]
    public void AProjectCanHaveShadersOfItsOwn()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "shaders"), "Shaders", Template("2D"));
        var path = project.CreateShader("Old television");
        Assert.Throws<IOException>(() => project.CreateShader("Old television"));
        Assert.Throws<InvalidDataException>(() => project.CreateShader("a/b"));
        Assert.Equal([path], project.ShaderFiles);
        Assert.Equal("Old television", EditorProject.ShaderName(path));
        var build = project.Build();
        Assert.True(build.Succeeded, string.Join("\n", build.ContentErrors));
        Assert.Empty(project.ShaderProblems(build.ContentErrors));

        File.WriteAllText(path, File.ReadAllText(path).Replace("return color;", "return colour;", StringComparison.Ordinal));
        build = project.Build();
        var problem = Assert.Single(project.ShaderProblems(build.ContentErrors));
        Assert.Equal((path, 20), (problem.File, problem.Line));
        Assert.Contains("colour", problem.Message);
        Assert.Empty(build.ScriptProblems); // the game can still be tried
    }

    [Fact]
    public void ASceneReadsBackAsItWasWritten()
    {
        var scene = NewScene(is3D: true);
        scene.Background = new(0.1f, 0.2f, 0.3f);
        scene.Realistic = true;
        scene.Sun = new(33, 44);
        var o = scene.Add("Tür \"1\"");
        (o.Position, o.Rotation, o.Scale, o.Active) = (new(1, 2, 3), new(4, 5, 6), new(7, 8, 9), false);
        o.Add(new Shape3D { Shape = ShapeKind.Ramp, Color = new(1, 0.5f, 0, 1) });
        o.Add(new PlayerControl { Style = ControlStyle.Platformer, Speed = 12 });
        scene.RemoveNow(scene.Add("gone"));

        var text = SceneFile.Write(scene);
        var back = SceneFile.Read(text, _host, "test");
        Assert.Equal(text, SceneFile.Write(back));
        Assert.Equal(12, back.Objects[0].Get<PlayerControl>()!.Speed);
        Assert.False(back.Objects[0].Active);
        Assert.Equal(3, back.Add("next").Id); // 2 was used once: never again
    }

    [Fact]
    public void AMissingScriptsComponentIsKeptAndAWrongFieldIsLeftOut()
    {
        const string text = """
            { "version": 1, "scene": { "3d": false }, "objects": [
              { "id": 1, "name": "a", "components": [
                { "$type": "Vanished", "Power": [1, 2, 3] },
                { "$type": "Rose.Scenes.PlayerControl", "Speed": 7, "Renamed": 1, "Gravity": "fast" } ] },
              { "id": 1, "name": "twin", "components": [] } ] }
            """;
        var warnings = new List<string>();
        var scene = SceneFile.Read(text, _host, "test", warnings.Add);
        Assert.Equal(3, warnings.Count);
        Assert.Equal(7, scene.Objects[0].Get<PlayerControl>()!.Speed);
        Assert.Equal(1800, scene.Objects[0].Get<PlayerControl>()!.Gravity);
        Assert.NotEqual(scene.Objects[0].Id, scene.Objects[1].Id);
        var again = SceneFile.Write(scene);
        Assert.Contains("Vanished", again);
        Assert.Contains("Power", again);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "version": 99, "scene": {}, "objects": [] }""")]
    public void AFileThatIsNotASceneSaysSo(string text) => Assert.Throws<InvalidDataException>(() => SceneFile.Read(text, _host, "test"));

    [Theory]
    [InlineData("../secret")]
    [InlineData("a/b")]
    [InlineData("")]
    public void ASceneNameNeverLeavesTheFolder(string name) => Assert.Throws<InvalidDataException>(() => GameProject.ScenePath(_folder, name));

    [Fact]
    public void MovingStopsAtSolidBoxesAndSlidesAlongThem()
    {
        var scene = NewScene();
        var me = Box(scene, "me", default, new(10, 10, 1));
        Box(scene, "wall", new(50, 0, 5), new(10, 200, 1));
        Box(scene, "coin", new(20, 0, 0), new(5, 5, 1), solid: false);
        Assert.Equal(Blocked.X, me.Move(new Vector2(1000, 7)));
        Assert.Equal(40, me.Position.X, 3);
        Assert.Equal(7, me.Position.Y, 3);
        Assert.Equal(Blocked.None, me.Move(new Vector2(-5, 0)));
    }

    [Fact]
    public void ThePlayerFallsLandsAndJumpsAsHighAsAsked()
    {
        var scene = NewScene();
        Box(scene, "floor", new(0, -100, 0), new(1000, 20, 1));
        var me = Box(scene, "me", default, new(20, 20, 1));
        me.Add(new PlayerControl { Style = ControlStyle.Platformer, JumpHeight = 100, Gravity = 1000 });
        var player = Play(scene);
        Run(player, 1.5f);
        Assert.Equal(-80, me.Position.Y, 1);
        _input.SetKey(Key.Space, true);
        var top = float.MinValue;
        for (var i = 0; i < 60; i++) { Run(player, 1 / 60f); top = MathF.Max(top, me.Position.Y); }
        Assert.InRange(top + 80, 85, 101);
    }

    [Fact]
    public void TouchingIsToldOnceOnBothSidesUntilTheyPart()
    {
        var scene = NewScene(is3D: true);
        var a = Box(scene, "a", default, Vector3.One);
        var b = Box(scene, "b", new(5, 0, 0), Vector3.One, solid: false);
        var (la, lb) = (a.Add(new TouchLog()), b.Add(new TouchLog()));
        var player = Play(scene);
        Run(player, 0.1f);
        Assert.Equal(0, la.Touches);
        b.Position = new(0.5f, 0, 0);
        Run(player, 0.1f);
        Assert.Equal((1, "b", 1, "a"), (la.Touches, la.Last, lb.Touches, lb.Last));
        b.Position = new(5, 0, 0);
        Run(player, 0.1f);
        b.Position = default;
        Run(player, 0.1f);
        Assert.Equal(2, la.Touches);
    }

    [Fact]
    public void AScriptThatThrowsIsReportedOnceAndTheRestGoesOn()
    {
        var scene = NewScene();
        scene.Add("bad").Add(new TouchLog { Throws = true });
        var spinning = scene.Add("good");
        spinning.Add(new Spin { Speed = new(0, 0, 60) });
        var errors = new List<string>();
        Run(Play(scene, errors), 1);
        Assert.Contains("TouchLog on 'bad'", Assert.Single(errors));
        Assert.Equal(60, spinning.Rotation.Z, 0);
    }

    [Fact]
    public void ASceneThatIsNotThereLeavesTheGameRunning()
    {
        var scene = NewScene();
        var errors = new List<string>();
        var player = Play(scene, errors);
        scene.Load("nowhere");
        Run(player, 0.1f);
        Assert.Single(errors);
        Assert.Same(scene, player.Scene);
    }

    [Fact]
    public void SpawnCopiesATemplateThatIsSwitchedOff()
    {
        var scene = NewScene();
        var template = scene.Add("bullet");
        template.Active = false;
        template.Add(new Spin { Speed = new(0, 0, 5) });
        var copy = scene.Spawn(scene.FindTemplate("bullet")!, new Vector2(3, 4));
        Assert.Null(scene.Find("nothing"));
        Assert.True(copy.Active);
        Assert.NotSame(template.Get<Spin>(), copy.Get<Spin>());
        Assert.Equal(5, copy.Get<Spin>()!.Speed.Z);
    }

    [Fact]
    public void UndoAndRedoGoThroughEveryStateAndKnowWhatIsSaved()
    {
        var scene = NewScene();
        var history = new History(() => scene, m => Assert.Fail(m));
        var states = new List<string> { SceneFile.Write(scene) };
        void Did() => states.Add(SceneFile.Write(scene));
        foreach (var name in new[] { "a", "b", "c" }) { history.Do("add", [], () => [scene.Add(name)]); Did(); }
        history.Do("move", [scene.Objects[1]], () => scene.Objects[1].Position = new(5, 5, 5)); Did();
        history.MarkSaved();
        history.Do("delete", scene.Objects.Take(2).ToList(), () => { scene.RemoveNow(scene.Objects[0]); scene.RemoveNow(scene.Objects[0]); }); Did();
        history.Do("nothing", scene.Objects.ToList(), () => { });
        history.Do("settings", [], () => scene.Background = Vector3.One); Did();
        Assert.True(history.Unsaved);

        string Objects(string text) => System.Text.RegularExpressions.Regex.Replace(text, "\"lastId\": \\d+", "");
        for (var i = states.Count - 2; i >= 0; i--) { Assert.NotNull(history.Undo()); Assert.Equal(Objects(states[i]), Objects(SceneFile.Write(scene))); Assert.Equal(i != 4, history.Unsaved); }
        Assert.Null(history.Undo());
        for (var i = 1; i < states.Count; i++) { Assert.NotNull(history.Redo()); Assert.Equal(Objects(states[i]), Objects(SceneFile.Write(scene))); }
        Assert.Null(history.Redo());
        // Going back past the save and doing something else: the file can no longer be reached.
        for (var i = 0; i < 4; i++) history.Undo();
        history.Do("add", [], () => [scene.Add("d")]);
        history.Undo();
        Assert.True(history.Unsaved);
    }

    internal static string Template(string kind) => Path.Combine(AppContext.BaseDirectory, "Built", "Editor", "Templates", kind);

    [Fact]
    public void EveryStarterProjectBuildsAndItsScenesKnowEveryScript()
    {
        foreach (var kind in new[] { "2D", "3D", "Online", "Adventure", "Empty" })
        {
            var project = EditorProject.Create(Path.Combine(_folder, kind), "A \"game\"", Template(kind));
            var build = project.Build();
            Assert.True(build.Succeeded, string.Join("\n", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
            var scripts = new ScriptHost();
            scripts.Load(build.Scripts, build.Tools);
            var host = new SceneHost(new DataStore(project.Built), _input);
            host.Prefabs.Folder = project.Prefabs;
            var scene = SceneFile.Load(GameProject.ScenePath(project.Scenes, project.Info.StartScene), host, m => Assert.Fail(m));
            Assert.Contains(scene.Objects, o => o.Get<GameCamera>() is not null);
            var player = Play(scene);
            Run(player, 2);
            if (scene.Find("Player") is { } me) Assert.True(me.Position.Y > -300, $"{kind}: the player fell out of the world");
            scripts.Unload();
            Assert.Equal("A \"game\"", EditorProject.Open(project.Root).Info.Name);
            Assert.Throws<IOException>(() => EditorProject.Create(project.Root, "again", Template(kind)));
        }
    }

    /// <summary>
    /// Projects as earlier versions of the editor made them. They open, build and play without a complaint, and are the same after they
    /// are saved. Never change them: put new ones beside them, as README.md says under "A new version".
    /// </summary>
    [Fact]
    public void ProjectsFromEveryEarlierVersionStillWork()
    {
        var projects = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "OldProjects"), GameProject.FileName, SearchOption.AllDirectories);
        Assert.True(projects.Length >= 4);
        foreach (var file in projects)
        {
            var kind = Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "OldProjects"), Path.GetDirectoryName(file)!);
            var folder = Path.Combine(_folder, "old", kind);
            foreach (var from in Directory.GetFiles(Path.GetDirectoryName(file)!, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(folder, Path.GetRelativePath(Path.GetDirectoryName(file)!, from));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to);
            }
            var project = EditorProject.Open(folder);
            var build = project.Build();
            Assert.True(build.Succeeded, kind + ": " + string.Join("\n", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
            var scripts = new ScriptHost();
            scripts.Load(build.Scripts, build.Tools);
            var host = new SceneHost(new DataStore(project.Built), _input);
            host.Prefabs.Folder = project.Prefabs;
            foreach (var name in project.SceneNames)
            {
                var path = GameProject.ScenePath(project.Scenes, name);
                var scene = SceneFile.Load(path, host, m => Assert.Fail($"{kind}: {m}"));
                var saved = SceneFile.Write(scene);
                Assert.Equal(saved, SceneFile.Write(SceneFile.Read(saved, host, name, m => Assert.Fail($"{kind}, saved: {m}"))));
                Run(Play(scene), 2);
                if (scene.Find("Player") is { } me) Assert.True(me.Position.Y > -300, $"{kind}: the player fell out of the world");
            }
            scripts.Unload();
        }
    }

    [Fact]
    public void AProjectFromAnOlderVersionIsCopiedFirstAndANewerOneIsLeftAlone()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Game", Template("Empty"));
        Assert.Equal(EngineVersion.Number, project.Info.Engine);
        Assert.Null(EditorProject.Open(project.Root).Note);
        Assert.False(Directory.Exists(project.Backups));

        void Said(string engine)
        {
            var info = GameProject.Load(project.FilePath);
            info.Engine = engine;
            info.Save(project.FilePath);
        }
        var scene = GameProject.ScenePath(project.Scenes, "main");
        var before = File.ReadAllText(scene);
        Said("0.2.5");
        Assert.Contains("0.2.5", EditorProject.Open(project.Root).Note);
        Assert.Equal(EngineVersion.Number, GameProject.Load(project.FilePath).Engine);
        var copy = Path.Combine(project.Backups, "From 0.2.5");
        Assert.Equal("0.2.5", GameProject.Load(Path.Combine(copy, GameProject.FileName)).Engine);
        // Back there once more after a while: the first copy is the one to keep.
        File.WriteAllText(scene, before + " ");
        Said("0.2.5");
        EditorProject.Open(project.Root);
        Assert.Equal(before, File.ReadAllText(Path.Combine(copy, "Scenes", "main.scene")));

        Said("999.0.0");
        Assert.Contains("999.0.0", Assert.Throws<InvalidDataException>(() => EditorProject.Open(project.Root)).Message);
        Assert.Equal("999.0.0", GameProject.Load(project.FilePath).Engine);
    }

    [Theory]
    [InlineData("0.4.0", "0.4.9", 0)]
    [InlineData("0.4.0", "0.10.0", -1)]
    [InlineData("1.0.0-beta", "0.10.0", 1)]
    [InlineData("", "0.0.1", -1)]
    public void VersionsCompareByTheirFirstTwoNumbers(string a, string b, int order) => Assert.Equal(order, EngineVersion.Compare(a, b));

    [Fact]
    public void ScriptErrorsSayWhichFileAndLine()
    {
        File.WriteAllText(Path.Combine(_folder, "Bad.cs"), "public partial class Bad : Behaviour\n{\n    int x = \"no\";\n}\n");
        File.WriteAllText(Path.Combine(_folder, "Closed.cs"), "public class Closed : Behaviour { }\n");
        var (assembly, problems) = ScriptCompiler.Compile([_folder]);
        Assert.Null(assembly);
        Assert.Contains(problems, p => p.File.EndsWith("Bad.cs", StringComparison.Ordinal) && p.Line == 3);
        Assert.Contains(problems, p => p.File.EndsWith("Closed.cs", StringComparison.Ordinal) && p.Message.Contains("partial", StringComparison.Ordinal));
    }

    /// <summary>A plugin with a bit of everything, and a tool that uses its script.</summary>
    private string Forest(string engine = "0.4.0")
    {
        var folder = Path.Combine(_folder, "downloads", "forest-main");
        foreach (var part in new[] { "Scripts", "Tools", "Content", "Prefabs" }) Directory.CreateDirectory(Path.Combine(folder, part));
        File.WriteAllText(Path.Combine(folder, "plugin.rose"), $$"""{ "name": "Forest", "version": "1.2", "author": "Ann", "about": "Trees", "engine": "{{engine}}" }""");
        File.WriteAllText(Path.Combine(folder, "Scripts", "Tree.cs"), "namespace Forest;\npublic partial class Tree : Behaviour { public float Height = 3; }\n");
        File.WriteAllText(Path.Combine(folder, "Tools", "Plant.cs"), "namespace Forest;\npublic partial class Plant : EditorTool { public int Trees = 2; public override void Run() { for (var i = 0; i < Trees; i++) Editor.Scene.Add(\"Tree\").Add(new Tree()); } }\n");
        File.Copy(Directory.EnumerateFiles(Template("2D"), "*.png", SearchOption.AllDirectories).First(), Path.Combine(folder, "Content", "leaf.png"), overwrite: true);
        File.WriteAllText(Path.Combine(folder, "Prefabs", "Oak.prefab"), """{ "version": 1, "scene": { "3d": false }, "lastId": 1, "objects": [{ "id": 1, "name": "Oak", "position": [0, 0, 0], "components": [{ "$type": "Forest.Tree", "Height": 7 }] }] }""");
        return folder;
    }

    [Fact]
    public void APluginBringsScriptsToolsContentAndPrefabs()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Game", Template("2D"));
        var zip = Path.Combine(_folder, "forest.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(Forest(), zip, System.IO.Compression.CompressionLevel.Fastest, includeBaseDirectory: true);
        var offered = project.LookAtPlugin(zip);
        Assert.Equal(("Forest 1.2", "Ann", true), (offered.Text, offered.Author, offered.HasPrograms));
        Assert.Empty(project.Plugins); // looking is not adding
        project.AddPlugin(offered);
        Assert.Equal("Forest", Assert.Single(project.Plugins).Key);

        var build = project.Build();
        Assert.True(build.Succeeded, string.Join("\n", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
        Assert.Empty(build.ToolProblems);
        Assert.NotNull(build.Tools);
        Assert.Contains(Formats.Manifest.Read(File.ReadAllBytes(Path.Combine(project.Built, Formats.Manifest.FileName))).Entries, e => e.Name == "Forest/leaf");
        Assert.Contains("Oak", project.PrefabNames);
        Assert.StartsWith(project.PluginsFolder, project.PrefabFile("Oak"));
        Assert.StartsWith(project.Prefabs + Path.DirectorySeparatorChar, project.PrefabFile("new"));

        // The scripts, the tools that use them, and prefabs made of them work together.
        var scripts = new ScriptHost();
        scripts.Load(build.Scripts, build.Tools);
        try
        {
            _host.Prefabs.Folder = project.Prefabs;
            _host.Prefabs.More = project.PrefabFolders.Skip(1).ToList();
            var scene = NewScene();
            var oak = scene.Spawn("Oak", Vector2.Zero);
            Assert.Equal("Forest.Tree", oak.Behaviours.Single().DataTypeName);
            Assert.True(DataTypes.TryFind("Forest.Plant", out _, out var make));
            var plant = (Editing.EditorTool)make();
            plant.Editor = new OnlyAScene(scene);
            plant.Run();
            Assert.Equal(2, scene.Objects.Count(o => o.Name == "Tree"));
        }
        finally { scripts.Unload(); }

        // The game has it all but the tools.
        var player = Directory.CreateDirectory(Path.Combine(_folder, "player")).FullName;
        File.WriteAllText(Path.Combine(player, "RosePlayer"), "program");
        Assert.EndsWith(Path.Combine("Game", "Play Game"), project.Exporter.Export(Path.Combine(_folder, "out"), player, player)); // the folder is called Game already
        var game = Path.Combine(_folder, "out", "Game", "Game");
        Assert.True(File.Exists(Path.Combine(game, "Prefabs", "Oak.prefab")));
        Assert.DoesNotContain("Plant", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(game, "Scripts.dll"))));

        // Again over itself, and out: what was there is never lost.
        project.AddPlugin(project.LookAtPlugin(Forest()));
        Assert.Single(project.Plugins);
        Assert.True(File.Exists(Path.Combine(project.RemovePlugin(project.Plugins[0]), "Tools", "Plant.cs")));
        Assert.Empty(project.Plugins);
        Assert.Equal(["Plugin Forest 1.2", "Plugin Forest 1.2 (2)"], Directory.EnumerateDirectories(project.Backups).Select(Path.GetFileName).Order());
        Assert.DoesNotContain("Oak", project.PrefabNames);
    }

    private sealed class OnlyAScene(Scene scene) : Editing.IEditor
    {
        public Scene Scene => scene;
        public IReadOnlyList<SceneObject> Selected => [];
        public void Select(IEnumerable<SceneObject> objects) { }
        public void Change(string what, Action change) => change();
        public string Folder => "";
        public IReadOnlyList<string> Scenes => [];
        public IReadOnlyList<string> Prefabs => [];
        public Scene ReadScene(string name) => throw new FileNotFoundException();
    }

    [Fact]
    public void WhatIsNoPluginOrFromTheFutureIsNotAdded()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Game", Template("Empty"));
        Assert.Throws<FileNotFoundException>(() => project.LookAtPlugin(_folder));
        Assert.Contains("999.0", Assert.Throws<InvalidDataException>(() => project.LookAtPlugin(Forest("999.0"))).Message);
        Assert.Throws<InvalidDataException>(() => project.CreatePlugin("Game"));
        Assert.Throws<InvalidDataException>(() => project.CreatePlugin("../out"));
        project.CreatePlugin("Mine");
        Assert.Throws<IOException>(() => project.CreatePlugin("Mine"));
        Assert.True(project.Build().Succeeded);
    }

    [Fact]
    public void AToolThatDoesNotCompileKeepsNobodyFromPlaying()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Game", Template("2D"));
        project.CreateTool("LineUp");
        Assert.Empty(project.Build().ToolProblems);
        File.WriteAllText(Path.Combine(project.Tools, "Bad.cs"), "public partial class Bad : EditorTool\n{\n    int x = \"no\";\n}\n");
        var build = project.Build();
        Assert.True(build.Succeeded);
        Assert.NotNull(build.Scripts);
        Assert.Null(build.Tools);
        Assert.Equal(3, Assert.Single(build.ToolProblems).Line);
    }

    [Fact]
    public void AStepThatWentWrongIsTakenBackForGood()
    {
        var scene = NewScene();
        var a = scene.Add("a");
        var history = new History(() => scene, _ => { });
        history.Do("Rename", [a], () => a.Name = "b");
        history.Begin(scene.Objects);
        a.Position = new(5, 0, 0);
        var added = scene.Add("half");
        history.End("Broken", [added]);
        history.TakeBack();
        Assert.Equal((0f, "b"), (Assert.Single(scene.Objects).Position.X, scene.Objects[0].Name));
        Assert.Null(history.RedoLabel);
        Assert.Equal("Rename", history.UndoLabel);
        // One that changed nothing left no step, so nothing else is taken back for it.
        history.Begin(scene.Objects);
        history.End("Nothing");
        history.TakeBack();
        Assert.Equal("Rename", history.UndoLabel);
    }

    [Fact]
    public void ExportIsTheWholeGameAndNeverReplacesAnotherFolder()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Cave: Two", Template("2D"));
        var player = Directory.CreateDirectory(Path.Combine(_folder, "player")).FullName;
        File.WriteAllText(Path.Combine(player, "RosePlayer.exe"), "program");
        File.WriteAllText(Path.Combine(player, "SDL3.dll"), "library");
        var output = Path.Combine(_folder, "out");
        for (var i = 0; i < 2; i++) // again, over itself
        {
            var exe = project.Exporter.Export(output, player, Path.Combine(AppContext.BaseDirectory, "Built", "Editor"));
            Assert.Equal(Path.Combine(output, "Cave_ Two", "Cave_ Two.exe"), exe);
            Assert.True(File.Exists(exe));
        }
        var game = Path.Combine(output, "Cave_ Two", "Game");
        Assert.All(new[] { "project.rose", "Scripts.dll", "Scenes/main.scene", "Content/manifest.bin" }, f => Assert.True(File.Exists(Path.Combine(game, f)), f));
        Assert.Empty(Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories));

        // A server is without what only a screen needs, and one put over it keeps its players.
        for (var i = 0; i < 2; i++) Assert.Equal(Path.Combine(output, "Cave_ Two Server", "Server.exe"), project.Exporter.ExportServer(output, player));
        var server = Path.Combine(output, "Cave_ Two Server");
        Assert.True(File.Exists(Path.Combine(server, "Game", "Scripts.dll")));
        Assert.False(Directory.Exists(Path.Combine(server, "Game", "Engine")));
        Assert.False(File.Exists(Path.Combine(server, "SDL3.dll")));
        Assert.DoesNotContain("chmod", File.ReadAllText(Path.Combine(server, "Read me.txt")));
        Directory.CreateDirectory(Path.Combine(server, "Players"));
        project.Exporter.ExportServer(output, player);
        Assert.True(Directory.Exists(Path.Combine(server, "Players")));
        var linux = Directory.CreateDirectory(Path.Combine(_folder, "linux")).FullName;
        File.WriteAllText(Path.Combine(linux, "RosePlayer"), "program");
        Assert.Equal(Path.Combine(output, "Cave_ Two Server", "Server"), project.Exporter.ExportServer(output, linux));
        Assert.Contains("chmod +x Server", File.ReadAllText(Path.Combine(server, "Read me.txt")));

        // One that fails on the way, because the old program is running, leaves the old game, and the next one works.
        Directory.CreateDirectory(Path.Combine(output, "Cave_ Two", "Lib"));
        File.WriteAllText(Path.Combine(player, "Lib"), "a file where there is a folder");
        Assert.ThrowsAny<Exception>(() => project.Exporter.Export(output, player, player));
        Assert.True(File.Exists(Path.Combine(game, "project.rose")));
        File.Delete(Path.Combine(player, "Lib"));
        project.Exporter.Export(output, player, player);
        Assert.False(Directory.Exists(game + ".part"));

        project.Info.Name = "Documents";
        Directory.CreateDirectory(Path.Combine(output, "Documents"));
        File.WriteAllText(Path.Combine(output, "Documents", "taxes.txt"), "mine");
        Assert.Throws<IOException>(() => project.Exporter.Export(output, player, player));
        Assert.True(File.Exists(Path.Combine(output, "Documents", "taxes.txt")));
        Assert.Throws<FileNotFoundException>(() => project.Exporter.Export(output, Path.Combine(_folder, "none"), player));
    }
}
