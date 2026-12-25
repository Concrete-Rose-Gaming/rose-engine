using Rose.Formats;
using Rose.Gpu;

namespace Rose.Assets;

/// <summary>
/// The Resources layer. Loads compiled assets from Built/ by stable id and hands out handles.
/// Knows nothing about rendering beyond creating GPU textures (dependencies point one way).
/// </summary>
public sealed class AssetStore : IDisposable
{
    private readonly GpuDevice _device;
    private readonly StagingUploader _uploader;
    private readonly HandlePool<Texture> _textures = new();
    private readonly Dictionary<AssetId, Handle<Texture>> _textureById = new();
    private readonly Dictionary<AssetId, SpriteSheet> _spriteById = new();
    private readonly Dictionary<AssetId, ModelFile> _modelById = new();
    private readonly Dictionary<string, ManifestEntry> _byName = new(StringComparer.Ordinal);
    private readonly string _root;

    public Manifest Manifest { get; }

    private Rose.Data.DataStore? _data;

    /// <summary>The game's data assets (<see cref="Rose.Data.DataAsset"/>), loaded on first use and shared.</summary>
    public Rose.Data.DataStore Data => _data ??= new Rose.Data.DataStore(_root, Manifest);

    public AssetStore(GpuDevice device, StagingUploader uploader, string builtDirectory)
    {
        _device = device;
        _uploader = uploader;
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(builtDirectory));
        var manifestPath = Path.Combine(_root, Manifest.FileName);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"No content manifest at {manifestPath}. Run Forge first (scripts/build-content.sh).", manifestPath);
        Manifest = Manifest.Read(File.ReadAllBytes(manifestPath));
        foreach (var e in Manifest.Entries)
            _byName[e.Name] = e;
    }

    public ManifestEntry Entry(AssetId id) =>
        Manifest.Find(id) ?? throw new KeyNotFoundException($"Asset {id} is not in the manifest. Was it deleted? Re-run Forge.");

    public ManifestEntry Entry(string name) =>
        _byName.TryGetValue(name, out var e) ? e : throw new KeyNotFoundException($"Asset '{name}' is not in the manifest.");

    public Handle<Texture> LoadTexture(AssetId id)
    {
        if (_textureById.TryGetValue(id, out var existing) && _textures.Contains(existing))
            return existing;
        var entry = Expect(Entry(id), AssetKind.Texture);
        var file = TextureFile.Read(ReadBytes(entry));
        var handle = _textures.Add(Texture.Create(_device, _uploader, file, entry.Name));
        _textureById[id] = handle;
        return handle;
    }

    /// <summary>Load a sprite and the atlas pages it draws from. Loading the same sprite twice returns the same sheet.</summary>
    public SpriteSheet LoadSprite(AssetId id)
    {
        if (_spriteById.TryGetValue(id, out var existing)) return existing;
        var entry = Expect(Entry(id), AssetKind.Sprite);
        var file = SpriteFile.Read(ReadBytes(entry));
        var handles = file.Pages.Select(LoadTexture).ToList();
        var sheet = new SpriteSheet(id, entry.Name, file, handles.Select(Get).ToList(), handles);
        _spriteById[id] = sheet;
        return sheet;
    }

    /// <summary>
    /// Read a model built by Forge (CPU data: meshes, skeleton, clips). Put it on the GPU with Renderer.Models;
    /// loading the same model twice returns the same data.
    /// </summary>
    public ModelFile LoadModel(AssetId id)
    {
        if (_modelById.TryGetValue(id, out var existing)) return existing;
        var entry = Expect(Entry(id), AssetKind.Model);
        return _modelById[id] = ModelFile.Read(ReadBytes(entry));
    }

    public Texture Get(Handle<Texture> handle) => _textures.Get(handle);
    public bool TryGet(Handle<Texture> handle, out Texture texture) => _textures.TryGet(handle, out texture);

    public Maps.TileMap LoadMap(AssetId id) => new(MapFile.Read(ReadBytes(Expect(Entry(id), AssetKind.Map))));

    public ShaderFile LoadShader(string name) => ShaderFile.Read(ReadBytes(Expect(Entry(name), AssetKind.Shader)));

    private static ManifestEntry Expect(ManifestEntry e, AssetKind kind) =>
        e.Kind == kind ? e : throw new InvalidOperationException($"Asset '{e.Name}' is a {e.Kind}, not a {kind}");

    private byte[] ReadBytes(ManifestEntry entry)
    {
        var path = ResolveInside(_root, entry.File)
            ?? throw new InvalidDataException($"Manifest entry '{entry.Name}' points outside the content directory");
        return File.ReadAllBytes(path);
    }

    /// <summary>The manifest is data from disk: never let it point outside the content root.</summary>
    internal static string? ResolveInside(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative));
        var rel = Path.GetRelativePath(root, path);
        return rel == "." || rel == ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(rel) ? null : path;
    }

    public void Dispose()
    {
        foreach (var (_, tex) in _textures.Entries().ToList())
            tex.Dispose();
    }
}
