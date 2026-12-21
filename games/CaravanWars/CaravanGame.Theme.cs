using System.Numerics;
using Rose;
using Rose.Gpu;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// The look of the interface: steel-grey banners with pointed rows, round badges in the flag's red and blue, and
/// tooltips that explain a term when you hover it, with terms inside them that explain themselves in turn.
/// </summary>
public sealed partial class CaravanGame
{
    private Handle<Texture> _icons;

    /// <summary>A darker band inside a banner, and the type for headings and numbers.</summary>
    private static readonly Vector4 Band = new(0.745f, 0.776f, 0.812f, 1f);

    private void DrawIcon(Renderer renderer, Icon icon, Vector2 topLeft, Vector2 size, Vector4 tint, int layer = 1)
    {
        var i = (int)icon;
        var source = new Vector2(i % IconAtlas.Columns * IconAtlas.Cell, i / IconAtlas.Columns * IconAtlas.Cell);
        var uv = new Vector4(source.X / IconAtlas.Width, source.Y / IconAtlas.Height, (float)IconAtlas.Cell / IconAtlas.Width, (float)IconAtlas.Cell / IconAtlas.Height);
        var premultiplied = new Vector4(new Vector3(tint.X, tint.Y, tint.Z) * tint.W, tint.W);
        renderer.Ui.Draw(_icons, new Vector3(topLeft.X, renderer.Viewport.Height - topLeft.Y - size.Y, 0), size, uv, premultiplied, origin: Vector2.Zero, layer: layer);
    }

    private void DrawIcon(Renderer renderer, Icon icon, Vector2 topLeft, float size, int layer = 1) => DrawIcon(renderer, icon, topLeft, new Vector2(size), Vector4.One, layer);

    /// <summary>A rounded bar: half discs at both ends.</summary>
    private void Pill(Renderer renderer, Vector2 corner, Vector2 size, Vector4 color, int layer = 0)
    {
        var r = size.Y / 2;
        DrawIcon(renderer, Icon.CapLeft, corner, new Vector2(r, size.Y), color, layer);
        HudFont.Panel(renderer, _font, corner + new Vector2(r, 0), new Vector2(size.X - 2 * r, size.Y), color, layer);
        DrawIcon(renderer, Icon.CapRight, corner + new Vector2(size.X - r, 0), new Vector2(r, size.Y), color, layer);
    }

    /// <summary>A row with pointed ends, as in the menus.</summary>
    private void PointedRow(Renderer renderer, Vector2 corner, Vector2 size, Vector4 color, int layer = 1)
    {
        var tip = MathF.Round(size.Y * 0.32f);
        DrawIcon(renderer, Icon.PointLeft, corner, new Vector2(tip * 64 / 18f, size.Y), color, layer);
        DrawIcon(renderer, Icon.PointRight, corner + new Vector2(size.X - tip * 64 / 18f, 0), new Vector2(tip * 64 / 18f, size.Y), color, layer);
        HudFont.Panel(renderer, _font, corner + new Vector2(tip, 0), new Vector2(size.X - 2 * tip, size.Y), color, layer);
    }

    /// <summary>A round badge in the flag's colours: red ring, blue disc, the picture inside.</summary>
    private void Badge(Renderer renderer, Vector2 centre, float radius, Icon icon, bool on, bool hot, int layer = 1)
    {
        var corner = centre - new Vector2(radius);
        var ring = on ? new Vector4(1, 1, 1, 1) : hot ? new Vector4(Rust.X * 1.2f, Rust.Y * 1.2f, Rust.Z * 1.2f, 1) : Rust;
        DrawIcon(renderer, Icon.Disc, corner, new Vector2(radius * 2), ring, layer);
        DrawIcon(renderer, Icon.Disc, corner + new Vector2(radius * 0.2f), new Vector2(radius * 1.6f), on ? Rust : FlagBlue, layer);
        DrawIcon(renderer, icon, corner + new Vector2(radius * 0.38f), new Vector2(radius * 1.24f), Vector4.One, layer + 1);
    }

    /// <summary>A banner: a panel with a pointed bottom and its title in big capitals. Returns where the content starts.</summary>
    private float Banner(Renderer renderer, Vector2 corner, Vector2 size, string? title, int layer = 0)
    {
        var notch = MathF.Min(28, size.X * 0.08f);
        Block(renderer, corner, size);
        _blocks.Add((corner + new Vector2(0, size.Y), new Vector2(size.X, notch)));
        DrawIcon(renderer, Icon.Notch, corner + new Vector2(0, size.Y), new Vector2(size.X, notch * 64 / 40f), PanelColor, layer);
        if (title is null) return corner.Y + 14;
        var big = HudFont.Display26;
        var text = title.ToUpperInvariant();
        big.Draw(renderer, _font, text, new Vector2(MathF.Round(corner.X + (size.X - big.Measure(text)) / 2), corner.Y + 6), Paper, layer: 1);
        return corner.Y + 6 + big.Height + 4;
    }

    /// <summary>A small heading in capitals across a banner.</summary>
    private void Heading(Renderer renderer, string text, Vector2 at, float width, bool centred = false)
    {
        var font = HudFont.Display20;
        var caps = text.ToUpperInvariant();
        var x = centred ? MathF.Round(at.X + (width - font.Measure(caps)) / 2) : at.X;
        font.Draw(renderer, _font, caps, new Vector2(x, at.Y), Paper, layer: 1);
    }

    // ---- Tooltips ----

    /// <summary>Things on screen that explain themselves when hovered, gathered while drawing.</summary>
    private readonly List<((Vector2 Corner, Vector2 Size) Box, string Text)> _tipSources = new();

    private sealed class OpenTip
    {
        public required string Text;
        public Vector2 Corner, Size;
        public readonly List<((Vector2 Corner, Vector2 Size) Box, string Term)> Links = new();
    }

    private readonly List<OpenTip> _tips = new();
    private string? _tipWaiting;
    private float _tipSince, _tipLeft;

    /// <summary>Explains the box when the pointer rests on it. Write [Term] to link a word of the glossary.</summary>
    private void Tip(Vector2 corner, Vector2 size, string? text)
    {
        if (!string.IsNullOrEmpty(text)) _tipSources.Add(((corner, size), text));
    }

    /// <summary>Last of all: the tooltip under the pointer, and the ones opened from words inside it.</summary>
    private void DrawTips(Renderer renderer, int w, int h, float dt)
    {
        var p = _input.Pointer;
        var inside = _input.HasPointer ? _tips.FindLastIndex(t => Inside((t.Corner, t.Size), p)) : -1;
        string? want = null;
        Vector2 from = p;
        if (inside >= 0)
        {
            // Resting in a tooltip keeps it, and closes those opened beyond it unless the pointer is in them.
            _tips.RemoveRange(inside + 1, _tips.Count - inside - 1);
            _tipLeft = 0;
            var link = _tips[inside].Links.FindLast(l => Inside(l.Box, p));
            if (link.Term is not null && Glossary.Explain(link.Term) is { } more)
            {
                want = "\u0001" + link.Term + "\u0002" + more;
                from = link.Box.Corner + new Vector2(link.Box.Size.X + 8, 0);
            }
        }
        else if (_input.HasPointer && _tipSources.FindLast(s => Inside(s.Box, p)) is { Text: { } text } source)
        {
            _tipLeft = 0;
            if (_tips.Count > 0 && _tips[0].Text == text) want = null;
            else
            {
                want = text;
                from = new Vector2(source.Box.Corner.X, source.Box.Corner.Y + source.Box.Size.Y + 6);
                if (_tips.Count > 0) _tips.Clear();
            }
        }
        else if (_tips.Count > 0)
        {
            // A moment's grace to move from the thing into its tooltip.
            _tipLeft += dt;
            if (_tipLeft > 0.35f) _tips.Clear();
        }
        if (want is not null && (inside < 0 || _tips.Count == inside + 1))
        {
            if (_tipWaiting != want) (_tipWaiting, _tipSince) = (want, 0);
            _tipSince += dt;
            if (_tipSince > (inside >= 0 ? 0.3f : 0.4f)) Open(want, from, w, h);
        }
        else _tipWaiting = null;
        for (var i = 0; i < _tips.Count; i++) Show(renderer, _tips[i], 6 + i * 2);
        _tipSources.Clear();
    }

    private void Open(string text, Vector2 near, int w, int h)
    {
        _tipWaiting = null;
        var tip = new OpenTip { Text = text };
        var (title, body) = text.StartsWith('\u0001') ? (text[1..text.IndexOf('\u0002')], text[(text.IndexOf('\u0002') + 1)..]) : ((string?)null, text);
        var font = HudFont.Size17;
        const float wide = 340, pad = 12;
        var lines = Layout(font, body, wide - pad * 2);
        var height = pad * 2 + lines.Count * (font.Height + 2) + (title is null ? 0 : HudFont.Display20.Height + 4);
        var corner = new Vector2(Math.Clamp(near.X, 8, w - wide - 8), near.Y);
        if (corner.Y + height > h - 8) corner.Y = Math.Max(8, near.Y - height - 40);
        (tip.Corner, tip.Size) = (corner, new Vector2(wide, height));
        tip.Text = text;
        _tips.Add(tip);
    }

    private void Show(Renderer renderer, OpenTip tip, int layer)
    {
        var text = tip.Text;
        var (title, body) = text.StartsWith('\u0001') ? (text[1..text.IndexOf('\u0002')], text[(text.IndexOf('\u0002') + 1)..]) : ((string?)null, text);
        var font = HudFont.Size17;
        const float pad = 12;
        HudFont.Panel(renderer, _font, tip.Corner - new Vector2(1), tip.Size + new Vector2(2), new Vector4(0.33f, 0.36f, 0.40f, 1), layer);
        HudFont.Panel(renderer, _font, tip.Corner, tip.Size, new Vector4(0.89f, 0.91f, 0.93f, 1), layer);
        HudFont.Panel(renderer, _font, tip.Corner, new Vector2(tip.Size.X, 3), Rust, layer);
        var y = tip.Corner.Y + pad - 2;
        if (title is not null)
        {
            HudFont.Display20.Draw(renderer, _font, title.ToUpperInvariant(), new Vector2(tip.Corner.X + pad, y), Paper, layer + 1);
            y += HudFont.Display20.Height + 4;
        }
        tip.Links.Clear();
        foreach (var line in Layout(font, body, tip.Size.X - pad * 2))
        {
            var x = tip.Corner.X + pad;
            foreach (var (word, term) in line)
            {
                var width = font.Measure(word);
                if (term is not null)
                {
                    var hot = Inside((new Vector2(x, y), new Vector2(width, font.Height)), _input.Pointer);
                    font.Draw(renderer, _font, word, new Vector2(x, y), hot ? Rust : FlagBlue, layer + 1);
                    HudFont.Panel(renderer, _font, new Vector2(x, y + font.Height - 3), new Vector2(width - font.Measure(" "), 1), FlagBlue, layer + 1);
                    tip.Links.Add(((new Vector2(x, y), new Vector2(width, font.Height)), term));
                }
                else font.Draw(renderer, _font, word, new Vector2(x, y), Paper, layer + 1);
                x += width;
            }
            y += font.Height + 2;
        }
    }

    /// <summary>Words to lines, keeping [Term] and [Term|words] links whole and remembering which term each belongs to.</summary>
    private static List<List<(string Word, string? Term)>> Layout(HudFont font, string text, float width)
    {
        var words = new List<(string Word, string? Term)>();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '[' && text.IndexOf(']', i) is var end and > 0)
            {
                var inner = text[(i + 1)..end];
                var bar = inner.IndexOf('|');
                var (term, shown) = bar >= 0 ? (inner[..bar], inner[(bar + 1)..]) : (inner, inner);
                var parts = shown.Split(' ');
                for (var k = 0; k < parts.Length; k++) words.Add((parts[k] + (k < parts.Length - 1 ? " " : ""), term));
                i = end + 1;
                // Punctuation straight after a link stays with it.
                var tail = "";
                while (i < text.Length && text[i] != ' ' && text[i] != '[') tail += text[i++];
                if (tail.Length > 0) words.Add((tail, null));
                if (i < text.Length && text[i] == ' ') { words[^1] = (words[^1].Word + " ", words[^1].Term); i++; }
                continue;
            }
            var next = text.IndexOfAny([' ', '['], i);
            if (next < 0) next = text.Length;
            var word = text[i..next];
            if (next < text.Length && text[next] == ' ') { word += " "; next++; }
            if (word.Length > 0) words.Add((word, null));
            i = next;
        }
        var lines = new List<List<(string, string?)>> { new() };
        var used = 0f;
        foreach (var (word, term) in words)
        {
            var w = font.Measure(word.TrimEnd());
            if (used > 0 && used + w > width)
            {
                lines.Add(new());
                used = 0;
            }
            lines[^1].Add((word, term));
            used += font.Measure(word);
        }
        return lines;
    }
}
