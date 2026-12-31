using System.Text;
using System.Text.Json;

namespace Rose.Scenes;

/// <summary>
/// <c>project.rose</c>: what a game is called and where it starts. The folder around it holds <c>Content</c> (art, models
/// and data), <c>Scenes</c> and <c>Scripts</c>.
/// </summary>
public sealed class GameProject
{
    /// <summary>What the file of a project is called.</summary>
    public const string FileName = "project.rose";

    /// <summary>What the game is called: in its window and as a program.</summary>
    public string Name { get; set; } = "My Game";
    /// <summary>The version of the engine that the project was last opened with. Empty in one from before 0.4.</summary>
    public string Engine { get; set; } = "";
    /// <summary>The scene that the game begins with.</summary>
    public string StartScene { get; set; } = "main";
    /// <summary>The width of the game's window at the start.</summary>
    public int Width { get; set; } = 1280;
    /// <summary>The height of the game's window at the start.</summary>
    public int Height { get; set; } = 720;
    /// <summary>Where players can send the report of a crash, which the game shows them. Empty for nowhere.</summary>
    public string Support { get; set; } = "";
    /// <summary>For a game online: the server's address, as <c>host:port#code</c>. Empty for a game that has none.</summary>
    public string Server { get; set; } = "";
    /// <summary>For a game online: the scene that its server begins in. Empty for the same as the game's.</summary>
    public string OnlineScene { get; set; } = "";
    /// <summary>For a game online: how many play together in one room, a game of its own. 0 for a game where everybody is in the same world.</summary>
    public int RoomSize { get; set; }
    /// <summary>For a game online: how far from their character players get to know of things. 0 for everywhere.</summary>
    public float Sight { get; set; }
    /// <summary>What the player can do, and with which keys. Those every game has come first.</summary>
    public List<Control> Controls { get; } = Control.BuiltIn.ToList();

    /// <summary>Read a project file. Throws an InvalidDataException when it cannot be understood.</summary>
    /// <param name="path">The project.rose file.</param>
    public static GameProject Load(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(Data.DataJson.SkipBom(File.ReadAllBytes(path)), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var p = new GameProject();
            foreach (var e in doc.RootElement.EnumerateObject())
            {
                switch (e.Name)
                {
                    case "name": p.Name = e.Value.GetString() ?? p.Name; break;
                    case "engine": p.Engine = e.Value.GetString() ?? ""; break;
                    case "startScene": p.StartScene = e.Value.GetString() ?? p.StartScene; break;
                    case "support": p.Support = e.Value.GetString() ?? ""; break;
                    case "server": p.Server = e.Value.GetString() ?? ""; break;
                    case "onlineScene": p.OnlineScene = e.Value.GetString() ?? ""; break;
                    case "roomSize": p.RoomSize = Math.Clamp(e.Value.GetInt32(), 0, 100); break;
                    case "sight": p.Sight = Math.Clamp(e.Value.GetSingle(), 0, 1e6f); break;
                    case "width": p.Width = Math.Clamp(e.Value.GetInt32(), 160, 7680); break;
                    case "controls":
                        foreach (var c in ReadControls(e.Value))
                        {
                            var at = p.Controls.FindIndex(o => o.Name == c.Name);
                            if (at >= 0) p.Controls[at] = c;
                            else p.Controls.Add(c);
                        }
                        break;
                    case "height": p.Height = Math.Clamp(e.Value.GetInt32(), 90, 4320); break;
                }
            }
            return p;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"{path} is not a Rose project file: {ex.Message}");
        }
    }

    /// <summary>Write the project file, over one that is there.</summary>
    /// <param name="path">The project.rose file.</param>
    public void Save(string path)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("name", Name);
            if (Engine.Length > 0) w.WriteString("engine", Engine);
            w.WriteString("startScene", StartScene);
            if (Support.Length > 0) w.WriteString("support", Support);
            if (Server.Length > 0) w.WriteString("server", Server);
            if (OnlineScene.Length > 0) w.WriteString("onlineScene", OnlineScene);
            if (RoomSize > 0) w.WriteNumber("roomSize", RoomSize);
            if (Sight > 0) w.WriteNumber("sight", Sight);
            w.WriteNumber("width", Width);
            w.WriteNumber("height", Height);
            if (Controls.Where(IsOwn).ToList() is { Count: > 0 } own) WriteControls(w, own);
            w.WriteEndObject();
        }
        AtomicFile.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()) + "\n");
    }

    /// <summary>Not just as every game has it.</summary>
    private static bool IsOwn(Control c) => Control.BuiltIn.FirstOrDefault(b => b.Name == c.Name) is not { } built || !built.Keys.SequenceEqual(c.Keys);

    /// <summary>As <c>"Shoot": ["Mouse Left", "Pad RightTrigger"]</c>.</summary>
    internal static void WriteControls(Utf8JsonWriter w, IEnumerable<Control> controls)
    {
        w.WriteStartObject("controls");
        foreach (var c in controls)
        {
            w.WriteStartArray(c.Name);
            foreach (var key in c.Keys) w.WriteStringValue(key.ToString());
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    internal static IEnumerable<Control> ReadControls(JsonElement controls)
    {
        foreach (var c in controls.EnumerateObject())
        {
            var keys = new List<InputBinding>();
            foreach (var key in c.Value.EnumerateArray())
            {
                if (InputBinding.TryParse(key.GetString() ?? "", out var binding)) keys.Add(binding);
                else Log.Warn($"'{key}' is not a key, for '{c.Name}'");
            }
            yield return new Control(c.Name, keys);
        }
    }

    /// <summary>A scene name is a file name in the Scenes folder: never a path that leads out of it.</summary>
    /// <param name="scenesFolder">The Scenes folder of the project.</param>
    /// <param name="scene">The name of the scene.</param>
    public static string ScenePath(string scenesFolder, string scene) => PathIn(scenesFolder, scene, SceneFile.Extension, "scene");

    internal static string PathIn(string folder, string name, string extension, string kind)
    {
        if (name.Length == 0 || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.Contains("..", StringComparison.Ordinal))
            throw new InvalidDataException($"'{name}' is not a {kind} name");
        var path = Path.Combine(folder, name + extension);
        return File.Exists(path) ? path : throw new FileNotFoundException($"there is no {kind} called '{name}'", path);
    }
}
