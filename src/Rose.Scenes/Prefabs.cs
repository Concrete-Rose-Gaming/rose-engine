using System.Diagnostics.CodeAnalysis;

namespace Rose.Scenes;

/// <summary>
/// The project's prefabs: things made once and used many times. A prefab is a file like a scene, holding one object and
/// what hangs on it. A scene keeps only a prefab's name and where it stands, so changing the file changes every use of it.
/// </summary>
internal sealed class Prefabs(SceneHost host)
{
    public const string Extension = ".prefab";

    private readonly Dictionary<string, Scene> _loaded = new(StringComparer.Ordinal);
    private readonly HashSet<string> _loading = new(StringComparer.Ordinal);

    /// <summary>Where the files are. Null when there are none.</summary>
    public string? Folder { get; set; }
    /// <summary>Where to look for one that is not in there: the folders of plugins.</summary>
    public IReadOnlyList<string> More { get; set; } = [];

    /// <summary>Read the files again when they are next needed: they, or the scripts in them, changed.</summary>
    public void Forget() => _loaded.Clear();

    public static string PathOf(string folder, string name) => GameProject.PathIn(folder, name, Extension, "prefab");

    /// <summary>The object that is copied for each use. Do not change it.</summary>
    public SceneObject Get(string name)
    {
        if (_loaded.TryGetValue(name, out var known)) return Root(known);
        if (Folder is null) throw new FileNotFoundException($"there is no prefab called '{name}'");
        if (!_loading.Add(name)) throw new InvalidDataException($"the prefab {name} has itself inside it");
        try
        {
            var folder = More.Prepend(Folder).FirstOrDefault(f => File.Exists(Path.Combine(f, name + Extension))) ?? Folder;
            var scene = SceneFile.Read(File.ReadAllText(PathOf(folder, name)), host, name);
            if (scene.Objects.Count == 0) throw new InvalidDataException($"the prefab {name} is empty");
            _loaded[name] = scene;
            return Root(scene);
        }
        finally { _loading.Remove(name); }
    }

    public bool TryGet(string name, [NotNullWhen(true)] out SceneObject? prefab, out string problem)
    {
        try { (prefab, problem) = (Get(name), ""); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { (prefab, problem) = (null, ex.Message); }
        return prefab is not null;
    }

    public static SceneObject Root(Scene scene) => scene.Tree[0].Object;
}
