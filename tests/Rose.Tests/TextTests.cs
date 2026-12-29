using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Rose.Assets;
using Rose.Data;
using Rose.Forge;
using Rose.Formats;
using Rose.Render;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class TextTests
{
    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "default.ttf"));
    private static readonly Font Noto = new(new FontFile { Data = Bytes });

    private static TextLayout Arrange(string text, TextAlign align = TextAlign.Left, float wrap = 0, float size = 10, float spacing = 1)
    {
        var layout = new TextLayout();
        layout.Arrange(text, Noto, Noto, size, align, wrap, spacing);
        return layout;
    }

    /// <summary>Each line's first pen position and last letter's end, from the letters themselves.</summary>
    private static List<(float From, float To, int Count)> Lines(TextLayout layout) =>
        layout.Letters.Where(l => !l.Space).GroupBy(l => l.Baseline).OrderBy(g => g.Key).Select(g => (g.Min(l => l.X), g.Max(l => l.End), g.Count())).ToList();

    [Fact]
    public void AFontKnowsItsLetters()
    {
        Assert.InRange(Noto.Ascent, 0.9f, 1.2f);
        Assert.InRange(Noto.LineHeight, 1.2f, 1.5f);
        Assert.True(Noto.Find(new Rune('W')).Advance > Noto.Find(new Rune('i')).Advance * 2);
        Assert.All("ñßЖλ€", c => Assert.NotEqual(0, Noto.Find(new Rune(c)).Index));
        Assert.Equal(0, Noto.Find(new Rune(0x1F600)).Index); // no emoji
        Assert.True(Noto.Kerning(Noto.Find(new Rune('A')).Index, Noto.Find(new Rune('V')).Index) < 0);
        Assert.Null(Noto.Draw(Noto.Find(new Rune(' ')).Index, 20));
        var bar = Noto.Draw(Noto.Find(new Rune('I')).Index, 100)!.Value;
        Assert.InRange(bar.Height, 70, 74); // a capital is about 0.71 of the size
        Assert.InRange(bar.Y, -74, -70);
        Assert.Equal(255, bar.Coverage[bar.Height / 2 * bar.Width + bar.Width / 2]);
    }

    [Fact]
    public void LinesBreakBetweenWordsAndInsideOnesThatDoNotFit()
    {
        var one = Arrange("one two three");
        Assert.Equal(1, one.Lines);
        Assert.Equal(new Vector2(one.Letters[^1].End, Noto.LineHeight * 10), one.Size);

        var two = Arrange("one two three", wrap: one.Size.X * 0.7f);
        var lines = Lines(two);
        Assert.Equal([6, 5], lines.Select(l => l.Count));
        Assert.All(lines, l => Assert.True(l.From == 0 && l.To <= two.Size.X));
        Assert.Equal(Arrange("three").Size.X, lines[1].To, 0.001f);

        var narrow = Arrange("incomprehensible", wrap: 30);
        Assert.True(narrow.Lines > 2);
        Assert.Equal(16, narrow.Letters.Count);
        Assert.All(Lines(narrow), l => Assert.True(l.To <= 30));
        Assert.Equal(4, Arrange("wide", wrap: 0.01f).Lines); // one letter a line, and it ends

        var typed = Arrange("a\r\n\nb\n");
        Assert.Equal(4, typed.Lines);
        Assert.Equal(Noto.LineHeight * 10 * 4, typed.Size.Y, 0.001f);
        Assert.Equal(Noto.LineHeight * 10 * 2, typed.Letters[1].Baseline - typed.Letters[0].Baseline, 0.001f);
        Assert.Equal(1, Arrange("").Lines);
        Assert.Equal(1, Arrange("\ud800!").Lines); // half a character is shown as a mark, not an error
    }

    [Fact]
    public void LinesAreAlignedInsideTheBox()
    {
        var center = Lines(Arrange("wide line\nii", TextAlign.Center));
        Assert.Equal(center[0].From + center[0].To, center[1].From + center[1].To, 0.001f);
        var right = Arrange("wide line  \nii", TextAlign.Right, wrap: 200);
        Assert.Equal(200, right.Size.X);
        Assert.All(Lines(right), l => Assert.Equal(200, l.To, 0.001f)); // spaces at the end take no room
        Assert.Equal(1.5f, Arrange("a\nb", spacing: 1.5f).Letters[1].Baseline / Arrange("a\nb").Letters[1].Baseline, 0.25f);
    }

    [Fact]
    public void LettersOfAMissingFontComeFromTheSpareOne()
    {
        // The same font with an empty character map stands in for one that lacks everything.
        var bare = Bytes.ToArray();
        var tables = BinaryPrimitives.ReadUInt16BigEndian(bare.AsSpan(4));
        for (var i = 0; i < tables; i++)
            if (Encoding.ASCII.GetString(bare, 12 + i * 16, 4) == "cmap")
            {
                var at = (int)BinaryPrimitives.ReadUInt32BigEndian(bare.AsSpan(12 + i * 16 + 8));
                var records = BinaryPrimitives.ReadUInt16BigEndian(bare.AsSpan(at + 2));
                for (var r = 0; r < records; r++)
                {
                    var sub = at + (int)BinaryPrimitives.ReadUInt32BigEndian(bare.AsSpan(at + 4 + r * 8 + 4));
                    if (BinaryPrimitives.ReadUInt16BigEndian(bare.AsSpan(sub)) == 12) BinaryPrimitives.WriteUInt32BigEndian(bare.AsSpan(sub + 12), 0);
                    else if (BinaryPrimitives.ReadUInt16BigEndian(bare.AsSpan(sub)) == 4) bare.AsSpan(sub, 2).Fill(0xFF);
                }
            }
        Font font;
        try { font = new Font(new FontFile { Data = bare }); }
        catch (InvalidDataException) { return; } // refused outright is fine too
        if (font.Find(new Rune('A')).Index != 0) return;
        var layout = new TextLayout();
        layout.Arrange("A", font, Noto, 10, TextAlign.Left, 0, 1);
        Assert.Same(Noto, layout.Letters[0].Font);
        Assert.NotEqual(0, layout.Letters[0].Glyph);
    }

    [Fact]
    public void LetterSizesAreWholeAndFew()
    {
        Assert.Equal([1, 18, 18, 48, 56, 104, 256], new[] { 1f, 17.2f, 18, 48, 49, 100, 9000 }.Select(TextPainter.Pixels));
    }

    [Fact]
    public void ForgeTakesFontsAndTurnsAwayWhatIsNot()
    {
        var folder = Directory.CreateTempSubdirectory("rose-font-").FullName;
        try
        {
            var path = Path.Combine(folder, "a.TTF");
            var importer = new FontImporter();
            Assert.True(importer.Handles(path));
            var output = importer.Import(new ImportInput(path, Bytes, MetaFile.LoadOrCreate(path, out _)));
            Assert.Equal(Bytes, FontFile.Read(output.Data).Data);
            Assert.Throws<InvalidDataException>(() => FontFile.Read(output.Data.AsSpan(0, output.Data.Length - 1)));
        }
        finally { Directory.Delete(folder, recursive: true); }
        foreach (var length in new[] { 0, 3, 11, 12, 100, 5000, Bytes.Length / 2 })
            Assert.Throws<InvalidDataException>(() => FontFile.Check(Bytes.AsSpan(0, length)));
        Assert.Contains("web font", Assert.Throws<InvalidDataException>(() => FontFile.Check("wOF2 and so on"u8)).Message, StringComparison.Ordinal);
        Assert.Contains("collection", Assert.Throws<InvalidDataException>(() => FontFile.Check("ttcf and so on"u8)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALabelKeepsItsLinesInTheSceneFile()
    {
        var label = new Label { Text = "one\n\"two\"", Size = 12, Align = TextAlign.Right };
        var back = label.Copy<Label>();
        Assert.Equal(("one\n\"two\"", 12f, TextAlign.Right), (back.Text, back.Size, back.Align));
        Assert.Contains("one\\n", DataJson.Write(label), StringComparison.Ordinal);
    }
}
