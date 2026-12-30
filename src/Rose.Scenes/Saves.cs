using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>A game that was saved.</summary>
/// <param name="Name">What <see cref="Scene.LoadGame"/> loads it by.</param>
/// <param name="Scene">The scene it goes on in.</param>
/// <param name="When">When it was saved, by the player's clock.</param>
public readonly record struct SavedGame(string Name, string Scene, DateTime When);

/// <summary>The folder with the player's saved games, one file each.</summary>
internal sealed class Saves
{
    public const string Extension = ".save";
    private string? _folder;
    private List<SavedGame>? _all;

    /// <summary>Null while there is nowhere to save, as in tests.</summary>
    public string? Folder
    {
        get => _folder;
        set => (_folder, _all) = (value, null);
    }

    /// <summary>Where all that an exported game keeps for this player belongs on this system.</summary>
    public static string? PlayerFolder(string game)
    {
        var name = string.Concat(game.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_')).Trim();
        return SDL3.SDL.GetPrefPath("Rose", name.Length > 0 ? name : "Game") is { Length: > 0 } own ? own : null;
    }

    public bool Has(string name) => All.Any(g => g.Name == name);

    /// <summary>Asked for every frame by buttons, so the folder is read once and again after a change made here.</summary>
    public IReadOnlyList<SavedGame> All
    {
        get
        {
            if (_all is not null) return _all;
            _all = new();
            if (Folder is null || !Directory.Exists(Folder)) return _all;
            foreach (var path in Directory.EnumerateFiles(Folder, "*" + Extension))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                    var when = DateTime.Parse(doc.RootElement.GetProperty("when").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    _all.Add(new SavedGame(Path.GetFileNameWithoutExtension(path), doc.RootElement.GetProperty("name").GetString() ?? "", when.ToLocalTime()));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
                {
                    Log.Warn($"{path} is not a saved game that can be read: {ex.Message}");
                }
            }
            _all.Sort((a, b) => b.When.CompareTo(a.When));
            return _all;
        }
    }

    private string PathOf(string name)
    {
        // The same names work on every system, and none leads out of the folder.
        if (name.Length is 0 or > 100 || name.Any(c => c < ' ' || "/\\:*?\"<>|".Contains(c)) || name.Contains("..", StringComparison.Ordinal) || name.Trim(' ', '.') != name)
            throw new InvalidDataException($"'{name}' cannot be the name of a saved game");
        return Path.Combine(Folder ?? throw new IOException("there is no folder for saved games"), name + Extension);
    }

    public bool Write(string name, Func<string> text)
    {
        try
        {
            var path = PathOf(name);
            Directory.CreateDirectory(Folder!);
            // Written beside the old one first: a crash or a full disk then costs nothing.
            var temporary = path + ".new";
            File.WriteAllText(temporary, text());
            File.Move(temporary, path, overwrite: true);
            _all = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or DataException)
        {
            Log.Error($"Could not save the game '{name}': {ex.Message}");
            return false;
        }
    }

    public string Read(string name)
    {
        var path = PathOf(name);
        return File.Exists(path) ? File.ReadAllText(path) : throw new FileNotFoundException("there is none with that name", path);
    }

    public void Delete(string name)
    {
        try
        {
            File.Delete(PathOf(name));
            _all = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Error($"Could not delete the saved game '{name}': {ex.Message}"); }
    }
}

/// <summary>
/// A saved game as text: the scene as it is, in the words of <see cref="SceneFile"/>, with what prefabs brought and what
/// every script remembers.
/// </summary>
internal static class SaveFile
{
    private const int Version = 1;

    public static string Write(Scene scene)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, IndentSize = 1 }))
        {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WriteString("name", scene.Name);
            w.WriteString("when", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            w.WritePropertyName("progress");
            scene.Progress.Write(w);
            w.WriteNumber("seconds", scene.Seconds);
            w.WriteBoolean("paused", scene.Paused);
            w.WritePropertyName("scene");
            w.WriteRawValue(SceneFile.WriteSettings(scene));
            w.WriteNumber("lastId", scene.LastId);
            w.WriteStartArray("objects");
            foreach (var o in scene.Objects)
                if (!o.Destroyed) SceneFile.WriteObject(w, o, scene.Host.Data, whole: true);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static Scene Read(string json, SceneHost host, out Progress progress)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() is var v and > Version) throw new InvalidDataException($"it was saved by a newer version of the game ({v})");
            progress = Progress.Read(root.GetProperty("progress"));
            var scene = new Scene(host) { Name = root.GetProperty("name").GetString() ?? "", Seconds = root.GetProperty("seconds").GetDouble(), Paused = root.GetProperty("paused").GetBoolean() };
            SceneFile.ReadSettings(scene, root.GetProperty("scene"));
            scene.LastId = root.GetProperty("lastId").GetInt32();
            // Scripts may have changed since: what no longer fits is left out, and said.
            var objects = new List<(SceneObject, JsonElement)>();
            foreach (var e in root.GetProperty("objects").EnumerateArray())
            {
                var o = SceneFile.ReadObject(e, scene, Log.Warn, whole: true);
                scene.Insert(scene.Objects.Count, o);
                objects.Add((o, e));
            }
            // They remember each other, so all have to be there first.
            foreach (var (o, e) in objects)
            {
                SceneFile.ReadState(e, o, Log.Warn);
                if (!e.TryGetProperty("mine", out var played)) continue;
                if (scene.Me is not { } me) scene.PlayerList.Add(me = new Player(1, "Player", host.Input) { IsMe = true, Progress = host.Progress });
                o.Player = me;
                if (played.GetBoolean()) me.Object = o;
            }
            return scene;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException or ArgumentException)
        {
            throw new InvalidDataException($"the file is damaged: {ex.Message}");
        }
    }
}

/// <summary>What a script remembers besides its data, in the shape that is written and read. The generated code uses its helpers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SavedState : DataAsset
{
    private readonly Behaviour _of;

    internal SavedState(Behaviour of) => _of = of;

    public override string DataTypeName => _of.DataTypeName;
    public override void VisitData(IDataVisitor visitor) => _of.VisitState(visitor);

    /// <summary>An object by its number. Empty is none, or one that is gone.</summary>
    /// <param name="o">The object, or null.</param>
    public static string NameOf(SceneObject? o) => o is { Destroyed: false, Scene: not null } ? o.Id.ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>A component by its object's number and its place there.</summary>
    /// <param name="b">The component, or null.</param>
    public static string NameOf(Behaviour? b)
    {
        if (b?.Object is not { } o || NameOf(o) is not { Length: > 0 } name) return "";
        for (var i = 0; i < o.Behaviours.Count; i++)
            if (o.Behaviours[i] == b) return $"{name}/{i.ToString(CultureInfo.InvariantCulture)}";
        return "";
    }

    /// <summary>The object that a saved name stands for, or null when it is gone.</summary>
    /// <param name="asks">A component in the same scene.</param>
    /// <param name="name">What <see cref="NameOf(SceneObject)"/> gave.</param>
    public static SceneObject? Object(Behaviour asks, string name) =>
        int.TryParse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id) ? asks.Scene.ById(id) : null;

    /// <summary>The component that a saved name stands for, or null when it is gone.</summary>
    /// <param name="asks">A component in the same scene.</param>
    /// <param name="name">What <see cref="NameOf(Behaviour)"/> gave.</param>
    public static T? Component<T>(Behaviour asks, string name) where T : Behaviour
    {
        var parts = name.Split('/');
        return parts.Length == 2 && Object(asks, parts[0]) is { } o && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < o.Behaviours.Count
            ? o.Behaviours[i] as T : null;
    }
}
