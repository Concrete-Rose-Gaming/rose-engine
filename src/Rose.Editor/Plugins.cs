using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Rose.Editor;

/// <summary>
/// Something made to be used in several projects: a folder in the project's Plugins folder, with <c>plugin.rose</c> in it and any of
/// Scripts, Tools, Content and Prefabs, which count as if they were the project's own.
/// </summary>
internal sealed record Plugin(string Folder, string Name, string Version, string Author, string About, string Engine)
{
    public const string FileName = "plugin.rose";

    /// <summary>What its content begins with, such as <c>Trees/oak</c>, and what its folder is called.</summary>
    public string Key => Path.GetFileName(Folder);
    public string Scripts => Path.Combine(Folder, "Scripts");
    public string Tools => Path.Combine(Folder, "Tools");
    public string Content => Path.Combine(Folder, "Content");
    public string Prefabs => Path.Combine(Folder, "Prefabs");
    public string Text => Version.Length > 0 ? $"{Name} {Version}" : Name;

    /// <summary>It has scripts or tools, which are programs, and run with everything that its user may do.</summary>
    public bool HasPrograms => new[] { Scripts, Tools }.Any(f => Directory.Exists(f) && Directory.EnumerateFiles(f, "*.cs", SearchOption.AllDirectories).Any());

    public static Plugin Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) throw new FileNotFoundException($"{folder} is not a plugin: it has no {FileName}");
        try
        {
            using var doc = JsonDocument.Parse(Data.DataJson.SkipBom(File.ReadAllBytes(path)), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            string Get(string key) => doc.RootElement.TryGetProperty(key, out var v) ? v.GetString() ?? "" : "";
            var name = Get("name");
            return new Plugin(folder, name.Length > 0 ? name : Path.GetFileName(folder), Get("version"), Get("author"), Get("about"), Get("engine"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw new InvalidDataException($"{path} cannot be read: {ex.Message}"); }
    }

    public void Save()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            foreach (var (key, value) in new[] { ("name", Name), ("version", Version), ("author", Author), ("about", About), ("engine", Engine) }) w.WriteString(key, value);
            w.WriteEndObject();
        }
        File.WriteAllText(Path.Combine(Folder, FileName), Encoding.UTF8.GetString(ms.ToArray()) + "\n");
    }
}

internal sealed partial class EditorProject
{
    public string PluginsFolder => Path.Combine(Root, "Plugins");
    /// <summary>Scripts for the editor itself. They are not in the finished game.</summary>
    public string Tools => Path.Combine(Root, "Tools");

    /// <summary>The plugins that are in the project, by name. Read again with every build.</summary>
    public IReadOnlyList<Plugin> Plugins { get; private set; } = [];

    private void ReadPlugins()
    {
        var all = new List<Plugin>();
        if (Directory.Exists(PluginsFolder))
        {
            foreach (var folder in Directory.EnumerateDirectories(PluginsFolder).Order(StringComparer.Ordinal))
            {
                try { all.Add(Plugin.Read(folder)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Log.Warn(ex.Message); }
            }
        }
        Plugins = all;
    }

    /// <summary>The project's own folder of a kind, and those of its plugins that have one.</summary>
    private IEnumerable<string> With(string own, Func<Plugin, string> theirs) => Plugins.Select(theirs).Prepend(own).Where(Directory.Exists);

    /// <summary>Look at a plugin before it is added: a folder, or a zip file with one in it.</summary>
    /// <returns>Where it is now, which for a zip file is a folder of the project's cache.</returns>
    public Plugin LookAtPlugin(string path)
    {
        var folder = path;
        if (File.Exists(path) && Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            folder = Path.Combine(Root, ".rose", "Unpacked", SafeName(Path.GetFileNameWithoutExtension(path)));
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            ZipFile.ExtractToDirectory(path, folder); // refuses names that lead out of the folder
        }
        else if (File.Exists(path) && Path.GetFileName(path) == Plugin.FileName) folder = Path.GetDirectoryName(path)!;
        // Zipped from outside, it is a folder in a folder.
        if (!File.Exists(Path.Combine(folder, Plugin.FileName)) && Directory.Exists(folder) && Directory.EnumerateDirectories(folder).Where(d => File.Exists(Path.Combine(d, Plugin.FileName))).ToList() is [var only]) folder = only;
        var plugin = Plugin.Read(Path.GetFullPath(folder));
        if (EngineVersion.Compare(plugin.Engine, EngineVersion.Number) > 0)
            throw new InvalidDataException($"{plugin.Text} is made for Rose Engine {plugin.Engine}, and this is {EngineVersion.Number}");
        return plugin;
    }

    /// <summary>Copy a plugin into the project. One of that name that is there already goes to Backups.</summary>
    public void AddPlugin(Plugin plugin)
    {
        var target = Path.Combine(PluginsFolder, PluginKey(plugin.Name));
        if (Path.GetFullPath(target) == Path.GetFullPath(plugin.Folder)) return;
        var part = target + ".part";
        if (Directory.Exists(part)) Directory.Delete(part, recursive: true);
        foreach (var folder in new[] { "Scripts", "Tools", "Content", "Prefabs" })
            if (Directory.Exists(Path.Combine(plugin.Folder, folder))) CopyFolder(Path.Combine(plugin.Folder, folder), Path.Combine(part, folder));
        Directory.CreateDirectory(part);
        // What it says about itself, its licence and its guide.
        foreach (var file in Directory.EnumerateFiles(plugin.Folder)) File.Copy(file, Path.Combine(part, Path.GetFileName(file)));
        if (Directory.Exists(target)) RemovePlugin(Directory.Exists(target) && File.Exists(Path.Combine(target, Plugin.FileName)) ? Plugin.Read(target) : new Plugin(target, plugin.Name, "", "", "", ""));
        Directory.Move(part, target);
        ReadPlugins();
    }

    /// <summary>Take a plugin out. It goes to Backups, for the changes that somebody may have made in it.</summary>
    /// <returns>Where it is now.</returns>
    public string RemovePlugin(Plugin plugin)
    {
        var wanted = Path.Combine(Directory.CreateDirectory(Backups).FullName, "Plugin " + SafeName(plugin.Text));
        var to = wanted;
        for (var n = 2; Directory.Exists(to); n++) to = $"{wanted} ({n})";
        Directory.Move(plugin.Folder, to);
        ReadPlugins();
        return to;
    }

    public Plugin CreatePlugin(string name)
    {
        var folder = Path.Combine(PluginsFolder, PluginKey(name));
        if (Directory.Exists(folder)) throw new IOException($"there is already a plugin called {name}");
        foreach (var part in new[] { "Scripts", "Tools", "Content", "Prefabs" }) Directory.CreateDirectory(Path.Combine(folder, part));
        new Plugin(folder, name, "1.0", "", "", EngineVersion.Number).Save();
        ReadPlugins();
        return Plugins.First(p => p.Folder == folder);
    }

    /// <summary>The project's own content is called <c>Game/...</c>, so that a plugin's can't be.</summary>
    private static string PluginKey(string name) =>
        SafeName(name) is var key && key == name && key is not ("Game" or "Engine" or "Editor") ? key : throw new InvalidDataException($"'{name}' cannot be the name of a plugin");

    public const string NewTool = """
        // A tool of your own for the editor: it is in the Tools menu now.
        // Public fields are asked for in its window.
        public partial class NAME : EditorTool
        {
            public override string About => "Puts copies of what is selected in a row.";

            public int Copies = 5;
            public Vector3 Apart = new(100, 0, 0);

            // The button in the window. All of it is one step for undo.
            public override void Run()
            {
                foreach (var o in Editor.Selected)
                    for (var i = 1; i <= Copies; i++)
                        Editor.Scene.Spawn(o, o.Position + Apart * i);
            }

            // Over the scene, while the window is open.
            public override void Draw(ISceneView view)
            {
                foreach (var o in Editor.Selected)
                    view.Line(o.WorldPosition, o.WorldPosition + Apart * Copies, new Vector4(1, 0.8f, 0.3f, 1));
            }
        }

        """;

    public string CreateTool(string name)
    {
        CheckScriptName(name, "tool");
        var path = Path.Combine(Directory.CreateDirectory(Tools).FullName, name + ".cs");
        if (File.Exists(path)) throw new IOException($"there is already a tool called {name}");
        File.WriteAllText(path, NewTool.Replace("NAME", name, StringComparison.Ordinal));
        return path;
    }

    private static void CheckScriptName(string name, string kind)
    {
        if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name)) throw new InvalidDataException($"'{name}' cannot be a {kind} name: use letters and digits, starting with a letter");
    }
}
