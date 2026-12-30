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
    /// <summary>Where its <see cref="Origin"/> is in the world.</summary>
    public Vector3 Position;
    /// <summary>How far it is turned, in radians.</summary>
    public float Rotation;
    /// <summary>How big it is, in world units.</summary>
    public Vector2 Size;
    /// <summary>The point that it is placed and turned by, as a part of its size: (0.5, 0.5) is the middle.</summary>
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
    /// <summary>The whole of a texture.</summary>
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

    /// <summary>Sprites that are drawn in one call.</summary>
    /// <param name="Texture">The picture that they share.</param>
    /// <param name="First">The first of them in <see cref="Instances"/>.</param>
    /// <param name="Count">How many.</param>
    public readonly record struct Batch(Handle<Texture> Texture, int First, int Count);

    /// <summary>How many sprites there are.</summary>
    public int Count => _count;
    /// <summary>The sprites in groups that are each drawn in one call.</summary>
    public IReadOnlyList<Batch> Batches => _batches;
    /// <summary>The sprites in the order they are drawn in.</summary>
    public ReadOnlySpan<SpriteInstance> Instances => _sorted.AsSpan(0, _count);

    /// <summary>Forget all sprites, for the next frame.</summary>
    public void Clear()
    {
        _count = 0;
        _batches.Clear();
    }

    /// <summary>Draw a sprite. <paramref name="origin"/> is the pivot in 0..1 of the sprite's size (0.5,0.5 = centre).</summary>
    /// <param name="texture">The picture.</param>
    /// <param name="position">Where its origin goes. A higher z is further back.</param>
    /// <param name="size">How big it is, in world units.</param>
    /// <param name="uv">Which part of the picture: left, top, width and height, from 0 to 1. Null is all of it.</param>
    /// <param name="color">Multiplies its colours. Null leaves them as they are.</param>
    /// <param name="rotation">How far it is turned, in radians.</param>
    /// <param name="origin">Null is the middle.</param>
    /// <param name="layer">Higher layers are drawn over lower ones.</param>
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

    /// <summary>Draw a whole picture around its middle.</summary>
    /// <param name="texture">The picture.</param>
    /// <param name="position">Where its middle goes.</param>
    /// <param name="size">How big it is, in world units.</param>
    /// <param name="color">Multiplies its colours. Null leaves them as they are.</param>
    /// <param name="rotation">How far it is turned, in radians.</param>
    /// <param name="layer">Higher layers are drawn over lower ones.</param>
    public void Draw(Handle<Texture> texture, Vector2 position, Vector2 size, Vector4? color = null, float rotation = 0f, int layer = 0) =>
        Draw(texture, new Vector3(position, 0f), size, null, color, rotation, null, layer);

    /// <summary>
    /// Draw one frame of a sprite sheet with its pivot at <paramref name="position"/>. <paramref name="scale"/>
    /// multiplies the sprite's pixel size; <paramref name="flipX"/> mirrors it around the pivot. Empty frames draw nothing.
    /// </summary>
    /// <param name="sheet">The sprite.</param>
    /// <param name="frame">Which frame, from 0.</param>
    /// <param name="position">Where its pivot goes. A higher z is further back.</param>
    /// <param name="scale">World units for one pixel of the sprite.</param>
    /// <param name="color">Multiplies its colours. Null leaves them as they are.</param>
    /// <param name="rotation">How far it is turned, in radians.</param>
    /// <param name="layer">Higher layers are drawn over lower ones.</param>
    /// <param name="flipX">Swap left and right.</param>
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
