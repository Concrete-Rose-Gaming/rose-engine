using System.Text;
using System.Text.Json;

namespace Rose.Scenes;

/// <summary>
/// <c>project.rose</c>: what a game is called and where it starts. The folder around it holds <c>Content</c> (art, models
/// and data), <c>Scenes</c> and <c>Scripts</c>.
/// </summary>
public sealed class GameProject
{
    public const string FileName = "project.rose";

    public string Name { get; set; } = "My Game";
    public string StartScene { get; set; } = "main";
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;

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
                    case "startScene": p.StartScene = e.Value.GetString() ?? p.StartScene; break;
                    case "width": p.Width = Math.Clamp(e.Value.GetInt32(), 160, 7680); break;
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

    public void Save(string path)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("name", Name);
            w.WriteString("startScene", StartScene);
            w.WriteNumber("width", Width);
            w.WriteNumber("height", Height);
            w.WriteEndObject();
        }
        File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()) + "\n");
    }

    /// <summary>A scene name is a file name in the Scenes folder: never a path that leads out of it.</summary>
    public static string ScenePath(string scenesFolder, string scene) => PathIn(scenesFolder, scene, SceneFile.Extension, "scene");

    internal static string PathIn(string folder, string name, string extension, string kind)
    {
        if (name.Length == 0 || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.Contains("..", StringComparison.Ordinal))
            throw new InvalidDataException($"'{name}' is not a {kind} name");
        var path = Path.Combine(folder, name + extension);
        return File.Exists(path) ? path : throw new FileNotFoundException($"there is no {kind} called '{name}'", path);
    }
}
