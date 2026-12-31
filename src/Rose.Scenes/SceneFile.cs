using System.Numerics;
using System.Text;
using System.Text.Json;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>
/// Scenes as JSON (<c>.scene</c>): one entry per object, each component written like a data asset. Easy to read, compare
/// and merge. Reading is forgiving, because scripts change: a field a component no longer has is reported and dropped,
/// and a component whose class is missing keeps its text for when it comes back.
/// </summary>
public static class SceneFile
{
    /// <summary>What the names of scene files end with.</summary>
    public const string Extension = ".scene";
    private const int Version = 1;
    private static readonly JsonWriterOptions Pretty = new() { Indented = true, IndentSize = 2 };
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The scene as the text of its file.</summary>
    /// <param name="scene">The scene to write. It is not changed.</param>
    public static string Write(Scene scene)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Pretty))
        {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WritePropertyName("scene");
            w.WriteRawValue(WriteSettings(scene));
            w.WriteNumber("lastId", scene.LastId);
            w.WriteStartArray("objects");
            foreach (var o in scene.Objects)
                if (!o.IsPart) WriteObject(w, o, scene.Host.Data);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return DataJson.Tidy(Encoding.UTF8.GetString(ms.ToArray())) + "\n";
    }

    /// <summary>The text of a prefab file: an object and what hangs on it, without the rest of its scene.</summary>
    internal static string WritePrefab(SceneObject root)
    {
        var from = root.Scene;
        var scene = new Scene(from.Host) { Name = root.Name, Is3D = from.Is3D, Background = from.Background, Realistic = from.Realistic, Sun = from.Sun };
        foreach (var o in root.Descendants.Prepend(root))
        {
            if (o.IsPart) continue;
            using var doc = JsonDocument.Parse(WriteObject(o));
            var copy = ReadObject(doc.RootElement, scene, static _ => { });
            if (o == root) (copy.ParentId, copy.Position) = (0, Vector3.Zero);
            scene.Insert(scene.Objects.Count, copy);
        }
        return Write(scene);
    }

    /// <summary>The scene's own settings, without its objects.</summary>
    internal static string WriteSettings(Scene scene)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Pretty))
        {
            w.WriteStartObject();
            w.WriteBoolean("3d", scene.Is3D);
            Numbers(w, "background", scene.Background.X, scene.Background.Y, scene.Background.Z);
            w.WriteBoolean("realistic", scene.Realistic);
            Numbers(w, "sun", scene.Sun.X, scene.Sun.Y);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    internal static string WriteObject(SceneObject o)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Pretty)) WriteObject(w, o, o.Scene.Host.Data);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <param name="whole">For a saved game: also what comes from a prefab, and what scripts remember besides their data.</param>
    internal static void WriteObject(Utf8JsonWriter w, SceneObject o, DataStore data, bool whole = false)
    {
        w.WriteStartObject();
        w.WriteNumber("id", o.Id);
        w.WriteString("name", o.Name);
        if (!o.Active) w.WriteBoolean("active", false);
        if (o.ParentId != 0) w.WriteNumber("parent", o.ParentId);
        Numbers(w, "position", o.Position.X, o.Position.Y, o.Position.Z);
        if (o.Rotation != Vector3.Zero) Numbers(w, "rotation", o.Rotation.X, o.Rotation.Y, o.Rotation.Z);
        if (o.Scale != Vector3.One) Numbers(w, "scale", o.Scale.X, o.Scale.Y, o.Scale.Z);
        if (o.Prefab is not null)
        {
            w.WriteString("prefab", o.Prefab);
            // The rest is in the prefab's file.
            if (!whole) { w.WriteEndObject(); return; }
        }
        w.WriteStartArray("components");
        foreach (var b in o.Behaviours)
            w.WriteRawValue(b is MissingBehaviour m ? m.Json : DataJson.Write(b, nameOf: data.NameOf, anyNumber: whole));
        w.WriteEndArray();
        if (whole)
        {
            if (o.Moved != Vector3.Zero) Numbers(w, "moved", o.Moved.X, o.Moved.Y, o.Moved.Z);
            if (o.Turned != Vector3.Zero) Numbers(w, "turned", o.Turned.X, o.Turned.Y, o.Turned.Z);
            if (o.Grown != Vector3.One) Numbers(w, "grown", o.Grown.X, o.Grown.Y, o.Grown.Z);
            if (o.Player is { } p && o.Parent?.Player != p) w.WriteBoolean("mine", p.Object == o);
            w.WriteStartArray("state");
            foreach (var b in o.Behaviours) w.WriteRawValue(b.Started ? DataJson.Write(new SavedState(b), nameOf: data.NameOf, anyNumber: true) : "null");
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    private static void Numbers(Utf8JsonWriter w, string name, params ReadOnlySpan<float> values)
    {
        w.WriteStartArray(name);
        // JSON has no word for infinity, and one bad number must not make a scene impossible to save.
        foreach (var v in values) w.WriteNumberValue(float.IsFinite(v) ? v : 0);
        w.WriteEndArray();
    }

    /// <summary>Read a scene. <paramref name="warn"/> hears about anything left out.</summary>
    /// <param name="json">The text of the file.</param>
    /// <param name="host">What the scene will draw, sound and listen with.</param>
    /// <param name="name">What to call the scene.</param>
    /// <param name="warn">Null writes to the log.</param>
    public static Scene Read(string json, SceneHost host, string name, Action<string>? warn = null)
    {
        warn ??= Log.Warn;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(DataJson.SkipBom(Encoding.UTF8.GetBytes(json)), Lenient); }
        catch (JsonException ex) { throw new InvalidDataException($"scene {name} is not valid JSON: {ex.Message}"); }
        using var _ = doc;
        var root = doc.RootElement;
        try
        {
            if (root.GetProperty("version").GetInt32() is var v and > Version)
                throw new InvalidDataException($"scene {name} was saved by a newer version of the editor ({v}, this one reads up to {Version})");
            var scene = new Scene(host) { Name = name };
            ReadSettings(scene, root.GetProperty("scene"));
            if (root.TryGetProperty("lastId", out var last)) scene.LastId = last.GetInt32();
            var used = new HashSet<int>();
            foreach (var e in root.GetProperty("objects").EnumerateArray())
            {
                var o = ReadObject(e, scene, warn);
                // Two of a number (a merge, or a copy by hand): the second gets a new one.
                if (!used.Add(o.Id)) o.Id = 0;
                scene.Insert(scene.Objects.Count, o);
                used.Add(o.Id);
            }
            scene.MendParents(warn);
            foreach (var o in scene.Objects.ToArray()) scene.Fill(o, warn);
            return scene;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            throw new InvalidDataException($"scene {name} is not a scene file this editor can read: {ex.Message}");
        }
    }

    /// <summary>Read a scene from its file. It is called what the file is called.</summary>
    /// <param name="path">The .scene file.</param>
    /// <param name="host">What the scene will draw, sound and listen with.</param>
    /// <param name="warn">Hears about anything left out. Null writes to the log.</param>
    public static Scene Load(string path, SceneHost host, Action<string>? warn = null) =>
        Read(File.ReadAllText(path), host, Path.GetFileNameWithoutExtension(path), warn);

    internal static void ReadSettings(Scene scene, JsonElement e)
    {
        if (e.TryGetProperty("3d", out var is3D)) scene.Is3D = is3D.GetBoolean();
        if (e.TryGetProperty("background", out var b)) scene.Background = Vector(b);
        if (e.TryGetProperty("realistic", out var r)) scene.Realistic = r.GetBoolean();
        if (e.TryGetProperty("sun", out var s)) scene.Sun = new Vector2(s[0].GetSingle(), s[1].GetSingle());
    }

    /// <summary>Read one object. A use of a prefab is bare until <see cref="Scene.Fill(SceneObject, Action{string})"/> is called, once it is in the scene.</summary>
    /// <param name="whole">From a saved game: with all that a prefab brought. <see cref="ReadState"/> comes after, once every object is there.</param>
    internal static SceneObject ReadObject(JsonElement e, Scene scene, Action<string> warn, bool whole = false)
    {
        var id = e.GetProperty("id").GetInt32();
        if (!whole) id = Math.Max(0, id);
        var o = new SceneObject { Id = id, IsPart = id < 0, Name = e.GetProperty("name").GetString() ?? "", Scene = scene };
        if (e.TryGetProperty("active", out var active)) o.Active = active.GetBoolean();
        if (e.TryGetProperty("parent", out var parent)) o.ParentId = whole ? parent.GetInt32() : Math.Max(0, parent.GetInt32());
        if (e.TryGetProperty("position", out var p)) o.Position = Vector(p);
        if (e.TryGetProperty("rotation", out var r)) o.Rotation = Vector(r);
        if (e.TryGetProperty("scale", out var s)) o.Scale = Vector(s);
        if (whole)
        {
            if (e.TryGetProperty("moved", out var moved)) o.Moved = Vector(moved);
            if (e.TryGetProperty("turned", out var turned)) o.Turned = Vector(turned);
            if (e.TryGetProperty("grown", out var grown)) o.Grown = Vector(grown);
        }
        if (e.TryGetProperty("prefab", out var prefab)) o.Prefab = prefab.GetString();
        if ((whole || o.Prefab is null) && e.TryGetProperty("components", out var list))
            foreach (var c in list.EnumerateArray()) o.Add(ReadBehaviour(c, scene, o.Name, warn, whole));
        return o;
    }

    /// <summary>From a saved game: what the scripts of an object remembered.</summary>
    internal static void ReadState(JsonElement e, SceneObject o, Action<string> warn)
    {
        var i = 0;
        foreach (var state in e.GetProperty("state").EnumerateArray())
        {
            if (i >= o.Behaviours.Count) return;
            var b = o.Behaviours[i++];
            if (state.ValueKind == JsonValueKind.Null || b is MissingBehaviour) continue;
            b.Started = true;
            Fill(new SavedState(b), state, o.Scene, o.Name, warn, () => new SavedState(b), anyNumber: true);
        }
    }

    private static Vector3 Vector(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

    private static Behaviour ReadBehaviour(JsonElement e, Scene scene, string on, Action<string> warn, bool anyNumber)
    {
        var typeName = e.TryGetProperty(DataJson.TypeKey, out var t) ? t.GetString() ?? "" : "";
        if (!DataTypes.TryFind(typeName, out var type, out var create) || !typeof(Behaviour).IsAssignableFrom(type))
        {
            warn($"{scene.Name}: '{on}' has a component '{typeName}' that no script defines. It is kept, but does nothing.");
            return new MissingBehaviour(typeName, e.GetRawText());
        }
        // Making one runs the script's own code: the first values of its fields, and its constructor.
        try { return (Behaviour)Fill(create(), e, scene, on, warn, create, anyNumber); }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            var problem = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;
            var where = problem.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(".cs:line", StringComparison.Ordinal))?.Trim();
            warn($"{scene.Name}: {typeName} on '{on}' fails while it is made, so it does nothing: {problem.GetType().Name}: {problem.Message}{(where is null ? "" : $" ({where})")}. "
                + "Its fields and constructor run before it is in the scene: do this in Start.");
            return new MissingBehaviour(typeName, e.GetRawText());
        }
    }

    private static DataAsset Fill(DataAsset into, JsonElement e, Scene scene, string on, Action<string> warn, Func<DataAsset> again, bool anyNumber)
    {
        var data = scene.Host.Data;
        try { DataJson.Read(into, e, Resolve, IdOf, anyNumber); }
        catch (DataException)
        {
            // Something in it no longer fits the class. Take the fields one at a time and leave out those that fail.
            into = again();
            foreach (var field in e.EnumerateObject())
            {
                if (field.Name == DataJson.TypeKey) continue;
                try
                {
                    using var one = JsonDocument.Parse("{\"" + JsonEncodedText.Encode(field.Name) + "\": " + field.Value.GetRawText() + "}");
                    DataJson.Read(into, one.RootElement, Resolve, IdOf, anyNumber);
                }
                catch (DataException ex) { warn($"{scene.Name}: '{on}': left out {ex.Message.TrimStart('(')}"); }
            }
        }
        return into;

        DataAsset? Resolve(AssetId id, string? name)
        {
            if (id != default && data.Contains(id)) return data.Load(id);
            return name is not null && IdOf(name) is { } byName && data.Contains(byName) ? data.Load(byName) : null;
        }

        AssetId? IdOf(string name)
        {
            foreach (var a in data.AllAssets)
                if (a.Name == name) return a.Id;
            return null;
        }
    }
}
