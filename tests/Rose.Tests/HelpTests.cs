using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>The help has to stay true: what it shows compiles, what it links to is there, and it knows every component.</summary>
public sealed class HelpTests
{
    private static string Docs([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "docs"));

    private static readonly IReadOnlyList<HelpPage> Pages = HelpPage.ReadAll(Docs());

    public static TheoryData<string> Names => new(Pages.Select(p => p.Name));

    [Theory]
    [MemberData(nameof(Names))]
    public void TheScriptsOfAPageCompile(string name)
    {
        var folder = Directory.CreateTempSubdirectory("rose-help-").FullName;
        try
        {
            foreach (var block in Pages.Single(p => p.Name == name).Blocks.Where(b => b.Kind == HelpPage.Kind.Code))
            {
                if (block.Text.Contains("SV_Target0", StringComparison.Ordinal))
                {
                    var source = Path.Combine(folder, "a.frag.hlsl");
                    var shader = Formats.ShaderFile.Read(new Forge.ShaderImporter().Import(new Forge.ImportInput(source, System.Text.Encoding.UTF8.GetBytes(block.Text), new Forge.MetaFile { Id = new AssetId(Guid.NewGuid()) })).Data);
                    Assert.InRange(shader.NumSamplers, 1u, 2u);
                    continue;
                }
                if (Regex.Match(block.Text, @"^local (\w+) = Script \{", RegexOptions.Multiline) is { Success: true } lua)
                {
                    Assert.EndsWith("return " + lua.Groups[1].Value, block.Text);
                    File.WriteAllText(Path.Combine(folder, lua.Groups[1].Value + ".lua"), block.Text);
                    continue;
                }
                var script = Regex.Match(block.Text, @"public partial class (\w+) : (Behaviour|EditorTool)").Groups[1].Value;
                Assert.True(script.Length > 0, "not a whole script, which could be pasted into a new one:\n" + block.Text);
                File.WriteAllText(Path.Combine(folder, script + ".cs"), block.Text);
            }
            var problems = ScriptCompiler.Compile([folder], forEditor: name == "tools").Problems;
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void EveryLinkLeadsToAPageAndEveryPageIsLinkedFromTheFirst()
    {
        Assert.Equal("index", Pages[0].Name);
        var links = Pages.SelectMany(p => p.Blocks.SelectMany(b => b.Words).Where(w => w.Look == HelpPage.Look.Link).Select(w => (From: p.Name, w.To))).ToList();
        Assert.All(links, l => Assert.Contains(l.To, Pages.Select(p => p.Name + ".md")));
        Assert.Empty(Pages.Skip(1).Select(p => p.Name + ".md").Except(links.Where(l => l.From == "index").Select(l => l.To)));
    }

    [Fact]
    public void EveryComponentAndEachOfItsFieldsIsDescribed()
    {
        var blocks = Pages.Single(p => p.Name == "components").Blocks;
        var missing = new List<string>();
        foreach (var (name, type) in DataTypes.All.Where(t => typeof(Behaviour).IsAssignableFrom(t.Type) && t.Type.Assembly == typeof(Behaviour).Assembly))
        {
            var heading = EditorApp.Spaced(type.Name);
            var at = blocks.ToList().FindIndex(b => b.Kind == HelpPage.Kind.Heading && b.Text == heading);
            if (at < 0) { missing.Add(heading); continue; }
            var described = blocks.Skip(at + 1).TakeWhile(b => b.Kind != HelpPage.Kind.Heading).Where(b => b.Kind == HelpPage.Kind.Bullet).Select(b => b.Words[0].Text).ToHashSet();
            // Those of its base are described once for the whole group.
            missing.AddRange(type.GetFields().Where(f => f.DeclaringType == type && !f.IsStatic && !f.IsDefined(typeof(DataIgnoreAttribute), false) && !described.Contains(f.Name)).Select(f => $"{heading}: {f.Name}"));
            missing.AddRange(described.Where(d => type.GetMember(d).Length == 0).Select(d => $"{heading} has no {d}"));
        }
        Assert.Empty(missing);
    }

    [Fact]
    public void APageIsTakenApart()
    {
        var page = HelpPage.Read("x", "# A `b` title\n\nOne **bold**\nword, [a link](y.md).\n\n1. First\n   goes on\n2. Second\n\n- point\n\n```csharp\nif (a)\n\n    b();\n```\n");
        Assert.Equal("A b title", page.Title);
        Assert.Equal(["Heading 1 A b title", "Text 0 One bold word, a link.", "Step 1 First goes on", "Step 2 Second", "Bullet 0 point", "Code 0 if (a)\n\n    b();"],
            page.Blocks.Select(b => $"{b.Kind} {b.Level} {b.Text}"));
        Assert.Equal([("One ", HelpPage.Look.Plain, ""), ("bold", HelpPage.Look.Bold, ""), (" word, ", HelpPage.Look.Plain, ""), ("a link", HelpPage.Look.Link, "y.md"), (".", HelpPage.Look.Plain, "")],
            page.Blocks[1].Words.Select(w => (w.Text, w.Look, w.To)));
    }

    [Fact]
    public void SearchingFindsThePartWithAllTheWords()
    {
        var found = HelpPage.Find(Pages, "box collider");
        Assert.Equal("Box Collider", found[0].Page.Blocks[found[0].Heading].Text);
        Assert.Contains(found, f => f.Page.Name == "first-2d-game");
        Assert.Empty(HelpPage.Find(Pages, "box zeppelin"));
        Assert.Empty(HelpPage.Find(Pages, " "));
    }
}
