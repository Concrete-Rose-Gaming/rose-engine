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
    private readonly Dictionary<AssetId, Handle<Texture>> _surfaceById = new();
    private readonly Dictionary<AssetId, SpriteSheet> _spriteById = new();
    private readonly Dictionary<AssetId, ModelFile> _modelById = new();
    private readonly Dictionary<string, ManifestEntry> _byName = new(StringComparer.Ordinal);
    private readonly string _root;
    private readonly Manifest _base;
    private string? _mounted;
    private readonly HashSet<AssetId> _mountedIds = new();

    /// <summary>Everything that can be loaded: the store's own content plus what is mounted.</summary>
    public Manifest Manifest { get; private set; }

    /// <summary>Goes up each time <see cref="Mount"/> or <see cref="Unmount"/> replaces content: anything loaded before is stale.</summary>
    public int Version { get; private set; }

    private Rose.Data.DataStore? _data;

    /// <summary>The game's data assets (<see cref="Rose.Data.DataAsset"/>), loaded on first use and shared.</summary>
    public Rose.Data.DataStore Data => _data ??= _mounted is null ? new Rose.Data.DataStore(_root, _base) : new Rose.Data.DataStore(_mounted);

    /// <summary>Open a folder of built content. Throws a FileNotFoundException when it has no manifest.</summary>
    /// <param name="device">The graphics card.</param>
    /// <param name="uploader">Takes the textures to it.</param>
    /// <param name="builtDirectory">The folder that Forge wrote.</param>
    public AssetStore(GpuDevice device, StagingUploader uploader, string builtDirectory)
    {
        _device = device;
        _uploader = uploader;
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(builtDirectory));
        var manifestPath = Path.Combine(_root, Manifest.FileName);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"No content manifest at {manifestPath}. Run Forge first (scripts/build-content.sh).", manifestPath);
        Manifest = _base = Manifest.Read(File.ReadAllBytes(manifestPath));
        foreach (var e in Manifest.Entries)
            _byName[e.Name] = e;
    }

    /// <summary>
    /// Add a second built content folder, or load it again after a build: the editor opens a project's content this way
    /// over its own, and a packaged project's player does too. Replaces the folder mounted before. Everything loaded is
    /// forgotten, so load again whatever you use; the engine's own shaders stay. Call it between frames, not from Render.
    /// </summary>
    /// <param name="builtDirectory">The folder that Forge wrote.</param>
    public void Mount(string builtDirectory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(builtDirectory));
        // Read before anything is dropped: a missing or broken manifest leaves the store as it was.
        var added = Manifest.Read(File.ReadAllBytes(Path.Combine(root, Manifest.FileName)));
        Remount(root, added);
    }

    /// <summary>Drop the mounted folder and everything loaded.</summary>
    public void Unmount() => Remount(null, null);

    private void Remount(string? root, Manifest? added)
    {
        foreach (var handle in _textureById.Values.Concat(_surfaceById.Values))
            if (_textures.Contains(handle)) Remove(handle);
        _textureById.Clear();
        _surfaceById.Clear();
        _spriteById.Clear();
        _modelById.Clear();
        _data = null;
        _byName.Clear();
        _mountedIds.Clear();
        _mounted = root;
        var all = new Manifest();
        foreach (var e in added?.Entries ?? [])
        {
            all.Entries.Add(e);
            _mountedIds.Add(e.Id);
            _byName[e.Name] = e;
        }
        foreach (var e in _base.Entries)
            if (!_mountedIds.Contains(e.Id) && _byName.TryAdd(e.Name, e)) all.Entries.Add(e);
        Manifest = all;
        Version++;
    }

    /// <summary>What the manifest says about an asset. Throws a KeyNotFoundException when it is not there.</summary>
    /// <param name="id">The id of the asset.</param>
    public ManifestEntry Entry(AssetId id) =>
        Manifest.Find(id) ?? throw new KeyNotFoundException($"Asset {id} is not in the manifest. Was it deleted? Re-run Forge.");

    /// <summary>What the manifest says about an asset. Throws a KeyNotFoundException when it is not there.</summary>
    /// <param name="name">Its name, such as <c>Game/player</c>.</param>
    public ManifestEntry Entry(string name) =>
        _byName.TryGetValue(name, out var e) ? e : throw new KeyNotFoundException($"Asset '{name}' is not in the manifest.");

    /// <summary>Load a picture for sprites. Loading the same one twice returns the same handle.</summary>
    /// <param name="id">The id of a texture in the content.</param>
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

    /// <summary>A texture for a <see cref="Render.Surface"/>: with smaller copies for far away, and its colours not yet multiplied by how solid they are.</summary>
    /// <param name="id">The id of a texture in the content.</param>
    public Handle<Texture> LoadSurface(AssetId id)
    {
        if (_surfaceById.TryGetValue(id, out var existing) && _textures.Contains(existing)) return existing;
        var entry = Expect(Entry(id), AssetKind.Texture);
        var file = TextureFile.Read(ReadBytes(entry));
        var pixels = file.Mips[0];
        if (file.Format == TexturePixelFormat.Rgba8Premultiplied)
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 3] is > 0 and < 255 and var solid)
                    for (var c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, (pixels[i + c] * 255 + solid / 2) / solid);
        file = ModelImage.FromRgba(file.Width, file.Height, pixels).Decode(entry.Name);
        return _surfaceById[id] = _textures.Add(Texture.Create(_device, _uploader, file, entry.Name, forSprites: false));
    }

    /// <summary>Load a sprite and the atlas pages it draws from. Loading the same sprite twice returns the same sheet.</summary>
    /// <param name="id">The id of a sprite in the content.</param>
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
    /// <param name="id">The id of a model in the content.</param>
    public ModelFile LoadModel(AssetId id)
    {
        if (_modelById.TryGetValue(id, out var existing)) return existing;
        var entry = Expect(Entry(id), AssetKind.Model);
        return _modelById[id] = ModelFile.Read(ReadBytes(entry));
    }

    /// <summary>Read a sound built by Forge. <see cref="Audio"/> does this, and keeps what it loaded: play sounds by id there.</summary>
    /// <param name="id">The id of a sound in the content.</param>
    public SoundFile LoadSound(AssetId id) => SoundFile.Read(ReadBytes(Expect(Entry(id), AssetKind.Sound)));

    /// <summary>Read a font built by Forge. <see cref="Render.TextPainter"/> does this, and keeps what it loaded: write text by font id there.</summary>
    /// <param name="id">The id of a font in the content.</param>
    public FontFile LoadFont(AssetId id) => FontFile.Read(ReadBytes(Expect(Entry(id), AssetKind.Font)));

    /// <summary>Let the sprite batches draw a texture made at run time. Whoever adds it removes it.</summary>
    internal Handle<Texture> Add(Texture texture) => _textures.Add(texture);
    internal void Remove(Handle<Texture> handle)
    {
        var texture = _textures.Remove(handle);
        _uploader.Forget(texture.Handle);
        _removed.Add(texture);
    }

    // The frame being made may have them in it already, as a picture in a panel.
    private readonly List<Texture> _removed = new();

    /// <summary>Free the textures that were removed. The renderer does this when a frame is over.</summary>
    internal void FreeRemoved()
    {
        foreach (var texture in _removed) texture.Dispose();
        _removed.Clear();
    }

    private Handle<Texture> _white;

    /// <summary>One white pixel, for drawing plain coloured rectangles with the sprite batch.</summary>
    public Handle<Texture> White => _white.IsValid ? _white : _white = _textures.Add(Texture.Create(_device, _uploader,
        new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 1, Height = 1, Mips = [[255, 255, 255, 255]] }, "white"));

    private Handle<Texture> _dot;

    /// <summary>A white dot that is soft towards its edge, for glows, smoke and sparks without a picture of their own.</summary>
    public Handle<Texture> Dot
    {
        get
        {
            if (_dot.IsValid) return _dot;
            const int size = 64;
            var pixels = new byte[size * size * 4];
            for (var i = 0; i < size * size; i++)
            {
                var away = new System.Numerics.Vector2(i % size - (size - 1) / 2f, i / size - (size - 1) / 2f).Length() / (size / 2f);
                var solid = Math.Clamp(1 - away, 0, 1);
                pixels.AsSpan(i * 4, 4).Fill((byte)MathF.Round(solid * solid * (3 - 2 * solid) * 255));
            }
            return _dot = _textures.Add(Texture.Create(_device, _uploader, new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = size, Height = size, Mips = [pixels] }, "dot", smooth: true));
        }
    }

    /// <summary>The texture that a handle stands for. Throws when it is gone.</summary>
    /// <param name="handle">What a Load method gave.</param>
    public Texture Get(Handle<Texture> handle) => _textures.Get(handle);
    /// <summary>The texture that a handle stands for, without an error when it is gone.</summary>
    /// <param name="handle">What a Load method gave.</param>
    /// <param name="texture">The texture, when the result is true.</param>
    /// <returns>False when the handle is stale or invalid.</returns>
    public bool TryGet(Handle<Texture> handle, out Texture texture) => _textures.TryGet(handle, out texture);

    /// <summary>Read a map to walk on. Each call makes a new one.</summary>
    /// <param name="id">The id of a map in the content.</param>
    public Maps.TileMap LoadMap(AssetId id) => new(MapFile.Read(ReadBytes(Expect(Entry(id), AssetKind.Map))));

    /// <summary>Read a shader. Each call reads it again.</summary>
    /// <param name="name">Its name, such as <c>Engine/Shaders/sprite.vert</c>.</param>
    public ShaderFile LoadShader(string name) => ShaderFile.Read(ReadBytes(Expect(Entry(name), AssetKind.Shader)));

    private static ManifestEntry Expect(ManifestEntry e, AssetKind kind) =>
        e.Kind == kind ? e : throw new InvalidOperationException($"Asset '{e.Name}' is a {e.Kind}, not a {kind}");

    private byte[] ReadBytes(ManifestEntry entry)
    {
        var path = ResolveInside(_mountedIds.Contains(entry.Id) ? _mounted! : _root, entry.File)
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

    /// <summary>Free every texture. The engine does this at the end.</summary>
    public void Dispose()
    {
        FreeRemoved();
        foreach (var (_, tex) in _textures.Entries().ToList())
            tex.Dispose();
    }
}
