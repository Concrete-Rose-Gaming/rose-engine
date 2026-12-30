using System.Text;
using Rose.Forge;
using Rose.Formats;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>What a build of a project produced. Content that failed leaves the last good build in place.</summary>
internal sealed record ProjectBuild(IReadOnlyList<string> ContentErrors, byte[]? Scripts, IReadOnlyList<ScriptProblem> ScriptProblems)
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

    public static EditorProject Open(string folder)
    {
        var root = Path.GetFullPath(folder);
        // Picking project.rose itself means the folder it is in.
        if (File.Exists(root) && Path.GetFileName(root) == GameProject.FileName) root = Path.GetDirectoryName(root)!;
        var file = Path.Combine(root, GameProject.FileName);
        if (!File.Exists(file)) throw new FileNotFoundException($"{root} is not a Rose project: it has no {GameProject.FileName}");
        var project = new EditorProject(root, GameProject.Load(file));
        foreach (var dir in new[] { project.Content, project.Scenes, project.Prefabs, project.Scripts }) Directory.CreateDirectory(dir);
        return project;
    }

    public static EditorProject Create(string folder, string name, string templateFolder)
    {
        var root = Path.GetFullPath(folder);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
            throw new IOException($"{root} already has files in it. Choose a new folder.");
        CopyFolder(templateFolder, root);
        var project = Open(root);
        project.Info.Name = name;
        project.Info.Save(project.FilePath);
        File.WriteAllText(Path.Combine(root, ".gitignore"), ".rose/\nExport/\n");
        return project;
    }

    public IReadOnlyList<string> SceneNames => Names(Scenes, SceneFile.Extension);
    public IReadOnlyList<string> PrefabNames => Names(Prefabs, Rose.Scenes.Prefabs.Extension);

    private static IReadOnlyList<string> Names(string folder, string extension) => Directory.EnumerateFiles(folder, "*" + extension)
        .Select(p => Path.GetFileNameWithoutExtension(p)!).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<string> ScriptFiles => Directory.EnumerateFiles(Scripts, "*.cs", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Compile content and scripts. Safe to run off the main thread: it only touches files.</summary>
    public ProjectBuild Build()
    {
        lock (_buildGate) return BuildNow();
    }

    // An export builds too, on its own thread, and both write to the same folder.
    private readonly Lock _buildGate = new();

    private ProjectBuild BuildNow()
    {
        var log = new StringWriter();
        IReadOnlyList<string> errors;
        try
        {
            var builder = new ContentBuilder([new TextureImporter(), new ShaderImporter(), new GltfImporter(), new LdtkImporter(), new SoundImporter(), new FontImporter()]);
            errors = builder.Build(new BuildOptions { Roots = [new ContentRoot("Game", Content)], OutputDirectory = Built }, log).Errors;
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
        byte[]? scripts;
        IReadOnlyList<ScriptProblem> problems;
        try { (scripts, problems) = ScriptCompiler.Compile(Scripts); }
        catch (IOException ex) { (scripts, problems) = (null, [new ScriptProblem("", 0, ex.Message)]); }
        return new ProjectBuild(errors, scripts, problems);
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

    public string CreateScript(string name)
    {
        if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name)) throw new InvalidDataException($"'{name}' cannot be a script name: use letters and digits, starting with a letter");
        var path = Path.Combine(Scripts, name + ".cs");
        if (File.Exists(path)) throw new IOException($"there is already a script called {name}");
        File.WriteAllText(path, NewScript.Replace("NAME", name, StringComparison.Ordinal));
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

    public IReadOnlyList<string> ShaderFiles => Directory.EnumerateFiles(Content, "*" + ShaderExtension, SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList();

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

    /// <summary>
    /// Make a folder that is the finished game: the player program under the game's name, and everything it needs.
    /// It runs on the kind of system this editor runs on. Returns the program's path.
    /// </summary>
    public string Export(string outputFolder, string playerFolder, string engineContent)
    {
        var player = Directory.Exists(playerFolder) ? Directory.EnumerateFiles(playerFolder).FirstOrDefault(f => Path.GetFileName(f) is "RosePlayer" or "RosePlayer.exe") : null;
        if (player is null) throw new FileNotFoundException($"The player program is missing from {playerFolder}. Unzip the whole Rose Engine download again.");
        var build = Build();
        if (!build.Succeeded) throw new InvalidDataException("Fix these first: " + string.Join("; ", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
        GameProject.ScenePath(Scenes, Info.StartScene); // throws when it is not there

        var name = SafeName(Info.Name);
        var target = Path.Combine(Path.GetFullPath(outputFolder), name);
        var game = Path.Combine(target, "Game");
        // Replace an earlier export, but never a folder that is something else.
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() && !File.Exists(Path.Combine(game, GameProject.FileName)))
            throw new IOException($"{target} has other files in it. Choose another folder.");
        if (Directory.Exists(game)) Directory.Delete(game, recursive: true);
        Directory.CreateDirectory(game);
        foreach (var file in Directory.EnumerateFiles(playerFolder))
            File.Copy(file, Path.Combine(target, file == player ? name + Path.GetExtension(player) : Path.GetFileName(file)), overwrite: true);
        Info.Save(Path.Combine(game, GameProject.FileName));
        CopyFolder(Scenes, Path.Combine(game, "Scenes"), f => f.EndsWith(SceneFile.Extension, StringComparison.OrdinalIgnoreCase));
        CopyFolder(Prefabs, Path.Combine(game, "Prefabs"), f => f.EndsWith(Rose.Scenes.Prefabs.Extension, StringComparison.OrdinalIgnoreCase));
        CopyFolder(Built, Path.Combine(game, "Content"), IsContent);
        CopyFolder(engineContent, Path.Combine(game, "Engine"), IsContent, recurse: false);
        if (build.Scripts is not null) File.WriteAllBytes(Path.Combine(game, "Scripts.dll"), build.Scripts);
        return Path.Combine(target, name + Path.GetExtension(player));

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
            if (only?.Invoke(file) ?? true) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        if (!recurse) return;
        foreach (var dir in Directory.EnumerateDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)), only);
    }
}
