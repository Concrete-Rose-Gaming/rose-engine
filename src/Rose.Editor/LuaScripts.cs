using System.Globalization;
using System.Numerics;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Scenes;
using Rose.Scripting;

namespace Rose.Editor;

/// <summary>
/// Turns scripts in Lua into classes: one component for each file, with the fields that it says it has, and the text of the file beside it.
/// What the source generator makes of any script then serves for these as well: the Inspector, scenes, saved games and online play.
/// </summary>
internal static class LuaScripts
{
    public const string Extension = ".lua";

    /// <returns>A piece of C# for each file, which counts its lines as the file does.</returns>
    public static (List<(string File, string Code)> Classes, List<ScriptProblem> Problems) Read(IReadOnlyList<string> files)
    {
        var (classes, problems) = (new List<(string, string)>(), new List<ScriptProblem>());
        var byName = new Dictionary<string, (string File, string Text)>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            // The same on every system, or a server and its players would think that they have different scripts.
            if (!byName.TryAdd(name, (file, File.ReadAllText(file).ReplaceLineEndings("\n"))))
                problems.Add(new ScriptProblem(file, 1, $"there is another {name}.lua, in {Path.GetDirectoryName(byName[name].File)}. Scripts find each other by name, so give one of them another"));
        }
        foreach (var (name, (file, _)) in byName)
        {
            try { classes.Add((file, Write(LuaWorld.Look(name, n => byName.TryGetValue(n, out var other) ? other.Text : null)))); }
            catch (ScriptException ex)
            {
                // It can be in a file that this one requires.
                var where = ex.File is { } other && byName.TryGetValue(Path.GetFileNameWithoutExtension(other), out var found) ? found.File : file;
                problems.Add(new ScriptProblem(where, ex.Line, ex.Message));
            }
        }
        return (classes, problems.Distinct().ToList());
    }

    private static string Write(LuaFile script)
    {
        var sb = new StringBuilder("#nullable enable annotations\n");
        sb.Append($"[assembly: global::Rose.Scripting.LuaSource({Text(script.FullName)}, {Text(script.Text)})]\n");
        if (!script.Script) return sb.ToString();
        if (script.Namespace.Length > 0) sb.Append($"namespace {string.Join(".", script.Namespace.Split('.').Select(Name))};\n");
        sb.Append("#line 1\n");
        foreach (var was in script.Was) sb.Append($"[global::Rose.Data.DataWas({Text(was)})] ");
        sb.Append($"public partial class {Name(script.Name)} : global::Rose.Scripting.LuaBehaviour\n{{\n");
        foreach (var f in script.Fields)
        {
            sb.Append($"#line {f.Line}\n    ");
            if (f.Tip is not null) sb.Append($"[global::Rose.Data.DataTip({Text(f.Tip)})] ");
            if (f.Range is { } range) sb.Append($"[global::Rose.Data.DataRange({Number(range.Min)}, {Number(range.Max)})] ");
            if (f.Shared) sb.Append("[global::Rose.Scenes.Shared] ");
            if (f.Lines) sb.Append("[global::Rose.Data.DataLines] ");
            if (f.Color) sb.Append("[global::Rose.Data.DataColor] ");
            if (f is { Kind: LuaFieldKind.Asset, Start: AssetKind and not AssetKind.Unknown }) sb.Append($"[global::Rose.Data.DataKind(global::Rose.AssetKind.{f.Start})] ");
            foreach (var was in f.Was) sb.Append($"[global::Rose.Data.DataWas({Text(was)})] ");
            sb.Append($"public {TypeOf(f)} {Name(f.Name)}{(StartOf(f) is { } start ? " = " + start : "")};\n");
        }
        sb.Append("#line 1\n");
        if (script.RunsOn is { } on) sb.Append($"    public override global::Rose.Scenes.RunsOn RunsOn => global::Rose.Scenes.RunsOn.{on};\n");
        if (script.RunsWhilePaused is { } paused) sb.Append($"    public override bool RunsWhilePaused => {(paused ? "true" : "false")};\n");
        return sb.Append("}\n").ToString();
    }

    private static string TypeOf(LuaField f) => f.Kind switch
    {
        LuaFieldKind.Number => "float",
        LuaFieldKind.Whole => "int",
        LuaFieldKind.Switch => "bool",
        LuaFieldKind.Text => "string",
        LuaFieldKind.Two => "global::System.Numerics.Vector2",
        LuaFieldKind.Three => "global::System.Numerics.Vector3",
        LuaFieldKind.Four => "global::System.Numerics.Vector4",
        LuaFieldKind.Choice => "global::" + f.Start!.GetType().FullName,
        LuaFieldKind.Asset => "global::Rose.AssetId",
        LuaFieldKind.Data => f.Start + "?",
        _ => $"global::System.Collections.Generic.List<{TypeOf(f.Of!).TrimEnd('?')}>",
    };

    private static string? StartOf(LuaField f) => f.Start switch
    {
        _ when f.Kind is LuaFieldKind.Asset or LuaFieldKind.Data => null,
        null => "new()",
        float n => Number(n),
        int n => n.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        string s => Text(s),
        Vector2 v => $"new({Number(v.X)}, {Number(v.Y)})",
        Vector3 v => $"new({Number(v.X)}, {Number(v.Y)}, {Number(v.Z)})",
        Vector4 v => $"new({Number(v.X)}, {Number(v.Y)}, {Number(v.Z)}, {Number(v.W)})",
        Enum e => $"({TypeOf(f)})({Convert.ToInt64(e, CultureInfo.InvariantCulture)})",
        _ => null,
    };

    private static string Number(float f) => float.IsNaN(f) ? "float.NaN" : float.IsInfinity(f) ? f > 0 ? "float.PositiveInfinity" : "float.NegativeInfinity" : f.ToString("R", CultureInfo.InvariantCulture) + "f";
    private static string Text(string s) => SymbolDisplay.FormatLiteral(s, quote: true);
    private static string Name(string s) => SyntaxFacts.GetKeywordKind(s) == SyntaxKind.None ? s : "@" + s;
}
