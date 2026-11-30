using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Gpu;

namespace Rose.Render;

/// <summary>
/// Per-sprite data read by the vertex shader from a storage buffer. 64 bytes, std430-compatible:
/// keep in sync with SpriteInstance in sprite.vert.hlsl.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SpriteInstance
{
    public Vector3 Position;
    public float Rotation;
    public Vector2 Size;
    public Vector2 Origin;
    /// <summary>UV rectangle: x, y of the top-left corner, then width, height (0..1 texture space).</summary>
    public Vector4 Uv;
    /// <summary>Tint, premultiplied alpha.</summary>
    public Vector4 Color;
}

/// <summary>
/// Collects sprite draws for a frame, sorts them (layer, then z far-to-near, then texture) and splits
/// them into batches that break only when the texture changes. Drawn as instanced quads.
/// </summary>
public sealed class SpriteBatch
{
    public static readonly Vector4 FullUv = new(0, 0, 1, 1);

    private Entry[] _entries = new Entry[256];
    private int _count;
    private SpriteInstance[] _sorted = new SpriteInstance[256];
    private readonly List<Batch> _batches = new();

    private struct Entry
    {
        public int Layer;
        public int Order;
        public Handle<Texture> Texture;
        public SpriteInstance Instance;
    }

    public readonly record struct Batch(Handle<Texture> Texture, int First, int Count);

    public int Count => _count;
    public IReadOnlyList<Batch> Batches => _batches;
    public ReadOnlySpan<SpriteInstance> Instances => _sorted.AsSpan(0, _count);

    public void Clear()
    {
        _count = 0;
        _batches.Clear();
    }

    /// <summary>Draw a sprite. <paramref name="origin"/> is the pivot in 0..1 of the sprite's size (0.5,0.5 = centre).</summary>
    public void Draw(Handle<Texture> texture, Vector3 position, Vector2 size, Vector4? uv = null, Vector4? color = null,
        float rotation = 0f, Vector2? origin = null, int layer = 0)
    {
        if (!texture.IsValid) throw new ArgumentException("Invalid texture handle", nameof(texture));
        if (_count == _entries.Length) Array.Resize(ref _entries, _entries.Length * 2);
        _entries[_count] = new Entry
        {
            Layer = layer,
            Order = _count,
            Texture = texture,
            Instance = new SpriteInstance
            {
                Position = position,
                Rotation = rotation,
                Size = size,
                Origin = origin ?? new Vector2(0.5f),
                Uv = uv ?? FullUv,
                Color = color ?? Vector4.One,
            },
        };
        _count++;
    }

    public void Draw(Handle<Texture> texture, Vector2 position, Vector2 size, Vector4? color = null, float rotation = 0f, int layer = 0) =>
        Draw(texture, new Vector3(position, 0f), size, null, color, rotation, null, layer);

    /// <summary>
    /// Draw one frame of a sprite sheet with its pivot at <paramref name="position"/>. <paramref name="scale"/>
    /// multiplies the sprite's pixel size; <paramref name="flipX"/> mirrors it around the pivot. Empty frames draw nothing.
    /// </summary>
    public void Draw(Rose.Assets.SpriteSheet sheet, int frame, Vector3 position, float scale = 1f, Vector4? color = null,
        float rotation = 0f, int layer = 0, bool flipX = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var f = sheet.Frame(frame);
        if (f.IsEmpty) return;
        // Pivot in the frame's own pixels (y down), then flipped to the quad's y-up origin.
        var pivot = sheet.Pivot * sheet.CanvasSize - f.Offset;
        var origin = new Vector2(pivot.X / f.Size.X, 1f - pivot.Y / f.Size.Y);
        var size = f.Size * scale;
        if (flipX) size.X = -size.X;
        Draw(f.Texture, position, size, f.Uv, color, rotation, origin, layer);
    }

    /// <summary>Sort and split into batches. Called by the renderer once per frame.</summary>
    public void Build()
    {
        _batches.Clear();
        if (_count == 0) return;
        Array.Sort(_entries, 0, _count, EntryComparer.Instance);
        if (_sorted.Length < _count) Array.Resize(ref _sorted, Math.Max(_count, _sorted.Length * 2));

        var start = 0;
        for (var i = 0; i < _count; i++)
        {
            _sorted[i] = _entries[i].Instance;
            if (i > 0 && _entries[i].Texture != _entries[i - 1].Texture)
            {
                _batches.Add(new Batch(_entries[start].Texture, start, i - start));
                start = i;
            }
        }
        _batches.Add(new Batch(_entries[start].Texture, start, _count - start));
    }

    private sealed class EntryComparer : IComparer<Entry>
    {
        public static readonly EntryComparer Instance = new();
        public int Compare(Entry a, Entry b)
        {
            var c = a.Layer.CompareTo(b.Layer);
            if (c != 0) return c;
            // Left-handed: larger z is further away, so draw it first for correct alpha blending.
            c = b.Instance.Position.Z.CompareTo(a.Instance.Position.Z);
            if (c != 0) return c;
            c = a.Texture.Index.CompareTo(b.Texture.Index);
            if (c != 0) return c;
            return a.Order.CompareTo(b.Order); // stable: submission order breaks ties
        }
    }
}
