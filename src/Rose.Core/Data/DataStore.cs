using System.Numerics;
using System.Text;
using System.Text.Json;
using Rose.Formats;

namespace Rose.Data;

/// <summary>
/// Loads data assets from a built content folder and keeps one object per asset, so everything that loads the same
/// asset shares it, references included. It can read an asset again from disk (<see cref="Revert"/>) and write one
/// back to its source file (<see cref="Save"/>): that is how the inspector keeps what you change.
/// </summary>
/// <example>
/// <code>
/// var data = new DataStore("games/MyGame/Built");      // or context.Assets.Data in a game
/// var tanks = data.Load&lt;UnitDef&gt;(Assets.Units.Tanks);
/// foreach (var unit in data.All&lt;UnitDef&gt;()) ...
/// </code>
/// </example>
public sealed class DataStore
{
    private readonly string _root;
    private readonly Dictionary<AssetId, ManifestEntry> _entries = new();
    private readonly Dictionary<string, ManifestEntry> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<AssetId, string> _names = new();
    private readonly List<(AssetId Id, string Name, AssetKind Kind)> _all;
    private readonly Dictionary<AssetId, DataAsset> _loaded = new();
    private readonly Dictionary<AssetId, (string Type, string? Source)> _headers = new();
    private readonly Lock _gate = new();

    /// <summary>Something changed an asset: the inspector, <see cref="Revert"/> or <see cref="Touch"/>.</summary>
    public event Action<DataAsset>? Changed;

    public DataStore(string builtDirectory)
        : this(builtDirectory, Manifest.Read(File.ReadAllBytes(Path.Combine(builtDirectory, Manifest.FileName))))
    {
    }

    public DataStore(string builtDirectory, Manifest manifest)
    {
        _root = Path.GetFullPath(builtDirectory);
        foreach (var e in manifest.Entries) _names[e.Id] = e.Name;
        _all = manifest.Entries.OrderBy(e => e.Name, StringComparer.Ordinal).Select(e => (e.Id, e.Name, e.Kind)).ToList();
        foreach (var e in manifest.Entries.Where(e => e.Kind == AssetKind.Data))
        {
            _entries[e.Id] = e;
            _byName[e.Name] = e;
        }
    }

    /// <summary>Every data asset in the content, built or not yet loaded.</summary>
    public IReadOnlyList<ManifestEntry> Entries => _entries.Values.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

    /// <summary>The assets loaded so far.</summary>
    public IReadOnlyList<DataAsset> Loaded
    {
        get { lock (_gate) return _loaded.Values.OrderBy(a => a.AssetName, StringComparer.Ordinal).ToList(); }
    }

    public bool Contains(AssetId id) => _entries.ContainsKey(id);

    /// <summary>Every asset in the content, of any kind, by name: what an <see cref="AssetId"/> field can point at.</summary>
    public IReadOnlyList<(AssetId Id, string Name, AssetKind Kind)> AllAssets => _all;

    /// <summary>The name of an asset of any kind in the content.</summary>
    public string? NameOf(AssetId id) => _names.GetValueOrDefault(id);

    /// <summary>The C# type an asset is written as, without loading it (the inspector's reference menus use this).</summary>
    public string TypeNameOf(AssetId id) => Header(Entry(id)).Type;

    /// <summary>The file a change to this asset is saved to, or null when the build did not say (content from elsewhere).</summary>
    public string? SourceOf(DataAsset asset)
    {
        var source = Header(Entry(asset.Id)).Source;
        return source is null ? null : Path.GetFullPath(Path.Combine(_root, source));
    }

    public DataAsset Load(AssetId id)
    {
        lock (_gate) return LoadLocked(id);
    }

    public T Load<T>(AssetId id) where T : DataAsset
    {
        DataTypes.Ensure(typeof(T));
        var asset = Load(id);
        return asset as T ?? throw new DataException($"{asset} is a {asset.DataTypeName}, not a {typeof(T).Name}");
    }

    public T Load<T>(string name) where T : DataAsset =>
        _byName.TryGetValue(name, out var e) ? Load<T>(e.Id) : throw new DataException($"No data asset named '{name}'");

    /// <summary>Every asset that is a <typeparamref name="T"/> (or derives from it), loaded, by name.</summary>
    public IReadOnlyList<T> All<T>() where T : DataAsset
    {
        DataTypes.Ensure(typeof(T));
        var result = new List<T>();
        foreach (var e in Entries)
            if (DataTypes.TryFind(Header(e).Type, out var type, out _) && typeof(T).IsAssignableFrom(type))
                result.Add(Load<T>(e.Id));
        return result;
    }

    /// <summary>Read the asset from its built file again, into the same object: anything holding it sees the change.</summary>
    public void Revert(DataAsset asset)
    {
        lock (_gate)
        {
            var entry = Entry(asset.Id);
            _headers.Remove(asset.Id);
            var fresh = Create(entry);
            using var doc = Parse(entry);
            DataJson.Read(fresh, doc.RootElement, ResolveLocked);
            DataCopy.Into(fresh, asset);
        }
        Changed?.Invoke(asset);
    }

    /// <summary>Tell whoever listens that <paramref name="asset"/> was changed in place.</summary>
    public void Touch(DataAsset asset) => Changed?.Invoke(asset);

    /// <summary>
    /// Write the asset to its source file, so the next build keeps the change, and to its built file, so the game
    /// keeps it the next time it runs before a build. Returns the source file.
    /// </summary>
    public string Save(DataAsset asset)
    {
        var entry = Entry(asset.Id);
        var header = Header(entry);
        var source = SourceOf(asset) ?? throw new DataException($"{asset}: the build did not record its source file, so it cannot be saved");
        // The source keeps references by name and guid; the built file is the same plus where the source is.
        WriteAtomic(source, DataJson.Write(asset, nameOf: NameOf));
        WriteAtomic(Path.Combine(_root, entry.File), DataJson.Write(asset, header.Source, NameOf));
        return source;
    }

    /// <summary>The asset as it would be saved.</summary>
    public string ToJson(DataAsset asset) => DataJson.Write(asset, nameOf: NameOf);

    private DataAsset LoadLocked(AssetId id)
    {
        var entry = Entry(id);
        if (_loaded.TryGetValue(id, out var known))
        {
            // After the game is reloaded while running its classes are new: load the asset again as the new class.
            if (!DataTypes.TryFind(Header(entry).Type, out var type, out _) || type == known.GetType()) return known;
            _loaded.Remove(id);
        }
        var asset = Create(entry);
        // Known before it is read, so assets that refer to each other (or to themselves) load.
        _loaded[id] = asset;
        try
        {
            using var doc = Parse(entry);
            DataJson.Read(asset, doc.RootElement, ResolveLocked);
        }
        catch
        {
            _loaded.Remove(id);
            throw;
        }
        return asset;
    }

    private DataAsset? ResolveLocked(AssetId id, string? name)
    {
        if (id != default && _entries.ContainsKey(id)) return LoadLocked(id);
        if (name is not null && _byName.TryGetValue(name, out var e)) return LoadLocked(e.Id);
        return null;
    }

    private DataAsset Create(ManifestEntry entry)
    {
        var type = Header(entry).Type;
        if (!DataTypes.TryFind(type, out _, out var create))
            throw new DataException($"{entry.Name}: no data type '{type}'. Is it a [DataAsset] partial class, and is its assembly loaded?");
        var asset = create();
        asset.Id = entry.Id;
        asset.AssetName = entry.Name;
        return asset;
    }

    private ManifestEntry Entry(AssetId id) =>
        _entries.TryGetValue(id, out var e) ? e : throw new DataException($"Data asset {id} is not in the content. Was it deleted? Build again with Forge.");

    private (string Type, string? Source) Header(ManifestEntry entry)
    {
        lock (_gate)
        {
            if (_headers.TryGetValue(entry.Id, out var h)) return h;
            using var doc = Parse(entry);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(DataJson.TypeKey, out var t) || t.ValueKind != JsonValueKind.String)
                throw new DataException($"{entry.Name}: the built file has no \"{DataJson.TypeKey}\"");
            string? source = root.TryGetProperty(DataJson.SourceKey, out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            return _headers[entry.Id] = (t.GetString()!, source);
        }
    }

    private JsonDocument Parse(ManifestEntry entry)
    {
        var path = Path.Combine(_root, entry.File);
        try { return JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new DataException($"{entry.Name}: {ex.Message}", ex); }
        catch (IOException ex) { throw new DataException($"{entry.Name}: cannot read {path}: {ex.Message}", ex); }
    }

    private static void WriteAtomic(string path, string text)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Copies every field of one asset into another of the same type, through the generated visitors.</summary>
internal static class DataCopy
{
    public static void Into(DataAsset from, DataAsset to)
    {
        if (from.GetType() != to.GetType()) throw new DataException($"Cannot copy a {from.DataTypeName} into a {to.DataTypeName}");
        var recorder = new Recorder();
        from.VisitData(recorder);
        to.VisitData(new Replayer(recorder.Values));
    }

    private sealed class Recorder : IDataVisitor
    {
        public readonly List<object?> Values = new();
        public void Field(string label, ref bool value) => Values.Add(value);
        public void Field(string label, ref int value) => Values.Add(value);
        public void Field(string label, ref long value) => Values.Add(value);
        public void Field(string label, ref float value) => Values.Add(value);
        public void Field(string label, ref double value) => Values.Add(value);
        public void Field(string label, ref string value) => Values.Add(value);
        public void Field(string label, ref Vector2 value) => Values.Add(value);
        public void Field(string label, ref Vector3 value) => Values.Add(value);
        public void Field(string label, ref Vector4 value) => Values.Add(value);
        public void Field(string label, ref AssetId value) => Values.Add(value);
        public void Enum(string label, ref long value, DataEnum info) => Values.Add(value);
        public void Reference<T>(string label, ref T? value) where T : DataAsset => Values.Add(value);
        public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => Values.Add(value);
        // The fresh object is thrown away, so its list can be handed over as it is.
        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item) => Values.Add(list);
    }

    private sealed class Replayer(List<object?> values) : IDataVisitor
    {
        private int _next;
        private T Next<T>() => (T)values[_next++]!;
        public void Field(string label, ref bool value) => value = Next<bool>();
        public void Field(string label, ref int value) => value = Next<int>();
        public void Field(string label, ref long value) => value = Next<long>();
        public void Field(string label, ref float value) => value = Next<float>();
        public void Field(string label, ref double value) => value = Next<double>();
        public void Field(string label, ref string value) => value = Next<string>();
        public void Field(string label, ref Vector2 value) => value = Next<Vector2>();
        public void Field(string label, ref Vector3 value) => value = Next<Vector3>();
        public void Field(string label, ref Vector4 value) => value = Next<Vector4>();
        public void Field(string label, ref AssetId value) => value = Next<AssetId>();
        public void Enum(string label, ref long value, DataEnum info) => value = Next<long>();
        public void Reference<T>(string label, ref T? value) where T : DataAsset => value = (T?)values[_next++];
        public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => value = Next<T>();
        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item) => list = Next<List<T>>();
    }
}
