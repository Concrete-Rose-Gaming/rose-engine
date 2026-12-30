using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Lua;
using Rose.Scenes;

namespace Rose.Scripting;

internal enum LuaFieldKind { Number, Whole, Switch, Text, Two, Three, Four, Choice, Asset, Data, List }

/// <summary>A field of a script, for the Inspector: from <c>Speed = 100</c>, or <c>Speed = Field(100, { Tip = "..." })</c>.</summary>
/// <param name="Start">What it is at first. For an asset its kind, for data the name of its class.</param>
/// <param name="Of">For a list: what is in it.</param>
internal sealed record LuaField(string Name, LuaFieldKind Kind, object? Start, LuaField? Of = null)
{
    public string? Tip { get; init; }
    public (float Min, float Max)? Range { get; init; }
    public bool Shared { get; init; }
    public bool Lines { get; init; }
    public bool Color { get; init; }
    public string[] Was { get; init; } = [];
    public int Line { get; init; }
}

/// <summary>What the editor has to know of a Lua file to make a component of it.</summary>
/// <param name="Script">False for a file that others only require.</param>
/// <param name="RunsOn">Where it says that it runs, or null.</param>
internal sealed record LuaFile(string Name, string Namespace, string Text, bool Script, IReadOnlyList<LuaField> Fields, RunsOn? RunsOn, bool? RunsWhilePaused, IReadOnlyList<string> Was)
{
    public string FullName => Namespace.Length > 0 ? $"{Namespace}.{Name}" : Name;
}

internal sealed partial class LuaWorld
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    internal static partial Regex Identifier();

    private void GiveFields()
    {
        Give("Script", c =>
        {
            if (c.ArgumentCount > 0 && c.GetArgument(0).Type is not (LuaValueType.Table or LuaValueType.Nil)) throw new LuaMistake("Script takes a table with the fields, as in Script { Speed = 100 }");
            var (table, fields) = (new LuaTable(), new List<LuaField>());
            if (c.ArgumentCount > 0 && c.GetArgument(0).TryRead<LuaTable>(out var given))
                foreach (var (key, value) in given)
                {
                    if (value.Type == LuaValueType.Nil) continue;
                    if (key.Type != LuaValueType.String) throw new LuaMistake("each field of a script needs a name, as in Script { Speed = 100 }");
                    var name = key.Read<string>();
                    try { fields.Add(Declared(value) with { Name = name }); }
                    catch (LuaMistake ex) { throw new LuaMistake($"{name}: {ex.Message}"); }
                }
            _scriptTables[table] = new LuaClass(_running.LastOrDefault() ?? "", table, fields);
            return table;
        });
        Give("Field", c => Made(c, c.ArgumentCount > 0 ? Declared(c.GetArgument(0)) : throw new LuaMistake("Field takes what it is at first, as in Field(100, { Tip = \"...\" })")));
        Give("Whole", c => Made(c, c.GetArgument(0) is { Type: LuaValueType.Number } n && n.Read<double>() is var d && d == Math.Floor(d) && Math.Abs(d) <= int.MaxValue
            ? new LuaField("", LuaFieldKind.Whole, (int)d) : throw new LuaMistake("Whole takes a whole number")));
        Give("Asset", c => Made(c, new LuaField("", LuaFieldKind.Asset, (c.ArgumentCount > 0 ? c.GetArgument(0) : LuaValue.Nil) switch
        {
            { Type: LuaValueType.Nil } => AssetKind.Unknown,
            { Type: LuaValueType.String } s when Enum.TryParse<AssetKind>(s.Read<string>(), out var kind) => kind,
            var v when WorldType.Target(v) is AssetKind kind => kind,
            _ => throw new LuaMistake($"Asset takes what kind it is, in quotes: {string.Join(", ", Enum.GetNames<AssetKind>().Skip(1))}"),
        })));
        Give("Data", c => Made(c, new LuaField("", LuaFieldKind.Data, c.GetArgument(0) is { Type: LuaValueType.String } s && s.Read<string>().Split('.').All(p => Identifier().IsMatch(p)) ? s.Read<string>()
            : WorldType.Target(c.GetArgument(0)) is TypeName t ? t.Type.FullName : throw new LuaMistake("Data takes the class of the data, such as Data(Material)"))));
        Give("List", c => Made(c, c.ArgumentCount > 0 && Declared(c.GetArgument(0)) is { Kind: not LuaFieldKind.List } of ? new LuaField("", LuaFieldKind.List, null, of)
            : throw new LuaMistake("List takes an example of what is in it: List(\"\") for texts, List(0) for numbers")));
    }

    private LuaValue Made(LuaFunctionExecutionContext c, LuaField field)
    {
        if (c.ArgumentCount > 1 && c.GetArgument(1).Type != LuaValueType.Nil)
        {
            if (!c.GetArgument(1).TryRead<LuaTable>(out var more)) throw new LuaMistake("what is said about a field comes in a table: { Tip = \"...\", Min = 0, Max = 10 }");
            float? min = null, max = null;
            foreach (var (key, value) in more)
            {
                if (value.Type == LuaValueType.Nil) continue;
                T Is<T>() => value.TryRead<T>(out var v) ? v : throw new LuaMistake($"{key} takes {Values.NameOf(typeof(T))}");
                switch (key.ToString())
                {
                    case "Tip": field = field with { Tip = Is<string>() }; break;
                    case "Min": min = (float)Is<double>(); break;
                    case "Max": max = (float)Is<double>(); break;
                    case "Shared": field = field with { Shared = Is<bool>() }; break;
                    case "Lines" when field.Kind == LuaFieldKind.Text: field = field with { Lines = Is<bool>() }; break;
                    case "Color" when field.Kind == LuaFieldKind.Three: field = field with { Color = Is<bool>() }; break;
                    case "Was": field = field with { Was = Names(value) }; break;
                    case "Lines" or "Color": throw new LuaMistake($"{key} is for {(key.ToString() == "Lines" ? "texts" : "a Vector3")}");
                    default: throw new LuaMistake($"a field has no '{key}'.{EngineMembers.Meant(key.ToString(), ["Tip", "Min", "Max", "Shared", "Lines", "Color", "Was"])}");
                }
            }
            if (min is not null || max is not null)
            {
                if (field.Kind is not (LuaFieldKind.Number or LuaFieldKind.Whole)) throw new LuaMistake("Min and Max are for numbers");
                field = field with { Range = min < max ? (min.Value, max!.Value) : throw new LuaMistake("Min and Max come together, the smaller one in Min") };
            }
        }
        return LuaValue.FromUserData(new Box<LuaField>(field, TypeOf(typeof(LuaField)).Metatable));
    }

    private static string[] Names(LuaValue value) => value.Type == LuaValueType.String ? [value.Read<string>()]
        : value.TryRead<LuaTable>(out var t) && t.All(e => e.Value.Type is LuaValueType.String or LuaValueType.Nil) ? t.Where(e => e.Value.Type == LuaValueType.String).Select(e => e.Value.Read<string>()).ToArray()
        : throw new LuaMistake("Was takes the name from before, or a table of several");

    private static LuaField Declared(LuaValue value) => value.Type switch
    {
        LuaValueType.Number => new("", LuaFieldKind.Number, (float)value.Read<double>()),
        LuaValueType.Boolean => new("", LuaFieldKind.Switch, value.Read<bool>()),
        LuaValueType.String => new("", LuaFieldKind.Text, value.Read<string>()),
        _ => WorldType.Target(value) switch
        {
            LuaField f => f,
            Vector2 v => new("", LuaFieldKind.Two, v),
            Vector3 v => new("", LuaFieldKind.Three, v),
            Vector4 v => new("", LuaFieldKind.Four, v),
            Enum e => new("", LuaFieldKind.Choice, e),
            _ => throw new LuaMistake($"{Values.NameOf(value)} cannot be a field. A field is a number, a text, true or false, a Vector2, Vector3 or Vector4, or made with Whole, Asset, Data or List"),
        },
    };

    // ---- looking at a file ----

    /// <summary>Run a file as the editor does, to see what fields it has. Throws a <see cref="ScriptException"/> with the line of a mistake.</summary>
    /// <param name="others">What is in the other Lua files, by name.</param>
    public static LuaFile Look(string name, Func<string, string?> others)
    {
        var text = others(name)!;
        var world = new LuaWorld(null, n => others(n) is { } t ? (n, t) : null);
        LuaClass? script;
        try { script = world.ScriptIn(name); }
        catch (LuaMistake ex) { throw new ScriptException(ex.Message, name + ".lua", 1, ex); }
        if (script is null)
        {
            // Without its last line a script would be left out, and nobody would know why.
            if (world._scriptTables.Values.Any(s => s.Name == name)) throw new ScriptException("the file has to end with a line that returns the script, such as: return " + name, name + ".lua", text.TrimEnd().Count(c => c == '\n') + 1);
            return new LuaFile(name, "", text, false, [], null, null, []);
        }

        ScriptException Wrong(string message, int line) => new(message, name + ".lua", line);
        int LineOf(string pattern) => Regex.Match(text, pattern) is { Success: true } m ? text.AsSpan(0, m.Index).Count('\n') + 1 : 1;
        LuaValue Said(string what) => script.Table[what];
        if (!Identifier().IsMatch(name)) throw Wrong($"'{name}' cannot be the name of a script: use letters and digits, starting with a letter", 1);

        // A table forgets the order that its fields were written in, and the Inspector should not.
        var from = Regex.Match(text, @"\bScript\b") is { Success: true } start ? start.Index : 0;
        int Place(string field) => new Regex($@"(?<![\w.:]){Regex.Escape(field)}\s*=(?!=)").Match(text, from) is { Success: true } m ? m.Index : int.MaxValue;
        var fields = new List<LuaField>();
        foreach (var f in script.Fields.OrderBy(f => Place(f.Name)).ThenBy(f => f.Name, StringComparer.Ordinal))
        {
            var line = Place(f.Name) is var at && at < int.MaxValue ? text.AsSpan(0, at).Count('\n') + 1 : 1;
            if (!Identifier().IsMatch(f.Name)) throw Wrong($"'{f.Name}' cannot be the name of a field: use letters and digits, starting with a letter", line);
            if (f.Name == name || typeof(LuaBehaviour).GetMember(f.Name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy).Length > 0)
                throw Wrong($"'{f.Name}' means something else in every script already. Give the field another name", line);
            if (script.Table[f.Name].Type != LuaValueType.Nil) throw Wrong($"'{f.Name}' is a field and a function at once. Give one of them another name", LineOf($@"function\s+\w+[:.]{Regex.Escape(f.Name)}\b"));
            fields.Add(f with { Line = line });
        }
        // Lua is not strict about names, so a function that the engine would never call says nothing by itself.
        foreach (var (key, value) in script.Table)
            if (value.Type == LuaValueType.Function && key.ToString() is var function && !Enum.TryParse<Hook>(function, out _) && Enum.GetNames<Hook>().FirstOrDefault(h => h.Equals(function, StringComparison.OrdinalIgnoreCase)) is { } meant)
                throw Wrong($"the engine calls '{meant}', and not '{function}'", LineOf($@"[:.]{Regex.Escape(function)}\b"));

        var runsOn = Said("RunsOn") is { Type: not LuaValueType.Nil } on ? WorldType.Target(on) as RunsOn? ?? throw Wrong("RunsOn takes one of RunsOn.Server, RunsOn.Players and RunsOn.ServerAndOwner", LineOf(@"\.RunsOn\s*=")) : (RunsOn?)null;
        var paused = Said("RunsWhilePaused") is { Type: not LuaValueType.Nil } p ? p.Type == LuaValueType.Boolean ? p.Read<bool>() : throw Wrong("RunsWhilePaused takes true or false", LineOf(@"\.RunsWhilePaused\s*=")) : (bool?)null;
        var space = Said("Namespace") is { Type: not LuaValueType.Nil } s ? s.Type == LuaValueType.String && s.Read<string>().Split('.').All(part => Identifier().IsMatch(part)) ? s.Read<string>()
            : throw Wrong("Namespace takes a name, in quotes", LineOf(@"\.Namespace\s*=")) : "";
        string[] was;
        try { was = Said("Was") is { Type: not LuaValueType.Nil } w ? Names(w) : []; }
        catch (LuaMistake ex) { throw Wrong(ex.Message, LineOf(@"\.Was\s*=")); }
        return new LuaFile(name, space, text, true, fields, runsOn, paused, was);
    }
}
