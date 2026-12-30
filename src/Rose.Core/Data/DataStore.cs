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
/// var scouts = data.Load&lt;UnitDef&gt;(Assets.Units.Scouts);
/// foreach (var unit in data.All&lt;UnitDef&gt;()) ...
/// </code>
/// </example>
public sealed class DataStore
{
    /// <summary>
    /// One data asset: how to read it, and where a change is saved. A built asset is saved to its source (named in the
    /// built file) and to the built file; one read straight from its source, to the source; an embedded one, nowhere.
    /// </summary>
    private sealed record Item(ManifestEntry Entry, Func<byte[]> Read, string? BuiltPath, string? SourcePath);

    private readonly string? _root;
    private readonly Dictionary<AssetId, Item> _items = new();
    private readonly Dictionary<string, AssetId> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<AssetId, string> _names = new();
    private readonly Dictionary<string, AssetId> _ids = new(StringComparer.Ordinal);
    private readonly List<(AssetId Id, string Name, AssetKind Kind)> _all;
    private readonly Dictionary<AssetId, DataAsset> _loaded = new();
    private readonly Dictionary<AssetId, (string Type, string? Source)> _headers = new();
    private readonly Lock _gate = new();
    // The assets added by the load in progress, references included.
    private List<AssetId>? _loading;

    /// <summary>Something changed an asset: the inspector, <see cref="Revert"/> or <see cref="Touch"/>.</summary>
    public event Action<DataAsset>? Changed;

    /// <summary>The data assets in a content folder built by Forge.</summary>
    /// <param name="builtDirectory">The folder that Forge wrote, with a manifest in it.</param>
    public DataStore(string builtDirectory)
        : this(builtDirectory, Manifest.Read(File.ReadAllBytes(Path.Combine(builtDirectory, Manifest.FileName))))
    {
    }

    /// <summary>The data assets in a content folder built by Forge, when its manifest has been read already.</summary>
    /// <param name="builtDirectory">The folder that Forge wrote.</param>
    /// <param name="manifest">Its manifest.</param>
    public DataStore(string builtDirectory, Manifest manifest)
        : this(Path.GetFullPath(builtDirectory), manifest.Entries, manifest.Entries.Where(e => e.Kind == AssetKind.Data).Select(e =>
        {
            var path = Path.Combine(Path.GetFullPath(builtDirectory), e.File);
            return new Item(e, () => File.ReadAllBytes(path), path, null);
        }))
    {
    }

    private DataStore(string? root, IEnumerable<ManifestEntry> all, IEnumerable<Item> items)
    {
        _root = root;
        var everything = all.ToList();
        foreach (var item in items)
        {
            if (!_items.TryAdd(item.Entry.Id, item))
                throw new DataException($"{item.Entry.Name} and {_items[item.Entry.Id].Entry.Name} have the same guid: delete one .meta file");
            _byName[item.Entry.Name] = item.Entry.Id;
            if (!everything.Contains(item.Entry)) everything.Add(item.Entry);
        }
        foreach (var e in everything) (_names[e.Id], _ids[e.Name]) = (e.Name, e.Id);
        _all = everything.OrderBy(e => e.Name, StringComparer.Ordinal).Select(e => (e.Id, e.Name, e.Kind)).ToList();
    }

    /// <summary>
    /// The <c>.asset</c> files in a content folder, read as they are, without a build: for a server, a tool or a test.
    /// Names are <c>mount/folder/file</c>, as Forge would give them; ids come from the .meta files beside them (or,
    /// for a file Forge has not seen yet, from its name). <see cref="Save"/> writes straight back to the files.
    /// </summary>
    /// <param name="contentDirectory">The folder with the .asset files.</param>
    /// <param name="mount">What the names of its assets begin with.</param>
    public static DataStore FromDirectory(string contentDirectory, string mount = "Game")
    {
        var root = Path.GetFullPath(contentDirectory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"No content folder at {root}");
        var walk = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var items = Directory.EnumerateFiles(root, "*" + Extension, walk).Order(StringComparer.Ordinal).Select(path =>
        {
            var name = NameFor(mount, Path.GetRelativePath(root, path));
            var meta = path + ".meta";
            var id = File.Exists(meta) ? IdFromMeta(File.ReadAllText(meta), meta) : IdFromName(name);
            return new Item(new ManifestEntry(id, AssetKind.Data, name, path, "", new FileInfo(path).Length), () => File.ReadAllBytes(path), null, path);
        }).ToList();
        return new DataStore(null, [], items);
    }

    /// <summary>
    /// The <c>.asset</c> files embedded in an assembly whose resource names start with <paramref name="folder"/>
    /// (embed them with <c>LogicalName="Data/%(RecursiveDir)%(Filename)%(Extension)"</c>, and their .meta files too).
    /// Read-only: there is no file to save to.
    /// </summary>
    /// <param name="assembly">The assembly that they are embedded in.</param>
    /// <param name="folder">What the names of the resources begin with.</param>
    /// <param name="mount">What the names of the assets begin with.</param>
    public static DataStore FromResources(System.Reflection.Assembly assembly, string folder, string mount = "Game")
    {
        var names = assembly.GetManifestResourceNames().Select(n => (Resource: n, Path: n.Replace('\\', '/'))).ToList();
        string Text(string resource)
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        byte[] Bytes(string resource)
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
        var items = new List<Item>();
        foreach (var (resource, path) in names.Where(n => n.Path.StartsWith(folder, StringComparison.Ordinal) && n.Path.EndsWith(Extension, StringComparison.Ordinal)).OrderBy(n => n.Path, StringComparer.Ordinal))
        {
            var name = NameFor(mount, path[folder.Length..]);
            var meta = names.FirstOrDefault(n => n.Path == path + ".meta").Resource;
            var id = meta is null ? IdFromName(name) : IdFromMeta(Text(meta), meta);
            items.Add(new Item(new ManifestEntry(id, AssetKind.Data, name, path, "", 0), () => Bytes(resource), null, null));
        }
        return new DataStore(null, [], items);
    }

    private const string Extension = ".asset";

    private static string NameFor(string mount, string relative)
    {
        var rel = relative.Replace('\\', '/').TrimStart('/');
        return $"{mount}/{rel[..^Extension.Length]}";
    }

    private static AssetId IdFromMeta(string text, string where)
    {
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim();
            if (!t.StartsWith("guid", StringComparison.Ordinal)) continue;
            var eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim() == "guid" && Guid.TryParse(t[(eq + 1)..].Trim(), out var g) && g != Guid.Empty) return new AssetId(g);
        }
        throw new DataException($"{where}: no guid");
    }

    /// <summary>A stable id for a file that has no .meta yet. Forge gives it a real one when it builds.</summary>
    private static AssetId IdFromName(string name) => new(new Guid(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(name))));

    /// <summary>Every data asset in the content, built or not yet loaded.</summary>
    public IReadOnlyList<ManifestEntry> Entries => _items.Values.Select(i => i.Entry).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

    /// <summary>The assets loaded so far.</summary>
    public IReadOnlyList<DataAsset> Loaded
    {
        get { lock (_gate) return _loaded.Values.OrderBy(a => a.AssetName, StringComparer.Ordinal).ToList(); }
    }

    /// <summary>Whether there is a data asset with this id.</summary>
    /// <param name="id">The id to look for.</param>
    public bool Contains(AssetId id) => _items.ContainsKey(id);

    /// <summary>Every asset in the content, of any kind, by name: what an <see cref="AssetId"/> field can point at.</summary>
    public IReadOnlyList<(AssetId Id, string Name, AssetKind Kind)> AllAssets => _all;

    /// <summary>The name of an asset of any kind in the content.</summary>
    /// <param name="id">The id of the asset.</param>
    /// <returns>The name, or null when no asset has this id.</returns>
    public string? NameOf(AssetId id) => _names.GetValueOrDefault(id);

    /// <summary>The C# type an asset is written as, without loading it (the inspector's reference menus use this).</summary>
    /// <param name="id">The id of a data asset. Throws when there is none.</param>
    public string TypeNameOf(AssetId id) => Header(ItemOf(id)).Type;

    /// <summary>The file a change to this asset is saved to, or null when there is none (embedded data, or a build that did not say).</summary>
    /// <param name="asset">An asset that came from this store.</param>
    public string? SourceOf(DataAsset asset)
    {
        var item = ItemOf(asset.Id);
        if (item.SourcePath is not null) return item.SourcePath;
        var source = Header(item).Source;
        return source is null || _root is null ? null : Path.GetFullPath(Path.Combine(_root, source));
    }

    /// <summary>Get a data asset, read the first time it is asked for. Everybody who asks gets the same object. Throws a <see cref="DataException"/> when it is not there or cannot be read.</summary>
    /// <param name="id">The id of the asset.</param>
    public DataAsset Load(AssetId id)
    {
        lock (_gate) return LoadLocked(id);
    }

    /// <summary>Get a data asset of a certain type, read the first time it is asked for. Throws a <see cref="DataException"/> when it is not there or of another type.</summary>
    /// <param name="id">The id of the asset.</param>
    public T Load<T>(AssetId id) where T : DataAsset
    {
        DataTypes.Ensure(typeof(T));
        var asset = Load(id);
        return asset as T ?? throw new DataException($"{asset} is a {asset.DataTypeName}, not a {typeof(T).Name}");
    }

    /// <summary>Get a data asset by its name, read the first time it is asked for. Throws a <see cref="DataException"/> when it is not there or of another type.</summary>
    /// <param name="name">Its name, such as <c>Game/Settings/movement</c>.</param>
    public T Load<T>(string name) where T : DataAsset =>
        _byName.TryGetValue(name, out var id) ? Load<T>(id) : throw new DataException($"No data asset named '{name}'");

    /// <summary>Every asset that is a <typeparamref name="T"/> (or derives from it), loaded, by name.</summary>
    public IReadOnlyList<T> All<T>() where T : DataAsset
    {
        DataTypes.Ensure(typeof(T));
        var result = new List<T>();
        foreach (var e in Entries)
            if (DataTypes.TryFind(Header(ItemOf(e.Id)).Type, out var type, out _) && typeof(T).IsAssignableFrom(type))
                result.Add(Load<T>(e.Id));
        return result;
    }

    /// <summary>Read the asset from disk again, into the same object: anything holding it sees the change.</summary>
    /// <param name="asset">The asset to read again. Changes to it that were not saved are lost.</param>
    public void Revert(DataAsset asset)
    {
        lock (_gate)
        {
            var item = ItemOf(asset.Id);
            _headers.Remove(asset.Id);
            var fresh = Create(item);
            using var doc = Parse(item);
            DataJson.Read(fresh, doc.RootElement, ResolveLocked, IdOf);
            DataCopy.Into(fresh, asset);
        }
        Changed?.Invoke(asset);
    }

    /// <summary>Tell whoever listens that <paramref name="asset"/> was changed in place.</summary>
    /// <param name="asset">The asset that was changed.</param>
    public void Touch(DataAsset asset) => Changed?.Invoke(asset);

    /// <summary>
    /// Write the asset to its source file, so the next build keeps the change, and to its built file if it has one, so
    /// the game keeps it the next time it runs before a build. Returns the source file.
    /// </summary>
    /// <param name="asset">The asset to save. Throws a <see cref="DataException"/> when it has no source file.</param>
    public string Save(DataAsset asset)
    {
        var item = ItemOf(asset.Id);
        var source = SourceOf(asset) ?? throw new DataException($"{asset}: there is no source file to save it to (embedded data, or a build that did not record it)");
        // The source keeps references by name and guid; the built file is the same plus where the source is.
        WriteAtomic(source, DataJson.Write(asset, nameOf: NameOf));
        if (item.BuiltPath is not null) WriteAtomic(item.BuiltPath, DataJson.Write(asset, Header(item).Source, NameOf));
        return source;
    }

    /// <summary>The asset as it would be saved.</summary>
    /// <param name="asset">The asset to write.</param>
    public string ToJson(DataAsset asset) => DataJson.Write(asset, nameOf: NameOf);

    private AssetId? IdOf(string name) => _ids.TryGetValue(name, out var id) ? id : null;

    private DataAsset LoadLocked(AssetId id)
    {
        var item = ItemOf(id);
        if (_loaded.TryGetValue(id, out var known))
        {
            // After the game is reloaded while running its classes are new: load the asset again as the new class.
            if (!DataTypes.TryFind(Header(item).Type, out var type, out _) || type == known.GetType()) return known;
            _loaded.Remove(id);
        }
        var asset = Create(item);
        // Known before it is read, so assets that refer to each other (or to themselves) load.
        _loaded[id] = asset;
        var outermost = _loading is null;
        (_loading ??= new List<AssetId>()).Add(id);
        try
        {
            using var doc = Parse(item);
            DataJson.Read(asset, doc.RootElement, ResolveLocked, IdOf);
        }
        catch
        {
            // Assets loaded on the way may point at this half-read one: forget them all, and the next load starts clean.
            foreach (var other in _loading!) _loaded.Remove(other);
            throw;
        }
        finally
        {
            if (outermost) _loading = null;
        }
        return asset;
    }

    private DataAsset? ResolveLocked(AssetId id, string? name)
    {
        if (id != default && _items.ContainsKey(id)) return LoadLocked(id);
        if (name is not null && _byName.TryGetValue(name, out var byName)) return LoadLocked(byName);
        return null;
    }

    private DataAsset Create(Item item)
    {
        var type = Header(item).Type;
        if (!DataTypes.TryFind(type, out _, out var create))
            throw new DataException($"{item.Entry.Name}: no data type '{type}'. Is it a [DataAsset] partial class, and is its assembly loaded?");
        var asset = create();
        asset.Id = item.Entry.Id;
        asset.AssetName = item.Entry.Name;
        return asset;
    }

    private Item ItemOf(AssetId id) =>
        _items.TryGetValue(id, out var item) ? item : throw new DataException($"Data asset {id} is not in the content. Was it deleted? Build again with Forge.");

    private (string Type, string? Source) Header(Item item)
    {
        lock (_gate)
        {
            if (_headers.TryGetValue(item.Entry.Id, out var h)) return h;
            using var doc = Parse(item);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(DataJson.TypeKey, out var t) || t.ValueKind != JsonValueKind.String)
                throw new DataException($"{item.Entry.Name}: no \"{DataJson.TypeKey}\": the name of its C# class");
            string? source = root.TryGetProperty(DataJson.SourceKey, out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            return _headers[item.Entry.Id] = (t.GetString()!, source);
        }
    }

    private static JsonDocument Parse(Item item)
    {
        try { return JsonDocument.Parse(DataJson.SkipBom(item.Read()), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new DataException($"{item.Entry.Name}: {ex.Message}", ex); }
        catch (IOException ex) { throw new DataException($"{item.Entry.Name}: cannot read it: {ex.Message}", ex); }
    }

    private static void WriteAtomic(string path, string text)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Copies data through the generated visitors.</summary>
public static class DataCopy
{
    internal static T Clone<T>(T asset) where T : DataAsset
    {
        if (!DataTypes.TryFind(asset.DataTypeName, out _, out var create)) throw new DataException($"No data type '{asset.DataTypeName}'");
        var copy = (T)create();
        Into(asset, copy);
        copy.AssetName = asset.AssetName.Length == 0 ? "" : asset.AssetName + " (copy)";
        return copy;
    }

    internal static void Into(DataAsset from, DataAsset to)
    {
        if (from.GetType() != to.GetType()) throw new DataException($"Cannot copy a {from.DataTypeName} into a {to.DataTypeName}");
        var recorder = new Recorder();
        from.VisitData(recorder);
        to.VisitData(new Replayer(recorder.Values));
        to.VisitData(Detacher.Instance);
    }

    /// <summary>A copy of a list item whose own lists, at any depth, are not shared with the original.</summary>
    /// <param name="item">The item to copy.</param>
    /// <param name="visit">Hands the item's fields to a visitor.</param>
    public static T Item<T>(T item, ItemVisitor<T> visit)
    {
        visit(Detacher.Instance, "", ref item);
        return item;
    }

    /// <summary>Swaps every list for a copy of itself, inside structs and other lists too.</summary>
    private sealed class Detacher : IDataVisitor
    {
        public static readonly Detacher Instance = new();
        public void Field(string label, ref bool value) { }
        public void Field(string label, ref int value) { }
        public void Field(string label, ref long value) { }
        public void Field(string label, ref float value) { }
        public void Field(string label, ref double value) { }
        public void Field(string label, ref string value) { }
        public void Field(string label, ref Vector2 value) { }
        public void Field(string label, ref Vector3 value) { }
        public void Field(string label, ref Vector4 value) { }
        public void Field(string label, ref AssetId value) { }
        public void Enum(string label, ref long value, DataEnum info) { }
        public void Reference<T>(string label, ref T? value) where T : DataAsset { }
        public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => T.VisitData(ref value, this);
        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
        {
            list = list is null ? new List<T>() : new List<T>(list);
            foreach (ref var x in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list)) item(this, "", ref x);
        }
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
        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item) => list = (List<T>)values[_next++]!;
    }
}
