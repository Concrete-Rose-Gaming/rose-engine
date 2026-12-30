using System.Numerics;
using Rose.Formats;
using Rose.Gpu;

namespace Rose.Assets;

/// <summary>
/// A loaded sprite: its frames resolved to atlas page textures and UV rectangles, ready for
/// <see cref="Render.SpriteBatch"/>. Frames are trimmed in the atlas; <see cref="DrawFrame"/> knows where
/// each one sits on the untrimmed canvas, so the pivot never wobbles as frames change size.
/// </summary>
public sealed class SpriteSheet
{
    /// <summary>A frame, ready to draw.</summary>
    /// <param name="Texture">The picture it is in.</param>
    /// <param name="Uv">Its place there: left, top, width and height, from 0 to 1.</param>
    /// <param name="Size">Its size in pixels, without the empty edges.</param>
    /// <param name="Offset">How far its top left corner is from that of the whole frame, in pixels, +y down.</param>
    /// <param name="DurationMs">How long it is shown, in thousandths of a second.</param>
    public readonly record struct DrawFrame(Handle<Texture> Texture, Vector4 Uv, Vector2 Size, Vector2 Offset, int DurationMs)
    {
        /// <summary>Nothing of it can be seen, so there is nothing to draw.</summary>
        public bool IsEmpty => !Texture.IsValid;
    }

    private readonly DrawFrame[] _drawFrames;
    private readonly Dictionary<string, SpriteTag> _tags = new(StringComparer.Ordinal);

    /// <summary>What the sprite is called in the content.</summary>
    public string Name { get; }
    /// <summary>The id of the sprite in the content.</summary>
    public AssetId Id { get; }
    /// <summary>Untrimmed frame size in pixels.</summary>
    public Vector2 CanvasSize { get; }
    /// <summary>Pivot as a fraction of the canvas, y down.</summary>
    public Vector2 Pivot { get; }
    /// <summary>The compiled frame list (atlas rectangles and durations), for <see cref="SpriteAnimation"/>.</summary>
    public IReadOnlyList<SpriteFrame> Frames { get; }
    /// <summary>Its named animations.</summary>
    public IReadOnlyList<SpriteTag> Tags { get; }
    /// <summary>What plays when a sprite has no tag: every frame, forward, looping.</summary>
    public SpriteTag WholeAnimation { get; }

    internal SpriteSheet(AssetId id, string name, SpriteFile file, IReadOnlyList<Texture> pageTextures, IReadOnlyList<Handle<Texture>> pageHandles)
    {
        Id = id;
        Name = name;
        CanvasSize = new Vector2(file.CanvasWidth, file.CanvasHeight);
        Pivot = new Vector2(file.PivotX, file.PivotY);
        Frames = file.Frames;
        Tags = file.Tags;
        WholeAnimation = SpriteAnimation.WholeSprite(file.Frames.Count);
        foreach (var t in file.Tags) _tags.TryAdd(t.Name, t); // first tag wins, as in Aseprite's own lookup
        _drawFrames = new DrawFrame[file.Frames.Count];
        for (var i = 0; i < _drawFrames.Length; i++)
        {
            var f = file.Frames[i];
            if (f.IsEmpty) { _drawFrames[i] = new DrawFrame(default, default, Vector2.Zero, Vector2.Zero, f.DurationMs); continue; }
            var page = pageTextures[f.Page];
            if (f.X + f.Width > page.Width || f.Y + f.Height > page.Height)
                throw new InvalidDataException($"Sprite '{name}' frame {i} lies outside its {page.Width}x{page.Height} atlas page");
            var uv = new Vector4((float)f.X / page.Width, (float)f.Y / page.Height, (float)f.Width / page.Width, (float)f.Height / page.Height);
            _drawFrames[i] = new DrawFrame(pageHandles[f.Page], uv, new Vector2(f.Width, f.Height), new Vector2(f.OffsetX, f.OffsetY), f.DurationMs);
        }
    }

    /// <summary>How many frames it has.</summary>
    public int FrameCount => _drawFrames.Length;

    /// <summary>A frame, ready to draw.</summary>
    /// <param name="index">Which one, from 0.</param>
    public DrawFrame Frame(int index) => _drawFrames[index];

    /// <summary>The tag with this name, or null.</summary>
    /// <param name="name">The name of the tag.</param>
    public SpriteTag? FindTag(string name) => _tags.GetValueOrDefault(name);

    /// <summary>The tag with this name; throws with the available names if it is missing.</summary>
    /// <param name="name">The name of the tag.</param>
    public SpriteTag Tag(string name) => FindTag(name)
        ?? throw new KeyNotFoundException($"Sprite '{Name}' has no tag '{name}' (it has: {(Tags.Count == 0 ? "none" : string.Join(", ", Tags.Select(t => t.Name)))})");

    /// <summary>Which frame of <paramref name="tag"/> (or the whole sprite) shows <paramref name="seconds"/> after it started.</summary>
    /// <param name="tag">The tag, or null for the whole sprite.</param>
    /// <param name="seconds">The time since it started.</param>
    public int FrameAt(SpriteTag? tag, double seconds) => SpriteAnimation.FrameAt(Frames, tag ?? WholeAnimation, seconds);
}
