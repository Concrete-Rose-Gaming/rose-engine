using System.Text;
using Rose.Formats;
using StbTrueTypeSharp;

namespace Rose.Assets;

/// <summary>A loaded font: how wide its letters are and what they look like. Sizes are fractions of the text's size.</summary>
public sealed unsafe class Font
{
    private readonly byte[] _data; // pinned: the font reader keeps pointing into it
    private readonly StbTrueType.stbtt_fontinfo _info = new();
    private readonly float _unit;
    private readonly Dictionary<int, Glyph> _glyphs = new();
    private readonly Dictionary<(int, int), float> _kerning = new();

    /// <param name="Index">Its number in the font; 0 is the box shown for a letter the font does not have.</param>
    /// <summary>A letter of a font.</summary>
    /// <param name="Advance">How far to go on to the next letter, for text that is 1 high.</param>
    public readonly record struct Glyph(int Index, float Advance);

    /// <summary>Open a font. Throws an InvalidDataException when it cannot be read.</summary>
    /// <param name="file">The font as Forge built it.</param>
    public Font(FontFile file)
    {
        _data = GC.AllocateUninitializedArray<byte>(file.Data.Length, pinned: true);
        file.Data.CopyTo(_data, 0);
        fixed (byte* data = _data)
        {
            if (StbTrueType.stbtt_InitFont(_info, data, 0) == 0) throw new InvalidDataException("the font cannot be read");
            int ascent, descent, gap;
            StbTrueType.stbtt_GetFontVMetrics(_info, &ascent, &descent, &gap);
            _unit = StbTrueType.stbtt_ScaleForMappingEmToPixels(_info, 1);
            (Ascent, Descent, LineHeight) = (ascent * _unit, -descent * _unit, (ascent - descent + gap) * _unit);
        }
    }

    /// <summary>From the line letters stand on to the top of the tallest.</summary>
    public float Ascent { get; }
    /// <summary>From the line letters stand on down to the lowest tail.</summary>
    public float Descent { get; }
    /// <summary>From one line to the next.</summary>
    public float LineHeight { get; }

    /// <summary>The shape for a letter. One that the font lacks gets the font's sign for that.</summary>
    /// <param name="letter">The letter.</param>
    public Glyph Find(Rune letter)
    {
        if (_glyphs.TryGetValue(letter.Value, out var known)) return known;
        var index = StbTrueType.stbtt_FindGlyphIndex(_info, letter.Value);
        int advance, bearing;
        StbTrueType.stbtt_GetGlyphHMetrics(_info, index, &advance, &bearing);
        return _glyphs[letter.Value] = new Glyph(index, advance * _unit);
    }

    /// <summary>How much closer (below 0) or further apart two letters stand next to each other than on their own.</summary>
    /// <param name="left">The <see cref="Glyph.Index"/> of the first letter.</param>
    /// <param name="right">The <see cref="Glyph.Index"/> of the letter after it.</param>
    public float Kerning(int left, int right)
    {
        if (_kerning.TryGetValue((left, right), out var known)) return known;
        return _kerning[(left, right)] = StbTrueType.stbtt_GetGlyphKernAdvance(_info, left, right) * _unit;
    }

    /// <summary>
    /// A letter at a size in pixels: how much of each pixel it covers, top row first, and where its top-left corner is from
    /// the pen, y down. Null for a letter with nothing to see, like a space.
    /// </summary>
    internal (int X, int Y, int Width, int Height, byte[] Coverage)? Draw(int glyph, int pixels)
    {
        var scale = _unit * pixels;
        int x0, y0, x1, y1;
        StbTrueType.stbtt_GetGlyphBitmapBox(_info, glyph, scale, scale, &x0, &y0, &x1, &y1);
        var (width, height) = (x1 - x0, y1 - y0);
        if (width <= 0 || height <= 0) return null;
        var coverage = new byte[width * height];
        fixed (byte* p = coverage) StbTrueType.stbtt_MakeGlyphBitmap(_info, p, width, height, width, scale, scale, glyph);
        return (x0, y0, width, height, coverage);
    }
}
