using System.Collections.Frozen;

namespace Rose.Editor;

/// <summary>What a piece of code is, which decides its colour.</summary>
internal enum CodeKind : byte { Plain, Keyword, Type, Call, Text, Number, Comment }

/// <summary>Some letters of a line that are all of one kind.</summary>
internal readonly record struct CodePiece(int Start, int Length, CodeKind Kind);

/// <summary>From one mark to another: a text or a comment. With no closing mark it goes to the end of the line.</summary>
/// <param name="Escapes">A backslash takes the meaning from the letter after it.</param>
/// <param name="ManyLines">It goes on over the end of a line.</param>
internal sealed record CodeRegion(string Open, string? Close, CodeKind Kind, bool Escapes = false, bool ManyLines = false);

/// <summary>All that the code editor knows about a language. Another language is another one of these.</summary>
internal sealed class CodeLanguage(string name, string comment, CodeRegion[] regions, string[] keywords, string[] closers, Func<string, bool> opensBlock)
{
    public string Name { get; } = name;
    /// <summary>What makes the rest of a line a comment.</summary>
    public string Comment { get; } = comment;
    /// <summary>What ends a block, and so stands one step further left than what is in it.</summary>
    public IReadOnlyList<string> Closers { get; } = closers;

    // The longest first: """ before ", and --[[ before --.
    private readonly CodeRegion[] _regions = regions.OrderByDescending(r => r.Open.Length).ToArray();
    private readonly FrozenSet<string> _keywords = keywords.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Whether what comes after this line belongs to a block that the line begins.</summary>
    public bool OpensBlock(string line) => opensBlock(line);

    private static readonly CodeRegion[] CLike = [new("//", null, CodeKind.Comment), new("/*", "*/", CodeKind.Comment, ManyLines: true), new("\"", "\"", CodeKind.Text, Escapes: true)];

    public static readonly CodeLanguage CSharp = new("C#", "//",
        [.. CLike, new("'", "'", CodeKind.Text, Escapes: true), new("@\"", "\"", CodeKind.Text, ManyLines: true), new("$@\"", "\"", CodeKind.Text, ManyLines: true), new("\"\"\"", "\"\"\"", CodeKind.Text, ManyLines: true)],
        Words("""
            abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit
            extern false finally fixed float for foreach get global goto if implicit in init int interface internal is lock long nameof namespace new not null object
            operator or and out override params partial private protected public readonly record ref required return sbyte sealed set short sizeof static string struct
            switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile when where while with yield
            """), ["}"], line => line.EndsWith('{'));

    public static readonly CodeLanguage Lua = new("Lua", "--",
        [new("--", null, CodeKind.Comment), new("--[[", "]]", CodeKind.Comment, ManyLines: true), new("[[", "]]", CodeKind.Text, ManyLines: true), new("\"", "\"", CodeKind.Text, Escapes: true), new("'", "'", CodeKind.Text, Escapes: true)],
        Words("and break do else elseif end false for function goto if in local nil not or repeat return self then true until while"),
        ["end", "else", "elseif", "until", "}"],
        line => line.EndsWith('{') || EndsWithWord(line, "then") || EndsWithWord(line, "do") || EndsWithWord(line, "else") || EndsWithWord(line, "repeat")
            || (line.EndsWith(')') && line.Contains("function", StringComparison.Ordinal)));

    public static readonly CodeLanguage Hlsl = new("HLSL", "//", CLike,
        Words("""
            bool break case cbuffer const continue default discard do double else false float float2 float3 float4 float2x2 float3x3 float4x4 for half if in inout int
            int2 int3 int4 matrix nointerpolation out register return row_major sampler static struct switch true uint uint2 uint3 uint4 void while
            SamplerState Texture2D Texture3D TextureCube
            """), ["}"], line => line.EndsWith('{'));

    /// <summary>The language of a file, by its ending.</summary>
    public static CodeLanguage Of(string path) => Path.GetExtension(path).ToLowerInvariant() switch { ".lua" => Lua, ".hlsl" => Hlsl, _ => CSharp };

    private static string[] Words(string all) => all.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    private static bool EndsWithWord(string line, string word) => line.EndsWith(word, StringComparison.Ordinal) && (line.Length == word.Length || !IsWord(line[^(word.Length + 1)]));
    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    // ---- reading ----

    /// <summary>Each line of a text in pieces that follow on each other, from its first letter to its last.</summary>
    public IReadOnlyList<CodePiece[]> Read(string text)
    {
        var lines = new List<CodePiece[]>();
        var pieces = new List<CodePiece>();
        CodeRegion? open = null;
        var start = 0;
        while (true)
        {
            var end = text.IndexOf('\n', start) is var n and >= 0 ? n : text.Length;
            open = ReadLine(text.AsSpan(start, end - start), open, pieces);
            lines.Add(pieces.ToArray());
            pieces.Clear();
            if (end == text.Length) return lines;
            start = end + 1;
        }
    }

    /// <summary>Returns the region that goes on in the next line, if there is one.</summary>
    private CodeRegion? ReadLine(ReadOnlySpan<char> line, CodeRegion? open, List<CodePiece> pieces)
    {
        var at = 0;
        var before = ""; // the word before this one, if only spaces are between them
        while (at < line.Length)
        {
            var start = at;
            if (open is null && Begins(line[at..]) is { } region) (open, at) = (region, at + region.Open.Length);
            if (open is not null)
            {
                var closed = ToEnd(line, ref at, open);
                Add(pieces, start, at, open.Kind);
                if (!closed) return open.ManyLines ? open : null;
                (open, before) = (null, "");
                continue;
            }
            if (char.IsAsciiDigit(line[at]))
            {
                while (at < line.Length && (IsWord(line[at]) || (line[at] == '.' && at + 1 < line.Length && char.IsAsciiDigit(line[at + 1])))) at++;
                Add(pieces, start, at, CodeKind.Number);
                before = "";
            }
            else if (IsWord(line[at]))
            {
                while (at < line.Length && IsWord(line[at])) at++;
                var word = line[start..at].ToString();
                Add(pieces, start, at, KindOf(word, before, start > 0 && line[start - 1] is '.' or ':' && !(start > 1 && line[start - 2] == ' '), line[at..]));
                before = word;
            }
            else
            {
                if (!char.IsWhiteSpace(line[at])) before = line[at] == ':' ? ":" : "";
                at++;
                Add(pieces, start, at, CodeKind.Plain);
            }
        }
        return open;
    }

    private CodeRegion? Begins(ReadOnlySpan<char> rest)
    {
        foreach (var r in _regions) if (rest.StartsWith(r.Open, StringComparison.Ordinal)) return r;
        return null;
    }

    private static bool ToEnd(ReadOnlySpan<char> line, ref int at, CodeRegion region)
    {
        while (region.Close is { } close && at < line.Length)
        {
            if (line[at..].StartsWith(close, StringComparison.Ordinal)) { at += close.Length; return true; }
            at += region.Escapes && line[at] == '\\' ? 2 : 1;
        }
        at = line.Length;
        return false;
    }

    private CodeKind KindOf(string word, string before, bool member, ReadOnlySpan<char> rest)
    {
        if (!member && _keywords.Contains(word)) return CodeKind.Keyword;
        var next = rest.TrimStart();
        if (before is "new" or "class" or "struct" or "record" or "enum" or "interface") return CodeKind.Type;
        if (next.StartsWith("(")) return CodeKind.Call;
        if (before == ":" && char.IsUpper(word[0]) && !member) return CodeKind.Type;
        // A name with a capital is a class where another name follows it, or something of its own.
        if (member || !char.IsUpper(word[0])) return CodeKind.Plain;
        return next.Length > 0 && (char.IsLetter(next[0]) || next[0] is '_' or '.' or '<' or '?' or '[' or '>' or ']') ? CodeKind.Type : CodeKind.Plain;
    }

    /// <summary>Neighbours of one kind are one piece, which makes fewer to draw.</summary>
    private static void Add(List<CodePiece> pieces, int start, int end, CodeKind kind)
    {
        if (end <= start) return;
        if (pieces.Count > 0 && pieces[^1] is var last && last.Kind == kind) pieces[^1] = last with { Length = end - last.Start };
        else pieces.Add(new CodePiece(start, end - start, kind));
    }
}
