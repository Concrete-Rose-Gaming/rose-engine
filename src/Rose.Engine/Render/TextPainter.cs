using System.Numerics;
using Rose.Assets;
using Rose.Gpu;

namespace Rose.Render;

/// <summary>How text looks. <c>new TextStyle(24)</c> is white text 24 units high in the engine's own font.</summary>
/// <param name="Size">The height of a line of letters, in units of what it is drawn into: pixels on the screen.</param>
public readonly record struct TextStyle(float Size)
{
    /// <summary>A font in the content. Empty is the engine's own, Noto Sans, which also fills in letters another font lacks.</summary>
    public AssetId Font { get; init; }
    /// <summary>Red, green, blue and how solid it is, each 0 to 1.</summary>
    public Vector4 Color { get; init; } = Vector4.One;
    /// <summary>How several lines stand to each other.</summary>
    public TextAlign Align { get; init; }
    /// <summary>The widest a line may be before it goes on in the next. 0 never breaks a line by itself.</summary>
    public float Wrap { get; init; }
    /// <summary>1 is the font's own distance between lines.</summary>
    public float LineSpacing { get; init; } = 1;
}

/// <summary>
/// Writes text with the sprite batches. Each letter is drawn once at the size it shows at and kept in a texture, so text is
/// sharp at every size and costs no more than small sprites. Languages whose letters join or change shape with their
/// neighbours (Arabic, Hindi) and right-to-left ones are not laid out properly.
/// </summary>
public sealed class TextPainter
{
    private const int PageSize = 1024;
    private const int MaxPages = 8; // 32 MB
    private const int MaxPixels = 256;
    private const string DefaultFont = "Engine/Fonts/default";

    private readonly GpuDevice _device;
    private readonly AssetStore _assets;
    private readonly StagingUploader _uploader;
    private readonly Dictionary<AssetId, Font> _fonts = new();
    private Font? _default;
    private int _version;

    private readonly record struct Cell(int Page, int X, int Y, int Width, int Height, Vector2 Offset);
    private readonly Dictionary<(Font Font, int Glyph, int Pixels), Cell?> _cells = new();
    private readonly List<Handle<Texture>> _pages = new();
    private int _x, _y, _rowHeight;
    private readonly TextLayout _layout = new();

    internal TextPainter(GpuDevice device, AssetStore assets, StagingUploader uploader) => (_device, _assets, _uploader, _version) = (device, assets, uploader, assets.Version);

    /// <summary>How much room text takes, in the units of its size.</summary>
    /// <param name="text">The text, which may have several lines.</param>
    /// <param name="style">Its size, font and so on.</param>
    public Vector2 Measure(ReadOnlySpan<char> text, in TextStyle style)
    {
        if (!Arrange(text, style)) return default;
        return _layout.Size;
    }

    /// <summary>
    /// Write on the screen, or into the world when <paramref name="batch"/> is <see cref="Renderer.Sprites"/>.
    /// </summary>
    /// <param name="position">Where the text's box is placed.</param>
    /// <param name="anchor">The point of the box that goes there: (0, 1) is its top-left corner, (0.5, 0.5) its middle, (0, 0) bottom-left.</param>
    /// <param name="layer">Put text on a higher layer than what is behind it: within a layer the order is not promised.</param>
    /// <param name="pixelsPerUnit">How big a unit is on the screen: the camera's zoom, for text in the world.</param>
    /// <param name="scale">Stretches the finished text.</param>
    /// <param name="batch">What to write into.</param>
    /// <param name="text">The text, which may have several lines.</param>
    /// <param name="style">Its size, font and so on.</param>
    /// <param name="rotation">How far it is turned, in radians.</param>
    public void Draw(SpriteBatch batch, ReadOnlySpan<char> text, Vector3 position, in TextStyle style, Vector2? anchor = null, int layer = 0,
        float rotation = 0, float pixelsPerUnit = 1, Vector2? scale = null)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var stretch = scale ?? Vector2.One;
        var shown = style.Size * MathF.Abs(stretch.Y) * pixelsPerUnit;
        // Too small to see, or not a number.
        if (!(shown >= 1) || !float.IsFinite(shown) || !(style.Color.W > 0) || !Arrange(text, style)) return;
        var pixels = Pixels(shown);
        var unit = style.Size / pixels; // how big a pixel of the drawn letters is
        var corner = new Vector2(0, 1) - (anchor ?? new Vector2(0.5f));
        corner *= _layout.Size;
        var color = new Vector4(new Vector3(style.Color.X, style.Color.Y, style.Color.Z) * style.Color.W, style.Color.W);
        var (sin, cos) = MathF.SinCos(rotation);
        // Letters drawn at just the size they show at are sharpest when their pixels fall on the screen's.
        var exact = rotation == 0 && stretch == Vector2.One && pixelsPerUnit == 1 && pixels == shown;
        foreach (var letter in _layout.Letters)
        {
            if (letter.Space || Find(letter.Font, letter.Glyph, pixels) is not { } cell) continue;
            var size = new Vector2(cell.Width, cell.Height) * unit;
            var pen = corner + new Vector2(letter.X, -letter.Baseline);
            if (exact) pen = new Vector2(MathF.Round(position.X + pen.X) - position.X, MathF.Round(position.Y + pen.Y) - position.Y);
            var middle = (pen + new Vector2(cell.Offset.X, -cell.Offset.Y) * unit + new Vector2(size.X, -size.Y) * 0.5f) * stretch;
            var at = new Vector3(position.X + middle.X * cos - middle.Y * sin, position.Y + middle.X * sin + middle.Y * cos, position.Z);
            batch.Draw(_pages[cell.Page], at, size * stretch, new Vector4(cell.X, cell.Y, cell.Width, cell.Height) / PageSize, color, rotation, null, layer);
        }
    }

    /// <summary>Write on the screen, or into the world, straight and as it is.</summary>
    /// <param name="batch">What to write into: <see cref="Renderer.Ui"/> or <see cref="Renderer.Sprites"/>.</param>
    /// <param name="text">The text, which may have several lines.</param>
    /// <param name="position">Where the text's box is placed.</param>
    /// <param name="style">Its size, font and so on.</param>
    /// <param name="anchor">The point of the box that goes there: (0, 1) is its top-left corner, (0.5, 0.5) its middle, (0, 0) bottom-left.</param>
    /// <param name="layer">Put text on a higher layer than what is behind it.</param>
    public void Draw(SpriteBatch batch, ReadOnlySpan<char> text, Vector2 position, in TextStyle style, Vector2? anchor = null, int layer = 0) =>
        Draw(batch, text, new Vector3(position, 0), style, anchor, layer);

    /// <summary>The sizes letters are drawn at: every whole one while small, then fewer, so a slow zoom does not fill memory.</summary>
    internal static int Pixels(float shown) => shown <= 48 ? (int)MathF.Ceiling(shown) : Math.Min(MaxPixels, ((int)MathF.Ceiling(shown) + 7) / 8 * 8);

    private bool Arrange(ReadOnlySpan<char> text, in TextStyle style)
    {
        if (text.IsEmpty || !(style.Size > 0)) return false;
        if (Load(style.Font) is not { } font) return false;
        _layout.Arrange(text, font, _default ?? font, style.Size, style.Align, style.Wrap, style.LineSpacing);
        return true;
    }

    private Font? Load(AssetId id)
    {
        if (_version != _assets.Version)
        {
            // Content was built again. The letters go with their fonts, once this frame is drawn.
            (_version, _default, _stale) = (_assets.Version, null, true);
            _fonts.Clear();
        }
        if (_default is null)
        {
            var own = _assets.Entry(DefaultFont); // the engine's own content: not having it is an error
            _default = new Font(_assets.LoadFont(own.Id));
        }
        if (id == default) return _default;
        if (_fonts.TryGetValue(id, out var known)) return known;
        try { return _fonts[id] = new Font(_assets.LoadFont(id)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.Warn($"Font {id} cannot be used, so its text is in the engine's own: {ex.Message}");
            return _fonts[id] = _default;
        }
    }

    private bool _stale;

    private Cell? Find(Font font, int glyph, int pixels)
    {
        if (_cells.TryGetValue((font, glyph, pixels), out var known)) return known;
        Cell? cell = null;
        if (font.Draw(glyph, pixels) is { } drawn && drawn.Width + 2 <= PageSize && drawn.Height + 2 <= PageSize)
        {
            // An empty pixel all around, so its edge fades and its neighbours never show.
            var (w, h) = (drawn.Width + 2, drawn.Height + 2);
            if (_pages.Count == 0 || _x + w > PageSize) (_x, _y, _rowHeight) = (0, _y + _rowHeight, 0);
            if (_pages.Count == 0 || _y + h > PageSize)
            {
                _pages.Add(_assets.Add(Texture.CreateEmpty(_device, PageSize, PageSize, $"letters {_pages.Count}", smooth: true)));
                (_x, _y, _rowHeight) = (0, 0, 0);
            }
            var rgba = new byte[w * h * 4];
            for (var y = 0; y < drawn.Height; y++)
                for (var x = 0; x < drawn.Width; x++)
                    rgba.AsSpan(((y + 1) * w + x + 1) * 4, 4).Fill(drawn.Coverage[y * drawn.Width + x]); // white, premultiplied
            _uploader.UploadTexture(_assets.Get(_pages[^1]).Handle, 0, (uint)w, (uint)h, rgba, (uint)_x, (uint)_y);
            cell = new Cell(_pages.Count - 1, _x, _y, w, h, new Vector2(drawn.X - 1, drawn.Y - 1));
            _x += w;
            _rowHeight = Math.Max(_rowHeight, h);
        }
        return _cells[(font, glyph, pixels)] = cell;
    }

    /// <summary>After a frame: start over when the letters have come to take too much memory. Those still in use are drawn again.</summary>
    internal void Trim()
    {
        if (_pages.Count < MaxPages && !_stale) return;
        _stale = false;
        foreach (var page in _pages)
        {
            _uploader.Forget(_assets.Get(page).Handle);
            _assets.Remove(page);
        }
        _pages.Clear();
        _cells.Clear();
        (_x, _y, _rowHeight) = (0, 0, 0);
    }
}
