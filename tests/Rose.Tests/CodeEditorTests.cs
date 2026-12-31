using Rose.Editor;
using Rose.Tools;

namespace Rose.Tests;

/// <summary>The code editor's own part: colours, blocks that stay in line, finding, and files. The typing is ImGui's.</summary>
public sealed class CodeEditorTests
{
    /// <summary>A line as its pieces: k keyword, t type, c call, s text, n number, # comment.</summary>
    private static string Colors(CodeLanguage language, string line, int number = 0)
    {
        var text = line.Split('\n')[number];
        var pieces = language.Read(line)[number];
        Assert.Equal(text, string.Concat(pieces.Select(p => text.Substring(p.Start, p.Length)))); // nothing is left out or doubled
        return string.Join(' ', pieces.Where(p => p.Kind != CodeKind.Plain).Select(p => "?ktcsn#"[(int)p.Kind] + ":" + text.Substring(p.Start, p.Length)));
    }

    [Theory]
    [InlineData("public int Coins = 3;", "k:public k:int n:3")]
    [InlineData("class Coin : Behaviour", "k:class t:Coin t:Behaviour")]
    [InlineData("Log.Info(\"a \\\" // b\"); // new", "t:Log c:Info s:\"a \\\" // b\" #:// new")]
    [InlineData("var p = new Vector3(1.5f, 0, 0);", "k:var k:new t:Vector3 n:1.5f n:0 n:0")]
    [InlineData("other.Name", "")]
    [InlineData("a = @\"C:\\\" + b;", "s:@\"C:\\\"")]
    public void CSharpHasItsColors(string line, string expected) => Assert.Equal(expected, Colors(CodeLanguage.CSharp, line));

    [Theory]
    [InlineData("local x = 1 -- one", "k:local n:1 #:-- one")]
    [InlineData("function Coin:Start()", "k:function c:Start")]
    [InlineData("s = [[a]] .. 'b'", "s:[[a]] s:'b'")]
    public void LuaHasItsColors(string line, string expected) => Assert.Equal(expected, Colors(CodeLanguage.Lua, line));

    [Fact]
    public void ACommentGoesOnOverLines()
    {
        const string text = "a /* one\ntwo\nthree */ int";
        Assert.Equal("#:/* one", Colors(CodeLanguage.CSharp, text));
        Assert.Equal("#:two", Colors(CodeLanguage.CSharp, text, 1));
        Assert.Equal("#:three */ k:int", Colors(CodeLanguage.CSharp, text, 2));
        // A text that is not closed ends with its line.
        Assert.Equal("k:int", Colors(CodeLanguage.CSharp, "a = \"open\nint", 1));
    }

    [Fact]
    public void EveryFileOfTheStartersReadsWhole()
    {
        var folder = Path.Combine(EditorTests.Template("2D"), "..");
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var lines = text.Split('\n');
            var read = CodeLanguage.Of(file).Read(text);
            Assert.Equal(lines.Length, read.Count);
            for (var i = 0; i < lines.Length; i++) Assert.Equal(lines[i].Length, read[i].Sum(p => p.Length));
        }
    }

    // In these, | is the cursor, and < > are around what is selected.

    private static (string Text, int From, int To) Marked(string marked)
    {
        if (marked.IndexOf('|') is var at and >= 0) return (marked.Remove(at, 1), at, at);
        var (from, to) = (marked.IndexOf('<'), marked.IndexOf('>') - 1);
        return (marked.Replace("<", "").Replace(">", ""), from, to);
    }

    private static string Mark(string text, CodeEdit? edit)
    {
        if (edit is not { } e) return "nothing";
        var now = e.On(text);
        return e.SelectFrom == e.SelectTo ? now.Insert(e.SelectTo, "|") : now.Insert(e.SelectTo, ">").Insert(e.SelectFrom, "<");
    }

    [Theory]
    [InlineData("    a;\n|", "    a;\n    |")]
    [InlineData("    if (x) {\n|", "    if (x) {\n        |")]
    [InlineData("if (x) {\n|}", "if (x) {\n    |\n}")]
    [InlineData("a;\n|", "nothing")]
    public void ANewLineBeginsWhereTheLastDid(string before, string after)
    {
        var (text, at, _) = Marked(before);
        Assert.Equal(after, Mark(text, CodeTyping.NewLine(text, at, CodeLanguage.CSharp)));
    }

    [Theory]
    [InlineData("if x then\n    y()\n    end|", "if x then\n    y()\nend|")]
    [InlineData("if x then\nend|", "nothing")]
    [InlineData("    a()\nend|", "nothing")]
    public void WhatEndsABlockGoesBack(string before, string after)
    {
        var (text, at, _) = Marked(before);
        Assert.Equal(after, Mark(text, CodeTyping.Closed(text, at, CodeLanguage.Lua)));
    }

    [Theory]
    [InlineData("a|b", "a   |b")]
    [InlineData("<a\n\n  b>", "<    a\n\n      b>")]
    public void TabMovesIn(string before, string after)
    {
        var (text, from, to) = Marked(before);
        Assert.Equal(after, Mark(text, CodeTyping.Tab(text, from, to)));
    }

    [Theory]
    [InlineData("      a|", "  a|")]
    [InlineData("<    a\n  b>", "<a\nb>")]
    [InlineData("|a", "|a")]
    public void ShiftTabMovesOut(string before, string after)
    {
        var (text, from, to) = Marked(before);
        Assert.Equal(after, Mark(text, CodeTyping.TabBack(text, from, to)));
    }

    [Fact]
    public void LinesBecomeCommentsAndBack()
    {
        const string code = "    a\n\n      b";
        var on = CodeTyping.ToggleComment(code, 0, code.Length, CodeLanguage.CSharp).On(code);
        Assert.Equal("    // a\n\n    //   b", on);
        Assert.Equal(code, CodeTyping.ToggleComment(on, 0, on.Length, CodeLanguage.CSharp).On(on));
        Assert.Equal("", CodeTyping.ToggleComment("", 0, 0, CodeLanguage.CSharp).On(""));
    }

    [Fact]
    public void FindingGoesRoundAndStaysWhereItWas()
    {
        var search = new CodeSearch { Wanted = "a" };
        search.Look("a b A b a");
        Assert.Equal([0, 4, 8], search.Places);
        search.Go(-1);
        Assert.Equal(8, search.At);
        search.Go(1);
        search.Go(1);
        search.Wanted = "A b";
        search.Look("a b A b a");
        Assert.Equal(4, search.At);
        search.Wanted = "zzz";
        search.Look("a b A b a");
        search.Go(1);
        Assert.Null(search.At);
    }

    [Fact]
    public void ADocumentKnowsWhatIsNotSaved()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "one");
            var document = new CodeDocument(path);
            document.Change("two");
            Assert.True(document.Unsaved);
            document.Change("one");
            Assert.False(document.Unsaved); // taken back

            document.Change("two");
            File.WriteAllText(path, "from elsewhere");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
            document.Refresh();
            Assert.Equal("two", document.Text); // what is typed here is not lost
            document.Save();
            Assert.Equal(("two", false), (File.ReadAllText(path), document.Unsaved));

            File.WriteAllText(path, "from elsewhere");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(9));
            document.Refresh();
            Assert.Equal(("from elsewhere", 1), (document.Text, document.Reads));

            document.Change("not wanted");
            document.Discard();
            Assert.Equal(("from elsewhere", false, 2), (document.Text, document.Unsaved, document.Reads)); // and shown anew
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(1, "%.0f")]
    [InlineData(-0.5, "%.1f")]
    [InlineData(1e-9, "%.0f")]
    [InlineData(0.05f, "%.2f")]
    [InlineData(3.14159, "%.3f")]
    public void NumbersAreAsShortAsTheyCanBe(double value, string expected) => Assert.Equal(expected, FormRow.Format(value));

    /// <summary>These read their text as a printf format, so a % in an error message or a name would end the program.</summary>
    [Fact]
    public void NothingIsWrittenAsAFormat()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Directory.Build.props"))) folder = folder.Parent;
        var source = Path.Combine(folder.FullName, "src");
        var files = Directory.EnumerateFiles(Path.Combine(source, "Rose.Editor"), "*.cs", SearchOption.AllDirectories)
            .Concat([Path.Combine(source, "Rose.Tools", "DataEditor.cs"), Path.Combine(source, "Rose.Tools", "FormRow.cs")]);
        var format = new System.Text.RegularExpressions.Regex(@"ImGui\.(Text|TextColored|TextWrapped|TextDisabled|BulletText|LabelText|SetTooltip|SetItemTooltip)\(");
        Assert.Empty(files.SelectMany(f => File.ReadLines(f).Where(l => format.IsMatch(l)).Select(l => $"{Path.GetFileName(f)}: {l.Trim()}")));
    }
}
