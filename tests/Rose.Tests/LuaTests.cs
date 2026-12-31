using System.Numerics;
using System.Runtime.CompilerServices;
using Rose.Data;
using Rose.Editor;
using Rose.Multiplayer;
using Rose.Net;
using Rose.Scenes;
using Rose.Scripting;
using Rose.Server;
using Rose.Sim;

namespace Rose.Tests;

/// <summary>Scripts in Lua, compiled as the editor does it and played.</summary>
[Collection("scripts")] // the scripts of a project are known to all while they are loaded
public sealed class LuaTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-lua-").FullName;
    private readonly string _scripts;
    private readonly ScriptHost _loaded = new();
    private readonly SceneHost _host;
    private readonly List<string> _errors = new();

    public LuaTests()
    {
        _scripts = Directory.CreateDirectory(Path.Combine(_folder, "Scripts")).FullName;
        var empty = Directory.CreateDirectory(Path.Combine(_folder, "empty")).FullName;
        using (var stream = File.Create(Path.Combine(empty, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(empty), new Input());
        _host.Saves.Folder = Path.Combine(_folder, "Saves");
    }

    public void Dispose()
    {
        _loaded.Unload();
        Directory.Delete(_folder, recursive: true);
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(_scripts, file), text);

    private void Load(params (string File, string Text)[] files)
    {
        foreach (var (file, text) in files) Write(file, text);
        var (assembly, problems) = ScriptCompiler.Compile([_scripts]);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        _loaded.Load(assembly, null);
    }

    private ScriptProblem Problem(string file, string text)
    {
        Write(file, text);
        var (assembly, problems) = ScriptCompiler.Compile([_scripts]);
        Assert.Null(assembly);
        File.Delete(Path.Combine(_scripts, file));
        return Assert.Single(problems);
    }

    private static Behaviour Make(string name)
    {
        Assert.True(DataTypes.TryFind(name, out _, out var create), name);
        return (Behaviour)create();
    }

    private Scene NewScene() => new(_host) { Name = "test" };
    private ScenePlayer Play(Scene scene) => new(scene, _ => throw new FileNotFoundException("no such scene"), _errors.Add);

    private static void Run(ScenePlayer player, float seconds)
    {
        for (var i = 0; i < seconds * 60 - 0.5f; i++) { player.Update(1 / 60f); player.FixedUpdate(1 / 60f); }
    }

    /// <summary>Run a piece of Lua as a script does in Start, and get what it leaves in self.Out.</summary>
    private string Out(string body, string more = "")
    {
        Load(("Piece.lua", $"local Piece = Script {{ Out = \"\", List = List(\"\") }}\n{more}\nfunction Piece:Start()\n{body}\nend\nreturn Piece"));
        var scene = NewScene();
        scene.Add("other").Add(new Label { Text = "hello" });
        var script = scene.Add("me").Add(Make("Piece"));
        Run(Play(scene), 0.05f);
        Assert.True(_errors.Count == 0, string.Join("\n", _errors));
        return (string)script.GetType().GetField("Out")!.GetValue(script)!;
    }

    // ---- fields ----

    private const string Turret = """
        -- Rate = 5 in a comment is no field
        local Turret = Script {
            Rate = Field(2, { Tip = "Shots in a \"second\".", Min = 0, Max = 10 }),
            Spread = 0.1,
            Shots = Whole(3),
            Loud = true,
            Target = "Player",
            Story = Field("once", { Lines = true, Was = { "Tale", "Text" } }),
            Color = Vector4(1, 0.5, 0, 1),
            Tint = Field(Vector3(1, 2, 3), { Color = true }),
            Aim = Vector2(4, 5),
            Sound = Asset("Sound"),
            Trigger = Key.Space,
            Skin = Data(Material),
            Names = List(""),
            Left = Field(0, { Shared = true }),
            event = 1,
        }
        Turret.RunsOn = RunsOn.Players
        Turret.RunsWhilePaused = true
        Turret.Was = "Cannon"
        return Turret
        """;

    [Fact]
    public void FieldsAreThoseOfAComponent()
    {
        Load(("Turret.lua", Turret));
        var turret = Make("Turret");
        object? Is(string field) => turret.GetType().GetField(field)!.GetValue(turret);
        Assert.Equal([2f, 0.1f, 3, true, "Player", "once", new Vector4(1, 0.5f, 0, 1), new Vector3(1, 2, 3), new Vector2(4, 5), default(AssetId), Key.Space, null],
            new[] { "Rate", "Spread", "Shots", "Loud", "Target", "Story", "Color", "Tint", "Aim", "Sound", "Trigger", "Skin" }.Select(Is));
        Assert.Empty(Assert.IsType<List<string>>(Is("Names")));
        // In the order of the file, which is that of the Inspector.
        Assert.Equal(["Rate", "Spread", "Shots", "Loud", "Target", "Story", "Color", "Tint", "Aim", "Sound", "Trigger", "Skin", "Names", "Left", "event"],
            turret.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).Select(f => f.Name));
        T Has<T>(string field) => Assert.Single(turret.GetType().GetField(field)!.GetCustomAttributes(typeof(T), false).Cast<T>());
        Assert.Equal("Shots in a \"second\".", Has<DataTipAttribute>("Rate").Text);
        Assert.Equal((0f, 10f), (Has<DataRangeAttribute>("Rate").Min, Has<DataRangeAttribute>("Rate").Max));
        Assert.Equal(AssetKind.Sound, Has<DataKindAttribute>("Sound").Kind);
        Has<SharedAttribute>("Left");
        Has<DataLinesAttribute>("Story");
        Has<DataColorAttribute>("Tint");
        Assert.Equal((RunsOn.Players, true), (turret.RunsOn, turret.RunsWhilePaused));

        // Through a scene file, with the names from before.
        var scene = NewScene();
        scene.Add("gun").Add(turret);
        turret.GetType().GetField("Spread")!.SetValue(turret, 0.7f);
        turret.GetType().GetField("Story")!.SetValue(turret, "twice");
        var text = SceneFile.Write(scene).Replace("\"Story\"", "\"Tale\"", StringComparison.Ordinal).Replace("\"Turret\"", "\"Cannon\"", StringComparison.Ordinal);
        Assert.Contains("\"Spread\": 0.7", text);
        var back = SceneFile.Read(text, _host, "test", w => Assert.Fail(w)).Find("gun")!.Behaviours.Single();
        Assert.Equal((0.7f, "twice"), (back.GetType().GetField("Spread")!.GetValue(back), back.GetType().GetField("Story")!.GetValue(back)));
    }

    [Theory]
    [InlineData("local A = Script {}\nA.x = = 2\nreturn A", 2, "unexpected symbol near '='")]
    [InlineData("local A = Script {\n  Speed = 1,\n  Speeed = Field(1, { Tipp = \"a\" }),\n}\nreturn A", 3, "a field has no 'Tipp'. Did you mean 'Tip'?")]
    [InlineData("local A = Script {\n  Speed = {},\n}\nreturn A", 1, "Speed: a table cannot be a field")]
    [InlineData("local A = Script {\n  Fast = 1,\n  Object = 1,\n}\nreturn A", 3, "'Object' means something else")]
    [InlineData("local A = Script {}\n\nfunction A:update(seconds)\nend\nreturn A", 3, "the engine calls 'Update', and not 'update'")]
    [InlineData("local A = Script {}\nfunction A:Start()\nend\n", 3, "has to end with a line that returns the script")]
    [InlineData("local A = Script { Skin = Data(\"Nonsense\") }\nreturn A", 1, "there is no class of data called 'Nonsense'")]
    [InlineData("local A = Script { Open = 1 }\nfunction A:Open()\nend\nreturn A", 2, "a field and a function at once")]
    [InlineData("local A = Script {}\nlocal b = nil\nb.c = 1\nreturn A", 3, "attempt to index a nil value (local 'b')")]
    [InlineData("local A = Script {}\nA.RunsOn = \"Server\"\nreturn A", 2, "RunsOn takes one of")]
    [InlineData("require(\"Missing\")\nreturn Script {}", 1, "there is no Missing.lua")]
    public void MistakesSayWhichLine(string text, int line, string says)
    {
        var problem = Problem("A.lua", text);
        Assert.Contains(says, problem.Message);
        Assert.EndsWith("A.lua", problem.File);
        Assert.Equal(line, problem.Line);
    }

    [Fact]
    public void AMistakeInAFileThatOthersNeedIsSaidOnceAndThere()
    {
        Write("Wave.lua", "local Wave = {}\nWave.x = nil + 1\nreturn Wave");
        var problem = Problem("A.lua", "local Wave = require(\"Wave\")\nreturn Script {}");
        Assert.EndsWith("Wave.lua", problem.File);
        Assert.Equal(2, problem.Line);
    }

    [Fact]
    public void AScriptThatNeverEndsIsStopped()
    {
        var was = LuaWorld.Patience;
        LuaWorld.Patience = TimeSpan.FromSeconds(0.3);
        try
        {
            Assert.Contains("did not come to an end", Problem("A.lua", "local A = Script {}\nwhile true do end\nreturn A").Message);
            // Also one that catches everything.
            Load(("Loop.lua", "local Loop = Script {}\nfunction Loop:Update()\n  while true do pcall(function() while true do end end) end\nend\nreturn Loop"),
                ("Fine.lua", "local Fine = Script { Count = 0 }\nfunction Fine:Update() self.Count = self.Count + 1 end\nreturn Fine"));
            var scene = NewScene();
            scene.Add("a").Add(Make("Loop"));
            var fine = scene.Add("b").Add(Make("Fine"));
            Run(Play(scene), 0.1f);
            Assert.Contains("did not come to an end", Assert.Single(_errors));
            Assert.Contains("(Loop.lua:line 3)", _errors[0]);
            Assert.Equal(6f, fine.GetType().GetField("Count")!.GetValue(fine));
        }
        finally { LuaWorld.Patience = was; }
    }

    [Fact]
    public void AnErrorStopsTheComponentAndSaysWhere()
    {
        Load(("Bad.lua", "local Bad = Script {}\nfunction Bad:Start()\n  self:Go()\nend\nfunction Bad:Go()\n  local x\n  x.y = 1\nend\nreturn Bad"),
            ("Own.lua", "local Own = Script {}\nfunction Own:Start()\n\n  error(\"no ammo\")\nend\nreturn Own"),
            ("Typo.lua", "local Typo = Script {}\nfunction Typo:Start()\n  self.Object.Postion = Vector3(1, 2, 3)\nend\nreturn Typo"));
        var scene = NewScene();
        foreach (var name in new[] { "Bad", "Own", "Typo" }) scene.Add(name).Add(Make(name));
        Run(Play(scene), 0.1f);
        Assert.Equal(["Bad on 'Bad' stopped: attempt to index a nil value (local 'x') (Bad.lua:line 7)",
            "Own on 'Own' stopped: no ammo (Own.lua:line 4)",
            "Typo on 'Typo' stopped: a SceneObject has no 'Postion' to set. Did you mean 'Position'? (Typo.lua:line 3)"], _errors);
        // A click in the Console opens the file there.
        var place = ConsolePanel.PlaceInScript().Match(_errors[0]);
        Assert.Equal(("Bad.lua", "7"), (place.Groups[1].Value.Trim(), place.Groups[2].Value));
    }

    // ---- the engine from Lua ----

    [Theory]
    [InlineData("local v = Vector3(1, 2, 3) + Vector3(1, 1, 1) * 2 - -Vector3(1, 0, 0) self.Out = v.X .. ' ' .. v.Y .. ' ' .. v.Z", "4 4 5")]
    [InlineData("self.Out = tostring(Vector3(3, 4, 0):Length()) .. ' ' .. Vector3.Distance(Vector3.Zero, Vector3(0, 0, 2)) .. ' ' .. tostring(Vector2(1, 2) == Vector2(1, 2))", "5 2 true")]
    [InlineData("self.Object.Position = Vector3(0.1, 0, 0) self.Out = tostring(self.Object.Position.X == 0.1)", "true")]
    [InlineData("self.Out = self.Scene:Find('other'):Get(Label).Text .. self.Scene:Find('other'):Get('Label').Text", "hellohello")]
    [InlineData("self.Out = tostring(self.Scene:Find('nobody')) .. tostring(self.Object:Get(Sprite))", "nilnil")]
    [InlineData("self.Object:Add(Label).Text = 'new' self.Out = self.Object:Get(Label).Text", "new")]
    [InlineData("local s = Sprite() s.Color = Vector4(1, 0, 0, 1) self.Object:Add(s) self.Out = tostring(self.Object:Get(Sprite) == s)", "true")]
    [InlineData("self.Out = tostring(self.Object == self.Scene:Find('me')) .. tostring(self.Object:Get(Piece) == self) .. #self.Scene:All(Piece)", "truetrue1")]
    [InlineData("local names = {} for i, o in ipairs(self.Scene.Objects) do names[i] = o.Name end self.Out = table.concat(names, ',')", "other,me")]
    [InlineData("self.List:Add('a') self.List[2] = 'b' for i, s in ipairs(self.List) do self.Out = self.Out .. i .. s end self.List:RemoveAt(1) self.Out = self.Out .. #self.List .. self.List[1]", "1a2b1b")]
    [InlineData("self.List = { 'x', 'y' } self.Out = self.List[2] .. #self.List", "y2")]
    [InlineData("local p = self.Scene.Progress p:Set('gold', 5) p:Set('name', 'Ann') self.Out = p:Get('gold', 0) .. p:Get('name', '') .. tostring(p:Get('dead', false))", "5Annfalse")]
    [InlineData("local ok, why = pcall(function() self.Object.Position.X = 5 end) self.Out = why:match('cannot be changed by itself') or why", "cannot be changed by itself")]
    [InlineData("local ok, why = pcall(function() self.Scene.Find('me') end) self.Out = why", "Piece.lua:4: call Find with a colon, as in thing:Find(...), and not with a dot")]
    [InlineData("local ok, why = pcall(function() self.Object:Get('Sprit') end) self.Out = why", "Piece.lua:4: there is nothing called 'Sprit'. Did you mean 'Sprite'?")]
    [InlineData("local ok, why = pcall(function() self.Scene:Spawn(5) end) self.Out = why:match('Spawn takes') or why", "Spawn takes")]
    [InlineData("self.Out = tostring(self.Object:Move(Vector3(1, 0, 0)):Has(Blocked.Below)) .. tostring(Key.Space == Key.Space)", "falsetrue")]
    [InlineData("self.Debug:Value('speed', 3) self.Debug:Value('at', Vector3.One) self.Debug:Line(Vector3.Zero, Vector3.One, nil, 2) self.Out = 'fine'", "fine")]
    [InlineData("self.Out = tostring(self.Input:IsDown(Key.E)) .. tostring(self.Input:IsDown(MouseButton.Left)) .. tostring(self.Input:Button('Jump').IsDown)", "falsefalsefalse")]
    [InlineData("local c = coroutine.wrap(function() self.Out = 'a' coroutine.yield() self.Out = self.Out .. #self.Scene:All(Label) end) c() c()", "a1")]
    [InlineData("self.Out = type(io) .. type(os.execute) .. type(dofile) .. type(os.time())", "nilnilnilnumber")]
    [InlineData("self.Out = tostring(self.nothing) .. tostring(Nothing)", "nilnil")]
    public void TheEngineAnswers(string body, string expected) => Assert.Equal(expected, Out(body));

    [Fact]
    public void ScriptsInBothLanguagesUseEachOther()
    {
        Load(("Door.lua", """
                local Door = Script { Locked = true }
                Door.Opened = 0
                function Door:Open(who, times)
                    self.Locked = false
                    self.by = who.Name
                    Door.Opened = Door.Opened + times
                    return self.by .. " " .. Door.Opened
                end
                return Door
                """),
            ("Keeper.cs", """
                public partial class Keeper : Behaviour
                {
                    public string Said = "";
                    public int Keys = 2;
                    public override void Start() { var door = Scene.Find("door")!.Get<Door>()!; Said = $"{door.Locked} {door.Call("Open", Object, 2)} {door.Locked}"; }
                    public int Take(int many) { Keys -= many; return Keys; }
                }
                public static class Rules { public static int Double(int n) => n * 2; }
                """),
            ("Helper.lua", "local Helper = {}\nfunction Helper.twice(n) return Rules.Double(n) end\nreturn Helper"),
            ("Thief.lua", """
                local Helper = require("Helper")
                local Thief = Script { Said = "" }
                function Thief:Update()
                    self.Said = self.Scene:All(Keeper)[1]:Take(1) .. " " .. Helper.twice(4) .. " " .. Door.Opened .. " " .. self.Scene:Find("door"):Get(Door).by
                end
                return Thief
                """));
        var scene = NewScene();
        scene.Add("door").Add(Make("Door"));
        var keeper = scene.Add("Ann").Add(Make("Keeper"));
        var thief = scene.Add("Bo").Add(Make("Thief"));
        Run(Play(scene), 0.01f);
        Assert.Empty(_errors);
        Assert.Equal("True Ann 2 False", keeper.GetType().GetField("Said")!.GetValue(keeper));
        Assert.Equal("1 8 2 Ann", thief.GetType().GetField("Said")!.GetValue(thief));
        Assert.False(DataTypes.TryFind("Helper", out _, out _)); // nothing to put on an object
    }

    [Fact]
    public void AMistakeInsideAnotherScriptSaysItsOwnPlace()
    {
        Load(("Inner.lua", "local Inner = Script {}\nfunction Inner:OnTold(message)\n  error(\"cracked\")\nend\nreturn Inner"),
            ("Outer.lua", "local Outer = Script { Ok = 0 }\nfunction Outer:Start()\n  local ok = pcall(function() self.Scene:Find('b'):Get(Inner):TellEveryone('x') end)\n  self.Ok = ok and 1 or 2\n  self.Scene:Find('b'):Get(Inner):TellEveryone('x')\nend\nreturn Outer"));
        var scene = NewScene();
        var outer = scene.Add("a").Add(Make("Outer"));
        scene.Add("b").Add(Make("Inner"));
        Run(Play(scene), 0.05f);
        Assert.Equal("Outer on 'a' stopped: cracked (Inner.lua:line 3)", Assert.Single(_errors));
        Assert.Equal(2f, outer.GetType().GetField("Ok")!.GetValue(outer));
    }

    // ---- saved games ----

    [Fact]
    public void ASavedGameHasWhatAScriptRemembers()
    {
        Load(("Mind.lua", """
            local Mind = Script { Told = "" }
            function Mind:Start()
                self.number, self.text, self.yes, self.far = 0.1, "a \"b\"", true, math.huge
                self.friend = self.Scene:Find("friend")
                self.label = self.friend:Get(Label)
                self.place, self.key = Vector3(0.1, 2, 3), Key.Space
                self.bag = { "sword", "lamp", count = 2, [Key.E] = "use" }
                self.same = self.bag
                self.bag.me = self.bag
                self.other = self
                self.act = function() end
            end
            function Mind:OnLoaded() self.loaded = true end
            function Mind:Tell()
                return table.concat({ tostring(self.number == 0.1), self.text, tostring(self.yes), tostring(self.far), self.friend.Name, self.label.Text, tostring(self.place == Vector3(0.1, 2, 3)),
                    tostring(self.key == Key.Space), self.bag[2], #self.bag, self.bag.count, self.bag[Key.E], tostring(self.same == self.bag.me), tostring(self.other == self), tostring(self.act), tostring(self.loaded) }, "|")
            end
            return Mind
            """));
        var scene = NewScene();
        scene.Add("friend").Add(new Label { Text = "hi" });
        var mind = (LuaBehaviour)scene.Add("me").Add(Make("Mind"));
        var play = Play(scene);
        Run(play, 0.1f);
        Assert.True(scene.SaveGame());
        Assert.Equal(LuaMemory.Write(mind), LuaMemory.Write(mind));
        Assert.Contains(("bag", "{ sword, lamp, count = 2, me = {...}, E = use }"), mind.Remembered);
        scene.LoadGame();
        Run(play, 0.1f);
        Assert.Empty(_errors);
        var back = (LuaBehaviour)play.Scene.Find("me")!.Behaviours.Single();
        Assert.NotSame(mind, back);
        Assert.Equal("true|a \"b\"|true|Infinity|friend|hi|true|true|lamp|2|2|use|true|true|nil|true", back.Call("Tell"));
    }

    [Theory]
    [InlineData(400, true)]
    [InlineData(3000, false)]
    public void TablesInsideTablesAreSavedAsFarAsTheyCanBeRead(int deep, bool saved)
    {
        Load(("Chain.lua", $$"""
            local Chain = Script {}
            function Chain:Start()
                local t = {}
                self.chain = t
                for i = 1, {{deep}} do t.next = {} t = t.next end
                t.last = "end"
            end
            function Chain:Tell()
                local t = self.chain
                while t.next do t = t.next end
                return t.last
            end
            return Chain
            """));
        var scene = NewScene();
        scene.Add("me").Add(Make("Chain"));
        var play = Play(scene);
        Run(play, 0.1f);
        Assert.Equal(saved, scene.SaveGame());
        if (!saved) return;
        scene.LoadGame();
        Run(play, 0.1f);
        Assert.Empty(_errors);
        Assert.Equal("end", ((LuaBehaviour)play.Scene.Find("me")!.Behaviours.Single()).Call("Tell"));
    }

    // ---- projects ----

    [Fact]
    public void TheSameScriptsHaveTheSameMarkEverywhere()
    {
        byte[] Built(string folder, string ending)
        {
            Directory.CreateDirectory(Path.Combine(_folder, folder));
            File.WriteAllText(Path.Combine(_folder, folder, "Turret.lua"), Turret.ReplaceLineEndings(ending));
            return ScriptCompiler.Compile([Path.Combine(_folder, folder)]).Assembly!;
        }
        string Mark(byte[] assembly)
        {
            var host = new ScriptHost();
            host.Load(assembly, null);
            try { return host.Assembly!.GetName().Name!; }
            finally { host.Unload(); }
        }
        Assert.Equal(Mark(Built("one", "\n")), Mark(Built("two", "\r\n")));
    }

    [Fact]
    public void OldScriptsAreLetGoWhenNewOnesAreLoaded()
    {
        var old = LoadAndForget();
        for (var i = 0; i < 20 && old.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.False(old.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference LoadAndForget()
    {
        Load(("Fine.lua", "local Fine = Script { Count = 0 }\nfunction Fine:Update() self.Count = self.Count + #self.Scene:All(Fine) + (self.Object:Get(Fine) == self and 1 or 0) end\nreturn Fine"));
        var scene = NewScene();
        scene.Add("a").Add(Make("Fine"));
        Run(Play(scene), 0.1f);
        Assert.Empty(_errors);
        var reference = new WeakReference(_loaded.Assembly);
        _loaded.Unload();
        return reference;
    }

    [Fact]
    public void ANewScriptCompiles()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Game", Template("Empty"));
        var path = project.CreateScript("Runner", lua: true);
        Assert.Equal([path], project.ScriptFiles);
        Assert.Throws<IOException>(() => project.CreateScript("Runner"));
        Assert.Throws<InvalidDataException>(() => project.CreateScript("end", lua: true));
        var build = project.Build();
        Assert.True(build.Succeeded, string.Join("\n", build.ScriptProblems));
        Assert.NotNull(build.Scripts);
    }

    private static string Template(string kind) => Path.Combine(EngineOptions.ShippedContentDirectory("Editor"), "Templates", kind);

    private EditorProject Starter(string kind)
    {
        var project = EditorProject.Create(Path.Combine(_folder, "starter"), "Starter", Template(kind));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Lua", kind)))
        {
            File.Delete(Path.Combine(project.Scripts, Path.GetFileNameWithoutExtension(file) + ".cs"));
            File.Copy(file, Path.Combine(project.Scripts, Path.GetFileName(file)));
        }
        Assert.DoesNotContain(project.ScriptFiles, f => f.EndsWith(".cs", StringComparison.Ordinal));
        return project;
    }

    [Fact]
    public void TheStarterGameCanBePlayedWithScriptsInLua()
    {
        var project = Starter("2D");
        var build = project.Build();
        Assert.True(build.Succeeded, string.Join("\n", build.ScriptProblems));
        _loaded.Load(build.Scripts, build.Tools);
        var host = new SceneHost(new DataStore(project.Built), new Input());
        host.Prefabs.Folder = project.Prefabs;
        var scene = SceneFile.Load(GameProject.ScenePath(project.Scenes, "main"), host, w => Assert.Fail(w));
        var play = new ScenePlayer(scene, name => SceneFile.Load(GameProject.ScenePath(project.Scenes, name), host), _errors.Add);
        Run(play, 0.5f);
        var player = scene.Objects.Single(o => o.Get<PlayerControl>() is not null);
        var all = scene.Objects.Count(o => o.Behaviours.Any(b => b.DataTypeName == "Coin"));
        Assert.True(all > 0);
        foreach (var coin in scene.Objects.Where(o => o.Behaviours.Any(b => b.DataTypeName == "Coin")).ToList())
        {
            player.WorldPosition = coin.WorldPosition;
            Run(play, 0.1f);
        }
        Assert.Contains(scene.Objects, o => o.Get<ScreenText>()?.Text == "Go to the end!");
        player.Position.Y = -5000;
        Run(play, 0.1f);
        Assert.True(player.Position.Y > -600);
        player.WorldPosition = scene.Objects.Single(o => o.Behaviours.Any(b => b.DataTypeName == "Goal")).WorldPosition;
        Run(play, 0.2f);
        Assert.NotSame(scene, play.Scene); // it began again
        Assert.Empty(_errors);
    }

    [Fact]
    public void AGameOnlineCanHaveItsScriptsInLua()
    {
        var project = Starter("Online");
        var build = project.Build();
        Assert.True(build.Succeeded, string.Join("\n", build.ScriptProblems));
        _loaded.Load(build.Scripts, build.Tools);
        var folder = project.Exporter.WriteTrial(build.Scripts, Directory.CreateDirectory(Path.Combine(_folder, "engine")).FullName, null, project.Info.OnlineScene);
        var info = GameProject.Load(Path.Combine(folder, GameProject.FileName));
        var game = new OnlineGame(folder, info, OnlineGame.MarkOf(_loaded.Assembly));
        var data = new DataStore(Path.Combine(folder, "Content"));
        var key = ConnectTokenAuthority.NewSecretKey();
        var zone = new SceneZone(game, data);
        using var server = game.NewServer(new NetServerOptions { Port = 0, BindAddress = "127.0.0.1", ProtocolId = game.ProtocolId, TokenKey = key }, zone);
        server.Start();
        using var authority = new ConnectTokenAuthority(key, game.ProtocolId);
        var clients = new List<(SceneClient Client, ScenePlayer Play)>();
        uint tick = 0;
        bool Until(Func<bool> done)
        {
            for (var i = 0; i < 600 && !done(); i++)
            {
                server.Tick(new Time(1f / 30, 0, 0, tick / 30.0, tick, ++tick));
                foreach (var (c, _) in clients)
                    for (var n = 0; n < 2; n++) { c.FixedUpdate(1 / 60f); c.Update(1 / 60f); }
                Thread.Sleep(2);
            }
            return done();
        }
        try
        {
            for (ulong n = 1; n <= 2; n++)
            {
                var host = game.HostWithoutWindow(data);
                var play = new ScenePlayer(new Scene(host) { Role = SceneRole.Player }, _ => throw new FileNotFoundException(), _errors.Add);
                clients.Add((new SceneClient(game, host, play, new NetClientOptions()), play));
                clients[^1].Client.Net.Connect("127.0.0.1", server.Net.Port, authority.Issue(n, TimeSpan.FromMinutes(1)));
            }
            Assert.True(Until(() => clients.All(c => c.Play.Scene.Me?.Object is not null && c.Play.Scene.Players.Count == 2)), string.Join("\n", _errors));
            // The server puts one of them on a coin: both see whose it is.
            var first = zone.Scene.Players[0].Object!;
            first.WorldPosition = zone.Scene.Objects.First(o => o.Behaviours.Any(b => b.DataTypeName == "Coin")).WorldPosition;
            string Board(Scene scene) => scene.Objects.Select(o => (o, o.Behaviours.Any(b => b.DataTypeName == "ScoreBoard"))).Where(o => o.Item2).Select(o => o.o.Get<ScreenText>()!.Text).Single();
            Assert.True(Until(() => clients.All(c => Board(c.Play.Scene).Split('\n')[0].EndsWith(": 1", StringComparison.Ordinal))), Board(clients[0].Play.Scene) + "\n" + string.Join("\n", _errors));
            // A chat goes to the server and to everybody.
            var chat = clients[1].Play.Scene.Objects.SelectMany(o => o.Behaviours).Single(b => b.DataTypeName == "Chat");
            chat.OnEnter("  hello there ");
            Assert.True(Until(() => clients.All(c => c.Play.Scene.Objects.Any(o => o.Get<ScreenText>()?.Text.EndsWith(": hello there", StringComparison.Ordinal) == true))), string.Join("\n", _errors));
            Assert.Empty(_errors);
        }
        finally { foreach (var (c, _) in clients) c.Dispose(); }
    }
}
