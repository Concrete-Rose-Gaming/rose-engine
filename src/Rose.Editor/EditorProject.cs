using System.Text;
using Rose.Forge;
using Rose.Formats;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>What a build of a project produced. Content that failed leaves the last good build in place.</summary>
/// <param name="Tools">The project's tools for the editor. A game doesn't need them, so it can be played and exported when they have problems.</param>
internal sealed record ProjectBuild(IReadOnlyList<string> ContentErrors, byte[]? Scripts, IReadOnlyList<ScriptProblem> ScriptProblems, byte[]? Tools, IReadOnlyList<ScriptProblem> ToolProblems)
{
    public bool Succeeded => ContentErrors.Count == 0 && ScriptProblems.Count == 0;
}

/// <summary>A project folder: where things are, making a new one, building it, and exporting the finished game.</summary>
internal sealed partial class EditorProject
{
    private EditorProject(string root, GameProject info) => (Root, Info) = (root, info);

    public string Root { get; }
    public GameProject Info { get; }
    public string FilePath => Path.Combine(Root, GameProject.FileName);
    public string Content => Path.Combine(Root, "Content");
    public string Scenes => Path.Combine(Root, "Scenes");
    public string Prefabs => Path.Combine(Root, "Prefabs");
    public string Scripts => Path.Combine(Root, "Scripts");
    /// <summary>Compiled content. Made from the rest, so it is not something to keep in version control.</summary>
    public string Built => Path.Combine(Root, ".rose", "Built");
    /// <summary>Games saved while playing in the editor. An exported game keeps the player's own somewhere else.</summary>
    public string Saves => Path.Combine(Root, ".rose", "Saves");

    /// <summary>Scenes and prefabs with changes that were not saved, for when the editor ends without asking.</summary>
    public string Unsaved => Path.Combine(Root, ".rose", "Unsaved");

    /// <summary>What a server and other players read while the game is tried out.</summary>
    public string TrialFolder => Path.Combine(Root, ".rose", "Trial");

    public static EditorProject Open(string folder)
    {
        var root = Path.GetFullPath(folder);
        // Picking project.rose itself means the folder it is in.
        if (File.Exists(root) && Path.GetFileName(root) == GameProject.FileName) root = Path.GetDirectoryName(root)!;
        var file = Path.Combine(root, GameProject.FileName);
        if (!File.Exists(file)) throw new FileNotFoundException($"{root} is not a Rose project: it has no {GameProject.FileName}");
        var project = new EditorProject(root, GameProject.Load(file));
        foreach (var dir in new[] { project.Content, project.Scenes, project.Prefabs, project.Scripts }) Directory.CreateDirectory(dir);
        project.MoveToThisVersion();
        project.ReadPlugins();
        return project;
    }

    /// <summary>Where copies go of how the project was before another version of the engine opened it.</summary>
    public string Backups => Path.Combine(Root, "Backups");
    /// <summary>What happened to the project when it was opened, if it came from an older version.</summary>
    public string? Note { get; private set; }

    /// <summary>
    /// Older projects are read as they are, and written in this version's way when they are saved. So nothing is changed here, but a
    /// copy is kept for the way back. A newer one is left alone: saving it here would drop what this version doesn't know.
    /// </summary>
    private void MoveToThisVersion()
    {
        var (theirs, ours) = (Info.Engine, EngineVersion.Number);
        if (theirs == ours) return;
        var order = EngineVersion.Compare(theirs, ours);
        if (order > 0)
            throw new InvalidDataException($"{Info.Name} was last opened with Rose Engine {theirs}, and this is {ours}. Open it with the newer one, because this one would lose what it doesn't know.");
        if (order < 0 && Directory.EnumerateFiles(Scenes).Any())
        {
            var before = theirs.Length > 0 ? theirs : "an older version";
            var copy = Path.Combine(Backups, $"From {before}");
            // One that is there already is from the same version, and closer to how it was.
            if (!Directory.Exists(copy))
            {
                var part = copy + ".part"; // so that half a copy is never taken for one
                if (Directory.Exists(part)) Directory.Delete(part, recursive: true);
                foreach (var folder in new[] { Scenes, Prefabs, Scripts, Tools, PluginsFolder }.Where(Directory.Exists)) CopyFolder(folder, Path.Combine(part, Path.GetFileName(folder)));
                File.Copy(FilePath, Path.Combine(part, GameProject.FileName));
                Directory.Move(part, copy);
            }
            Note = $"This project comes from {(theirs.Length > 0 ? "Rose Engine " + theirs : before)}, and is now one of {ours}. A copy of its scenes, prefabs and scripts as they were is in {Path.GetRelativePath(Root, copy)}.";
        }
        Info.Engine = ours;
        Info.Save(FilePath);
    }

    public static EditorProject Create(string folder, string name, string templateFolder)
    {
        var root = Path.GetFullPath(folder);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
            throw new IOException($"{root} already has files in it. Choose a new folder.");
        CopyFolder(templateFolder, root);
        var project = new EditorProject(root, GameProject.Load(Path.Combine(root, GameProject.FileName)));
        project.Info.Engine = EngineVersion.Number;
        project.Info.Save(project.FilePath);
        project = Open(root);
        project.Info.Name = name;
        project.Info.Save(project.FilePath);
        File.WriteAllText(Path.Combine(root, ".gitignore"), ".rose/\nExport/\n");
        return project;
    }

    public IReadOnlyList<string> SceneNames => Names(Scenes, SceneFile.Extension);
    public IReadOnlyList<string> PrefabNames => With(Prefabs, p => p.Prefabs).SelectMany(f => Names(f, Rose.Scenes.Prefabs.Extension)).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    /// <summary>Where prefabs are: the project's own come before those of plugins with the same name.</summary>
    public IReadOnlyList<string> PrefabFolders => With(Prefabs, p => p.Prefabs).ToList();
    /// <summary>The file of a prefab, or where a new one of that name goes.</summary>
    public string PrefabFile(string name) => PrefabFolders.Select(f => Path.Combine(f, name + Rose.Scenes.Prefabs.Extension)).FirstOrDefault(File.Exists) ?? Path.Combine(Prefabs, name + Rose.Scenes.Prefabs.Extension);

    private static IReadOnlyList<string> Names(string folder, string extension) => Directory.EnumerateFiles(folder, "*" + extension)
        .Select(p => Path.GetFileNameWithoutExtension(p)!).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<string> ScriptFiles => Sources(With(Scripts, p => p.Scripts));
    public IReadOnlyList<string> ToolFiles => Sources(With(Tools, p => p.Tools));

    internal static List<string> Sources(IEnumerable<string> folders) =>
        folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories).Where(p => Path.GetExtension(p) is ".cs" or LuaScripts.Extension).Order(StringComparer.OrdinalIgnoreCase)).ToList();

    /// <summary>Compile content and scripts. Safe to run off the main thread: it only touches files.</summary>
    public ProjectBuild Build()
    {
        lock (_buildGate) return BuildNow();
    }

    // An export builds too, on its own thread, and both write to the same folder.
    private readonly Lock _buildGate = new();

    private ProjectBuild BuildNow()
    {
        ReadPlugins();
        WriteCodeProjects();
        var log = new StringWriter();
        IReadOnlyList<string> errors;
        try
        {
            var builder = new ContentBuilder([new TextureImporter(), new ShaderImporter(), new GltfImporter(), new LdtkImporter(), new SoundImporter(), new FontImporter()]);
            errors = builder.Build(new BuildOptions { Roots = [new ContentRoot("Game", Content), .. Plugins.Where(p => Directory.Exists(p.Content)).Select(p => new ContentRoot(p.Key, p.Content))], OutputDirectory = Built }, log).Errors;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors = [ex.Message]; }
        errors = errors.Select(e => e.Replace(Content + Path.DirectorySeparatorChar, "", StringComparison.Ordinal)).ToList();
        // A first build that failed leaves no manifest; the project still has to open so it can be put right.
        var manifest = Path.Combine(Built, Manifest.FileName);
        if (!File.Exists(manifest))
        {
            Directory.CreateDirectory(Built);
            using var stream = File.Create(manifest);
            new Manifest().Write(stream);
        }
        byte[]? scripts, tools = null;
        IReadOnlyList<ScriptProblem> problems, toolProblems = [];
        try
        {
            (scripts, problems) = ScriptCompiler.Compile(With(Scripts, p => p.Scripts));
            // Tools use the scripts, so they have to wait until those are right.
            if (problems.Count == 0) (tools, toolProblems) = ScriptCompiler.Compile(With(Tools, p => p.Tools), forEditor: true, scripts);
        }
        catch (IOException ex) { (scripts, problems) = (null, [new ScriptProblem("", 0, ex.Message)]); }
        return new ProjectBuild(errors, scripts, problems, tools, toolProblems);
    }

    public const string NewScript = """
        // A component of your own. Add it to an object in the Inspector with "Add component".
        // Public fields show there too, and are saved with the scene.
        public partial class NAME : Behaviour
        {
            public float Speed = 100;

            // Once, when the game starts.
            public override void Start()
            {
            }

            // Every frame. Input.IsDown(Key.E) tells whether a key is held.
            public override void Update(float seconds)
            {
            }

            // When this object's Box Collider touches another one.
            public override void OnTouch(SceneObject other)
            {
            }
        }

        """;

    public const string NewLuaScript = """
        -- A component of your own. Add it to an object in the Inspector with "Add component".
        -- What is in the table shows there too, and is saved with the scene.
        local NAME = Script {
            Speed = 100,
        }

        -- Once, when the game starts.
        function NAME:Start()
        end

        -- Every frame. self.Input:IsDown(Key.E) tells whether a key is held.
        function NAME:Update(seconds)
        end

        -- When this object's Box Collider touches another one.
        function NAME:OnTouch(other)
        end

        return NAME

        """;

    // Words that Lua keeps for itself, which C# would take as a name.
    private static readonly HashSet<string> LuaWords = ["and", "elseif", "end", "function", "local", "nil", "not", "or", "repeat", "then", "until", "self"];

    public string CreateScript(string name, bool lua = false)
    {
        CheckScriptName(name, "script");
        if (lua && LuaWords.Contains(name)) throw new InvalidDataException($"'{name}' means something in Lua already");
        // One class has one name, whichever language it is in.
        if (ScriptFiles.Any(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(f) == Scripts)) throw new IOException($"there is already a script called {name}");
        var path = Path.Combine(Scripts, name + (lua ? LuaScripts.Extension : ".cs"));
        File.WriteAllText(path, (lua ? NewLuaScript : NewScript).Replace("NAME", name, StringComparison.Ordinal));
        return path;
    }

    /// <summary>Make a new material in Content/Materials. Returns the name it has once it is built.</summary>
    public string CreateMaterial(string name)
    {
        if (SafeName(name) != name || name.Contains('.')) throw new InvalidDataException($"'{name}' cannot be the name of a material: leave out dots and signs such as / and ?");
        var folder = Directory.CreateDirectory(Path.Combine(Content, "Materials")).FullName;
        var path = Path.Combine(folder, name + DataAssets.Extension);
        if (File.Exists(path)) throw new IOException($"there is already a material called {name}");
        File.WriteAllText(path, Rose.Data.DataJson.Write(new Material()));
        return "Game/Materials/" + name;
    }

    private const string NewShader = """
        // Makes a new picture of what the camera sees. This runs once for each pixel.
        Texture2D<float4> Picture : register(t0, space2);
        SamplerState PictureSampler : register(s0, space2);

        cbuffer Step : register(b0, space3)
        {
            float2 Size;     // of the picture, in pixels
            float Seconds;   // since the scene started
            float Amount;    // the fields of the Picture Shader
            float4 Color;
            float4 Numbers;
        };

        // uv is the place in the picture: (0, 0) is the top left, (1, 1) the bottom right.
        float4 main(float2 uv : TEXCOORD0) : SV_Target0
        {
            float4 color = Picture.SampleLevel(PictureSampler, uv, 0);
            float gray = dot(color.rgb, float3(0.3, 0.6, 0.1));
            color.rgb = lerp(color.rgb, gray * Color.rgb, Amount);
            return color; // color.a says how much it glows: leave it as it was
        }

        """;

    private const string ShaderExtension = ".frag.hlsl";

    public IReadOnlyList<string> ShaderFiles => With(Content, p => p.Content)
        .SelectMany(f => Directory.EnumerateFiles(f, "*" + ShaderExtension, SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase)).ToList();

    /// <summary>What to call a shader where people see it.</summary>
    public static string ShaderName(string path) => Path.GetFileName(path) is var f && f.EndsWith(ShaderExtension, StringComparison.OrdinalIgnoreCase) ? f[..^ShaderExtension.Length] : f;

    /// <summary>Make a new shader in Content/Shaders. Returns its file.</summary>
    public string CreateShader(string name)
    {
        if (SafeName(name) != name || name.Contains('.')) throw new InvalidDataException($"'{name}' cannot be the name of a shader: leave out dots and signs such as / and ?");
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(Content, "Shaders")).FullName, name + ShaderExtension);
        if (File.Exists(path)) throw new IOException($"there is already a shader called {name}");
        File.WriteAllText(path, NewShader);
        return path;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"([^\n]+\.hlsli?):(\d+):\d+: error: ([^\n]+)")]
    private static partial System.Text.RegularExpressions.Regex ShaderError();

    /// <summary>Which shaders do not compile, and where, from what a build said about Content.</summary>
    internal IReadOnlyList<ScriptProblem> ShaderProblems(IEnumerable<string> contentErrors) => contentErrors
        .Select(e => ShaderError().Match(e)).Where(m => m.Success)
        .Select(m => new ScriptProblem(Path.GetFullPath(m.Groups[1].Value.Trim(), Content), int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups[3].Value.Trim())).ToList();

    /// <summary>Copy files into Content (one dropped on the window, say), next to what is there: nothing is overwritten.</summary>
    public string Import(string file)
    {
        var target = Path.Combine(Content, Path.GetFileName(file));
        for (var n = 2; File.Exists(target); n++)
            target = Path.Combine(Content, $"{Path.GetFileNameWithoutExtension(file)} {n}{Path.GetExtension(file)}");
        File.Copy(file, target);
        return target;
    }

    internal static string PlayerProgram(string folder) =>
        (Directory.Exists(folder) ? Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f) is "RosePlayer" or "RosePlayer.exe") : null)
        ?? throw new FileNotFoundException($"The player program is missing from {folder}. Unzip the whole Rose Engine download again.");

    /// <summary>
    /// Make a folder that is the finished game: the player program under the game's name, and everything it needs.
    /// It runs on the kind of system this editor runs on. Returns the program's path.
    /// </summary>
    public string Export(string outputFolder, string playerFolder, string engineContent) => Export(outputFolder, playerFolder, engineContent, SafeName(Info.Name));

    /// <summary>Make a folder that is the game's server. Exported over an earlier one, it keeps the server's key, players and backups.</summary>
    /// <param name="playerFolder">Has the player program for the system that the server is to run on.</param>
    public string ExportServer(string outputFolder, string playerFolder)
    {
        var program = Export(outputFolder, playerFolder, null, SafeName(Info.Name) + " Server");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(program)!, "Read me.txt"), $"""
            This is the server of {Info.Name}. Start {Path.GetFileName(program)} and leave it running.{(Path.GetExtension(program).Length > 0 ? "" : """

            It has no window: open a terminal in this folder and type ./Server
            If it says "Permission denied", type chmod +x Server first.
            """)}

            The first time, it says its address, with a # and a code in it. Put that into Project > Settings of the game in Rose Editor, with
            the name or number of this computer on the internet in place of <this server>, and export the game again.
            Players come in through port 7777, on both TCP and UDP: open it in the firewall and the router.

            server.key and Players belong to you alone. Without them nobody can come back, so keep the copies in Backups somewhere else too.
            {Path.GetFileName(program)} help lists what else it can do.

            """.ReplaceLineEndings());
        return program;
    }

    private string Export(string outputFolder, string playerFolder, string? engineContent, string name)
    {
        var player = PlayerProgram(playerFolder);
        var build = Build();
        if (!build.Succeeded) throw new InvalidDataException("Fix these first: " + string.Join("; ", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
        GameProject.ScenePath(Scenes, Info.StartScene); // throws when it is not there

        var target = Path.Combine(Path.GetFullPath(outputFolder), name);
        var game = Path.Combine(target, "Game");
        // Replace an earlier export, but never a folder that is something else.
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() && !File.Exists(Path.Combine(game, GameProject.FileName)))
            throw new IOException($"{target} has other files in it. Choose another folder.");
        if (Directory.Exists(game)) Directory.Delete(game, recursive: true);
        var program = Path.Combine(target, (engineContent is null ? "Server" : name) + Path.GetExtension(player));
        // Without an ending, as on Linux, the program of a game called Game would have the name of the folder beside it.
        if (program.Equals(game, StringComparison.OrdinalIgnoreCase)) program = Path.Combine(target, "Play " + name);
        Directory.CreateDirectory(target);
        File.Copy(player, program, overwrite: true);
        if (engineContent is null) MakeConsoleProgram(program);
        else foreach (var file in Directory.EnumerateFiles(playerFolder).Where(f => f != player)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        WriteGame(game, build.Scripts, engineContent);
        return program;
    }

    /// <summary>
    /// The game as it is on the screen now, for the other programs that try it out: a server, and other players.
    /// Returns the folder. What did not change since the last time is still there, so it takes a moment only once.
    /// </summary>
    /// <param name="scene">The open scene, with changes that may not be saved yet.</param>
    /// <param name="serverScene">What the server begins in.</param>
    public string WriteTrial(byte[]? scripts, string engineContent, (string Name, string Text)? scene, string serverScene)
    {
        var game = Directory.CreateDirectory(TrialFolder).FullName;
        foreach (var part in new[] { "Scenes", "Prefabs" })
            if (Directory.Exists(Path.Combine(game, part))) Directory.Delete(Path.Combine(game, part), recursive: true);
        File.Delete(Path.Combine(game, "Scripts.dll"));
        WriteGame(game, scripts, engineContent);
        if (scene is { } open) File.WriteAllText(Path.Combine(game, "Scenes", open.Name + SceneFile.Extension), open.Text);
        var file = Path.Combine(game, GameProject.FileName);
        var info = GameProject.Load(file);
        info.OnlineScene = serverScene;
        info.Save(file);
        return game;
    }

    /// <summary>A program for Windows says in its header whether it has a console. The player's says no, and a server has something to say.</summary>
    internal static void MakeConsoleProgram(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        using var reader = new BinaryReader(file);
        if (file.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return; // MZ: not for Windows
        file.Position = 0x3C;
        var header = reader.ReadInt32();
        file.Position = header;
        if (reader.ReadUInt32() != 0x4550) throw new InvalidDataException($"{path} is damaged"); // PE
        file.Position = header + 24 + 68;
        file.WriteByte(3); // from 2, a program with windows
    }

    /// <param name="engineContent">Null for a server, which draws nothing.</param>
    private void WriteGame(string game, byte[]? scripts, string? engineContent)
    {
        Directory.CreateDirectory(game);
        Info.Save(Path.Combine(game, GameProject.FileName));
        CopyFolder(Scenes, Path.Combine(game, "Scenes"), f => f.EndsWith(SceneFile.Extension, StringComparison.OrdinalIgnoreCase));
        // A game has one folder of them. The project's own come last, over those of plugins with the same name.
        foreach (var folder in PrefabFolders.Reverse()) CopyFolder(folder, Path.Combine(game, "Prefabs"), f => f.EndsWith(Rose.Scenes.Prefabs.Extension, StringComparison.OrdinalIgnoreCase));
        CopyFolder(Built, Path.Combine(game, "Content"), IsContent);
        if (engineContent is not null) CopyFolder(engineContent, Path.Combine(game, "Engine"), IsContent, recurse: false);
        if (scripts is not null) File.WriteAllBytes(Path.Combine(game, "Scripts.dll"), scripts);

        static bool IsContent(string f) => Path.GetFileName(f) == Manifest.FileName || Path.GetExtension(f).StartsWith(".r", StringComparison.Ordinal);
    }

    /// <summary>A name that every system allows for a file.</summary>
    internal static string SafeName(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c);
        var safe = sb.ToString().Trim(' ', '.');
        return safe.Length == 0 ? "Game" : safe;
    }

    private static void CopyFolder(string from, string to, Func<string, bool>? only = null, bool recurse = true)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var copy = new FileInfo(Path.Combine(to, Path.GetFileName(file)));
            var original = new FileInfo(file);
            if (!(only?.Invoke(file) ?? true) || (copy.Exists && copy.Length == original.Length && copy.LastWriteTimeUtc == original.LastWriteTimeUtc)) continue;
            original.CopyTo(copy.FullName, overwrite: true);
        }
        if (!recurse) return;
        foreach (var dir in Directory.EnumerateDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)), only);
    }
}
