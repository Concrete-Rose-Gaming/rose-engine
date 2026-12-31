namespace Rose.Editor;

/// <summary>A change to a text: what is between two places is replaced, and then some of it is selected (or nothing, with the cursor there).</summary>
internal readonly record struct CodeEdit(int From, int To, string With, int SelectFrom, int SelectTo)
{
    public string On(string text) => string.Concat(text.AsSpan(0, From), With, text.AsSpan(To));
}

/// <summary>What a code editor does beyond putting down the letters that are typed: it keeps blocks in line.</summary>
internal static class CodeTyping
{
    public const string Step = "    ";

    /// <summary>After Enter: the new line begins where the last one did, or a step further in after the beginning of a block.</summary>
    public static CodeEdit? NewLine(string text, int cursor, CodeLanguage language)
    {
        if (cursor == 0 || text[cursor - 1] != '\n') return null;
        var line = LineBefore(text, cursor - 1);
        var indent = Indent(line);
        var opens = language.OpensBlock(line.TrimEnd());
        if (opens) indent += Step;
        // Between the two braces, the closing one goes to a line of its own.
        var rest = text.AsSpan(cursor);
        if (opens && rest.StartsWith("}")) return new CodeEdit(cursor, cursor, indent + "\n" + Indent(line), cursor + indent.Length, cursor + indent.Length);
        return indent.Length == 0 ? null : new CodeEdit(cursor, cursor, indent, cursor + indent.Length, cursor + indent.Length);
    }

    /// <summary>After a letter: what ends a block goes one step back, once it stands alone at the beginning of its line.</summary>
    public static CodeEdit? Closed(string text, int cursor, CodeLanguage language)
    {
        var line = LineBefore(text, cursor);
        var word = line.TrimStart();
        if (!language.Closers.Contains(word)) return null;
        var start = cursor - line.Length;
        // Only if it still stands as deep as the line before, or typing it again would push it out further and further.
        if (start == 0 || Indent(LineBefore(text, start - 1)) is var last && Indent(line).Length < last.Length + (language.OpensBlock(LineBefore(text, start - 1).TrimEnd()) ? Step.Length : 0)) return null;
        var less = Unindent(line);
        return less == 0 ? null : new CodeEdit(start, start + less, "", cursor - less, cursor - less);
    }

    /// <summary>Tab: spaces up to the next step, or all selected lines a step in.</summary>
    public static CodeEdit Tab(string text, int from, int to)
    {
        if (!text.AsSpan(from, to - from).Contains('\n'))
        {
            var spaces = Step[..(Step.Length - LineBefore(text, from).Length % Step.Length)];
            return new CodeEdit(from, to, spaces, from + spaces.Length, from + spaces.Length);
        }
        return EachLine(text, from, to, line => line.Trim().Length == 0 ? line : Step + line);
    }

    /// <summary>Shift and Tab: the lines a step out.</summary>
    public static CodeEdit TabBack(string text, int from, int to) => EachLine(text, from, to, line => line[Unindent(line)..]);

    /// <summary>Make the lines comments, or take that away if all of them are.</summary>
    public static CodeEdit ToggleComment(string text, int from, int to, CodeLanguage language)
    {
        var mark = language.Comment;
        var (start, end) = Lines(text, from, to);
        var all = text[start..end].Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (all.Count == 0) return new CodeEdit(from, from, "", from, to);
        if (all.All(l => l.TrimStart().StartsWith(mark, StringComparison.Ordinal)))
            return EachLine(text, from, to, line =>
            {
                var at = line.IndexOf(mark, StringComparison.Ordinal);
                if (at < 0) return line;
                var after = at + mark.Length;
                return line[..at] + line[(after < line.Length && line[after] == ' ' ? after + 1 : after)..];
            });
        var depth = all.Min(l => Indent(l).Length);
        return EachLine(text, from, to, line => line.Trim().Length == 0 ? line : line[..depth] + mark + " " + line[depth..]);
    }

    private static CodeEdit EachLine(string text, int from, int to, Func<string, string> change)
    {
        var (start, end) = Lines(text, from, to);
        var before = text[start..end].Split('\n');
        var after = before.Select(change).ToArray();
        var with = string.Join('\n', after);
        // One line keeps its cursor on the same letter; several stay selected.
        if (from == to)
        {
            var at = Math.Max(start, from + with.Length - (end - start));
            return new CodeEdit(start, end, with, at, at);
        }
        return new CodeEdit(start, end, with, start, start + with.Length);
    }

    /// <summary>From the beginning of the first line to the end of the last. A line of which only the beginning is reached does not count.</summary>
    private static (int Start, int End) Lines(string text, int from, int to)
    {
        if (to > from && text[to - 1] == '\n') to--;
        var start = from == 0 ? 0 : text.LastIndexOf('\n', from - 1) + 1;
        var end = text.IndexOf('\n', to) is var n and >= 0 ? n : text.Length;
        return (start, end);
    }

    private static string LineBefore(string text, int at) => at == 0 ? "" : text[(text.LastIndexOf('\n', at - 1) + 1)..at];
    private static string Indent(string line) => line[..(line.Length - line.TrimStart(' ', '\t').Length)];

    /// <summary>How many letters at the beginning of a line are one step.</summary>
    private static int Unindent(string line)
    {
        if (line.StartsWith('\t')) return 1;
        var n = 0;
        while (n < Step.Length && n < line.Length && line[n] == ' ') n++;
        return n;
    }
}
