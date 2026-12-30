using System.Numerics;
using System.Text;
using Rose.Assets;

namespace Rose.Render;

/// <summary>How lines of text stand to each other.</summary>
public enum TextAlign
{
    /// <summary>They begin at the same place.</summary>
    Left,
    /// <summary>Their middles are at the same place.</summary>
    Center,
    /// <summary>They end at the same place.</summary>
    Right,
}

/// <summary>
/// Where each letter of a text goes. Units are whatever the size is in; x runs right from the left edge of the text's box
/// and y down from its top. Letters a font does not have come from the spare font.
/// </summary>
internal sealed class TextLayout
{
    /// <param name="X">Where the pen is, not the letter's own edge.</param>
    public record struct Letter(Font Font, int Glyph, float X, float Baseline, float End, bool Space);

    private readonly List<Letter> _letters = new();
    private readonly List<(int From, int To, float Width)> _lines = new();

    public IReadOnlyList<Letter> Letters => _letters;
    public int Lines => _lines.Count;
    public Vector2 Size { get; private set; }

    /// <param name="wrap">The widest a line may be, or 0 for as wide as it gets. Lines break between words, or inside one that does not fit alone.</param>
    public void Arrange(ReadOnlySpan<char> text, Font font, Font spare, float size, TextAlign align, float wrap, float lineSpacing)
    {
        _letters.Clear();
        _lines.Clear();
        var (x, line, word) = (0f, 0, 0); // the pen, and the letters this line and this word start with
        Font? lastFont = null;
        var lastGlyph = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\r') continue;
            if (rune.Value == '\n')
            {
                EndLine(_letters.Count);
                (x, line, word, lastFont) = (0, _letters.Count, _letters.Count, null);
                continue;
            }
            var tab = rune.Value == '\t';
            var letter = tab ? new Rune(' ') : rune;
            var used = font;
            var glyph = font.Find(letter);
            if (glyph.Index == 0 && spare != font && spare.Find(letter) is { Index: not 0 } other) (used, glyph) = (spare, other);
            if (lastFont == used) x += used.Kerning(lastGlyph, glyph.Index) * size;
            var space = Rune.IsWhiteSpace(letter) && letter.Value != 0xA0;
            var end = x + glyph.Advance * size * (tab ? 4 : 1);
            if (wrap > 0 && end > wrap && !space && _letters.Count > line)
            {
                var from = word > line ? word : _letters.Count;
                var back = from < _letters.Count ? _letters[from].X : x;
                EndLine(from);
                for (var i = from; i < _letters.Count; i++) _letters[i] = _letters[i] with { X = _letters[i].X - back, End = _letters[i].End - back };
                (x, end, line, word) = (x - back, end - back, from, from);
            }
            _letters.Add(new Letter(used, glyph.Index, x, 0, end, space));
            if (space) word = _letters.Count;
            (x, lastFont, lastGlyph) = (end, used, glyph.Index);
        }
        EndLine(_letters.Count);

        var width = wrap > 0 ? wrap : _lines.Max(l => l.Width);
        var step = font.LineHeight * size * lineSpacing;
        for (var n = 0; n < _lines.Count; n++)
        {
            var shift = align switch { TextAlign.Center => 0.5f, TextAlign.Right => 1f, _ => 0f } * (width - _lines[n].Width);
            // The font's own gap between lines is shared above and below, so one line sits in the middle of its box.
            var baseline = (font.LineHeight - font.Descent + font.Ascent) * 0.5f * size + step * n;
            for (var i = _lines[n].From; i < _lines[n].To; i++) _letters[i] = _letters[i] with { X = _letters[i].X + shift, End = _letters[i].End + shift, Baseline = baseline };
        }
        Size = new Vector2(width, font.LineHeight * size + step * (_lines.Count - 1));

        void EndLine(int to)
        {
            var last = to;
            while (last > line && _letters[last - 1].Space) last--; // spaces at the end take no room
            _lines.Add((line, to, last > line ? _letters[last - 1].End : 0));
        }
    }
}
