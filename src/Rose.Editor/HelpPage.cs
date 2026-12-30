using System.Text;
using System.Text.RegularExpressions;

namespace Rose.Editor;

/// <summary>A page of the help: a Markdown file from the docs folder, taken apart for drawing. It knows only what those files use.</summary>
internal sealed partial class HelpPage
{
    public enum Kind { Heading, Text, Bullet, Step, Code }
    public enum Look { Plain, Bold, Code, Link }

    /// <summary>A few words that look the same. <paramref name="To"/> is where a link goes.</summary>
    public readonly record struct Words(string Text, Look Look, string To = "");
    /// <summary>A heading, a paragraph, a point of a list or some code. <paramref name="Level"/> is a heading's, or the number of a step.</summary>
    public readonly record struct Block(Kind Kind, int Level, string Text, IReadOnlyList<Words> Words);

    /// <summary>The file it is in, without the .md.</summary>
    public required string Name { get; init; }
    public required string Title { get; init; }
    public required IReadOnlyList<Block> Blocks { get; init; }

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<link>[^\]]+)\]\((?<to>[^)]+)\)")]
    private static partial Regex Marks();
    [GeneratedRegex(@"^(\d+)\. +(.*)$")]
    private static partial Regex Step();

    public static HelpPage Read(string name, string markdown)
    {
        var blocks = new List<Block>();
        var (kind, level) = (Kind.Text, 0);
        var text = new StringBuilder();
        StringBuilder? code = null;
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                End();
                if (code is null) { code = new StringBuilder(); continue; }
                blocks.Add(new(Kind.Code, 0, code.ToString().TrimEnd('\n'), []));
                code = null;
            }
            else if (code is not null) code.Append(line).Append('\n');
            else if (line.Length == 0) End();
            else if (line[0] == '#')
            {
                End();
                var marks = line.TakeWhile(c => c == '#').Count();
                Add(Kind.Heading, marks, line[marks..].Trim());
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal)) { End(); (kind, level) = (Kind.Bullet, 0); text.Append(line[2..]); }
            else if (Step().Match(line) is { Success: true } step) { End(); (kind, level) = (Kind.Step, int.Parse(step.Groups[1].Value)); text.Append(step.Groups[2].Value); }
            // A line right below goes on with the same paragraph or point.
            else text.Append(text.Length > 0 ? " " : "").Append(line.Trim());
        }
        End();
        return new() { Name = name, Title = blocks.FirstOrDefault(b => b.Kind == Kind.Heading).Text ?? name, Blocks = blocks };

        void Add(Kind what, int number, string all)
        {
            var words = Split(all);
            blocks.Add(new(what, number, string.Concat(words.Select(w => w.Text)), words));
        }

        void End()
        {
            if (text.Length > 0) Add(kind, level, text.ToString());
            text.Clear();
            (kind, level) = (Kind.Text, 0);
        }
    }

    private static List<Words> Split(string text)
    {
        var words = new List<Words>();
        var at = 0;
        foreach (Match m in Marks().Matches(text))
        {
            if (m.Index > at) words.Add(new(text[at..m.Index], Look.Plain));
            words.Add(m.Groups["bold"] is { Success: true } bold ? new(bold.Value, Look.Bold)
                : m.Groups["code"] is { Success: true } code ? new(code.Value, Look.Code)
                : new(m.Groups["link"].Value, Look.Link, m.Groups["to"].Value));
            at = m.Index + m.Length;
        }
        if (at < text.Length) words.Add(new(text[at..], Look.Plain));
        return words;
    }

    /// <summary>All pages in a folder, the first page first.</summary>
    public static IReadOnlyList<HelpPage> ReadAll(string folder) => !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder, "*.md").Select(f => Read(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f)))
            .OrderBy(p => p.Name != "index").ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The places that have all the words looked for: each a page and one of its headings. Those with them in the heading
    /// come first.
    /// </summary>
    public static IReadOnlyList<(HelpPage Page, int Heading)> Find(IEnumerable<HelpPage> pages, string what)
    {
        var words = what.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = new List<(HelpPage Page, int Heading, bool InHeading)>();
        if (words.Length == 0) return [];
        foreach (var page in pages)
        {
            for (var i = 0; i < page.Blocks.Count; i++)
            {
                if (page.Blocks[i].Kind != Kind.Heading) continue;
                var part = page.Blocks[i].Text + "\n" + string.Join('\n', page.Blocks.Skip(i + 1).TakeWhile(b => b.Kind != Kind.Heading).Select(b => b.Text));
                if (words.All(w => part.Contains(w, StringComparison.OrdinalIgnoreCase)))
                    found.Add((page, i, words.All(w => page.Blocks[i].Text.Contains(w, StringComparison.OrdinalIgnoreCase))));
            }
        }
        return found.OrderBy(f => !f.InHeading).Select(f => (f.Page, f.Heading)).ToList();
    }
}
