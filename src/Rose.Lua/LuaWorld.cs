using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Lua;
using Lua.Standard;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Scripting;

/// <summary>A script in Lua after its file was run once: its functions, its fields, and those functions that the engine calls.</summary>
internal sealed class LuaClass(string name, LuaTable table, List<LuaField> fields)
{
    public string Name => name;
    public LuaTable Table => table;
    public List<LuaField> Fields => fields;
    public LuaFunction?[] Hooks { get; } = new LuaFunction?[Enum.GetValues<Hook>().Length];
}

/// <summary>
/// The Lua of one scene: every script file is run in it once, and all components of the scene share it. The next scene begins with a new
/// one, so what goes along belongs into Scene.Progress, as in C#.
/// </summary>
internal sealed partial class LuaWorld
{
    /// <summary>A script that takes longer than this at one go never ends: the game would stand still for good.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(4);

    private static readonly ConditionalWeakTable<Scene, LuaWorld> OfScene = new();
    public static LuaWorld Of(Scene scene, Assembly scripts) => OfScene.GetValue(scene, _ => new LuaWorld(scripts, name => SourceIn(scripts, name)));

    private readonly Assembly? _scripts;
    private readonly Func<string, (string Name, string Text)?> _source;
    private readonly LuaState _lua = LuaState.Create();
    private readonly Dictionary<Type, WorldType> _types = new();
    private readonly Dictionary<Type, LuaValue> _typeNames = new();
    private readonly Dictionary<object, LuaValue> _enums = new();
    private readonly ConditionalWeakTable<object, Box> _boxes = new();
    private readonly Dictionary<LuaTable, LuaClass> _scriptTables = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, LuaValue> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, LuaClass> _classes = new();
    private readonly List<string> _running = new();
    private int _depth;
    private long _since;
    private bool _tooLong;

    public LuaTable Vector2 { get; }
    public LuaTable Vector3 { get; }
    public LuaTable Vector4 { get; }

    /// <param name="scripts">The compiled scripts, or null while a script is only looked at.</param>
    /// <param name="source">What is in the Lua file of a name.</param>
    public LuaWorld(Assembly? scripts, Func<string, (string Name, string Text)?> source)
    {
        (_scripts, _source) = (scripts, source);
        _lua.OpenBasicLibrary();
        _lua.OpenStringLibrary();
        _lua.OpenTableLibrary();
        _lua.OpenMathLibrary();
        _lua.OpenCoroutineLibrary();
        _lua.OpenBitwiseLibrary();
        _lua.OpenOperatingSystemLibrary();
        var all = _lua.Environment;
        // Files and other programs are no business of a game's script. The time is.
        foreach (var name in new[] { "dofile", "loadfile" }) all[name] = LuaValue.Nil;
        var os = all["os"].Read<LuaTable>();
        var time = new LuaTable();
        foreach (var name in new[] { "time", "clock", "date", "difftime" }) time[name] = os[name];
        all["os"] = time;

        (Vector2, Vector3, Vector4) = (TypeOf(typeof(Vector2)).Metatable, TypeOf(typeof(Vector3)).Metatable, TypeOf(typeof(Vector4)).Metatable);
        Give("print", c => { Log.Info(Joined(c)); return LuaValue.Nil; });
        Give("require", c => Require(Text(c, 0, "require")));
        GiveFields();

        // pcall would catch even that a script runs for ever, and go on with it.
        _lua.Environment["__go"] = new LuaFunction("pcall", (c, _) =>
        {
            if (_tooLong) throw TooLong();
            var all = c.Arguments.ToArray();
            // What went wrong in the engine comes with the name of a class of C# in it, which says nothing in Lua.
            if (all is [{ Type: LuaValueType.Boolean } ok, { Type: LuaValueType.String } why, ..] && !ok.Read<bool>()) all[1] = SharpName().Replace(why.Read<string>(), "$1$2", 1);
            return new(c.Return(all));
        });
        Do("local go, pcall_, xpcall_, resume = __go, pcall, xpcall, coroutine.resume\nfunction pcall(...) return go(pcall_(...)) end\n"
            + "function xpcall(...) return go(xpcall_(...)) end\nfunction coroutine.resume(...) return go(resume(...)) end\n__go = nil", "engine");

        var meta = new LuaTable();
        meta["__metatable"] = false;
        meta["__index"] = new LuaFunction("__index", (c, _) => new(c.Return(c.GetArgument(1) is { Type: LuaValueType.String } name && FindType(name.Read<string>()) is { } type ? NameOf(type) : LuaValue.Nil)));
        all.Metatable = meta;

        _lua.SetHook(new LuaFunction("too long", (c, _) =>
        {
            if (_depth > 0 && Stopwatch.GetElapsedTime(_since) > Patience) _tooLong = true;
            return _tooLong ? throw TooLong() : new(c.Return());
        }), "", 100_000);
    }

    /// <summary>
    /// The interpreter keeps what it last ran with, to use again: that would keep scripts alive that were replaced. So it runs something
    /// else, as deep as scripts that call each other may have been.
    /// </summary>
    public static void Forget()
    {
        var lua = LuaState.Create();
        var depth = 0;
        lua.Environment["again"] = new LuaFunction("again", (c, _) =>
        {
            if (++depth < 16) c.State.CallAsync(c.State.Environment["go"], []).GetAwaiter().GetResult();
            return new(c.Return());
        });
        lua.DoStringAsync("function go() again() end go()", "@forget").GetAwaiter().GetResult();
    }

    private static LuaMistake TooLong() => new($"it did not come to an end in {Patience.TotalSeconds:0} seconds. Look for a loop that goes on for ever");

    internal void Give(string name, Func<LuaFunctionExecutionContext, LuaValue> does) => _lua.Environment[name] = new LuaFunction(name, (c, _) => new(c.Return(does(c))));

    internal static string Text(LuaFunctionExecutionContext c, int at, string what) => c.ArgumentCount > at && c.GetArgument(at) is { Type: LuaValueType.String } t ? t.Read<string>() : throw new LuaMistake($"{what} takes a text");

    private static string Joined(LuaFunctionExecutionContext c)
    {
        var parts = new string[c.ArgumentCount];
        for (var i = 0; i < parts.Length; i++) parts[i] = c.GetArgument(i) is { Type: LuaValueType.UserData } v ? WorldType.Target(v)?.ToString() ?? "" : c.GetArgument(i).ToString();
        return string.Join(" ", parts);
    }

    // ---- files ----

    /// <summary>Another script can be asked for by its last name alone, when it is in a namespace.</summary>
    private static (string, string)? SourceIn(Assembly scripts, string name)
    {
        var all = scripts.GetCustomAttributes<LuaSourceAttribute>().ToList();
        return (all.Find(s => s.Name == name) ?? all.Find(s => s.Name.EndsWith("." + name, StringComparison.Ordinal))) is { } found ? (found.Name, found.Text) : null;
    }

    private LuaValue Do(string text, string name)
    {
        try { return Call(_lua.Load(text, "@" + name + ".lua"), []); }
        catch (LuaCompileException ex) { throw new ScriptException(ex.MessageWithNearToken, name + ".lua", ex.Position.Line, ex); }
    }

    /// <summary>What a file returns. It is run the first time that somebody asks for it.</summary>
    internal LuaValue Require(string name)
    {
        if (_files.TryGetValue(name, out var had)) return had;
        var (full, text) = _source(name) ?? throw new LuaMistake($"there is no {name}.lua in Scripts");
        if (full != name) return _files[name] = Require(full);
        if (_running.Contains(name)) throw new LuaMistake($"{name}.lua needs itself, by way of what it requires");
        _running.Add(name);
        try { return _files[name] = Do(text, name[(name.LastIndexOf('.') + 1)..]); }
        finally { _running.RemoveAt(_running.Count - 1); }
    }

    /// <summary>The script that a file is, or null when it is only something for others to require.</summary>
    internal LuaClass? ScriptIn(string name) => Require(name) is { Type: LuaValueType.Table } made && _scriptTables.TryGetValue(made.Read<LuaTable>(), out var script) ? script : null;

    public LuaClass ClassOf(Type type)
    {
        if (_classes.TryGetValue(type, out var known)) return known;
        var made = ScriptIn(type.FullName!) ?? throw new LuaMistake($"{type.Name}.lua is no script");
        foreach (var hook in Enum.GetValues<Hook>())
            if (made.Table[hook.ToString()].TryRead<LuaFunction>(out var f)) made.Hooks[(int)hook] = f;
        return _classes[type] = made;
    }

    public bool IsScript(LuaTable table) => _scriptTables.ContainsKey(table);

    // ---- types ----

    // Those that scripts in C# have without a using of their own: see ScriptCompiler.Usings.
    private static readonly Dictionary<string, Type> Engine = new[] { typeof(AssetId).Assembly, typeof(Input).Assembly, typeof(Scene).Assembly }.SelectMany(a => a.GetExportedTypes())
        .Where(t => !t.IsNested && !t.IsGenericTypeDefinition && t.Namespace is "Rose" or "Rose.Data" or "Rose.Render" or "Rose.Scenes" && !typeof(Attribute).IsAssignableFrom(t) && !typeof(Delegate).IsAssignableFrom(t))
        .Concat([typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(Quaternion)]).GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    internal static bool IsEngineName(string name) => Engine.ContainsKey(name);

    public Type? FindType(string name)
    {
        if (Engine.TryGetValue(name, out var type)) return type;
        // Scripts of the game in either language, those in a namespace by their last name too.
        if (_scripts?.GetType(name) is { IsPublic: true } own) return own;
        return _scripts is not null && DataTypes.TryFind(name, out var found, out _) && found.Assembly == _scripts ? found : null;
    }

    public Type? FindEnum(string fullName) => Engine.Values.FirstOrDefault(t => t.IsEnum && t.FullName == fullName) ?? (_scripts?.GetType(fullName) is { IsEnum: true } own ? own : null);

    /// <summary>For <c>Get(Sprite)</c>: the class, a script's own table, or a name in quotes.</summary>
    public Type? TypeFrom(LuaValue value) => value.Type switch
    {
        LuaValueType.UserData when WorldType.Target(value) is TypeName name => name.Type,
        LuaValueType.Table when _scriptTables.TryGetValue(value.Read<LuaTable>(), out var script) => FindType(script.Name),
        LuaValueType.String => FindType(value.Read<string>()) ?? throw new LuaMistake($"there is nothing called '{value.Read<string>()}'.{EngineMembers.Meant(value.Read<string>(), DataTypes.All.Select(t => t.Type.Name))}"),
        _ => null,
    };

    public WorldType TypeOf(Type type) => _types.TryGetValue(type, out var known) ? known : _types[type] = new WorldType(this, type);

    /// <summary>The same thing is the same in Lua each time, so it can be compared, and be a key of a table.</summary>
    public LuaValue BoxOf(object thing) => LuaValue.FromUserData(_boxes.TryGetValue(thing, out var had) ? had : _boxes.GetValue(thing, t => new Box<object>(t, TypeOf(t.GetType()).Metatable)));

    public LuaValue EnumBox(object value) => _enums.TryGetValue(value, out var had) ? had : _enums[value] = LuaValue.FromUserData(new Box<object>(value, TypeOf(value.GetType()).Metatable));

    private LuaValue NameOf(Type type)
    {
        if (_typeNames.TryGetValue(type, out var had)) return had;
        var meta = new LuaTable();
        var of = TypeOf(type);
        // Functions of a script that belong to it as a whole, as in Turret.Count.
        LuaTable? Script() => typeof(LuaBehaviour).IsAssignableFrom(type) && !type.IsAbstract ? ClassOf(type).Table : null;
        meta["__metatable"] = false;
        meta["__index"] = new LuaFunction("__index", (c, _) =>
        {
            if (c.GetArgument(1) is not { Type: LuaValueType.String } name) throw new LuaMistake($"{type.Name} is no list");
            var key = name.Read<string>();
            if (Script() is { } script) return new(c.Return(script[key]));
            return new(c.Return(of.Static(key) ?? throw new LuaMistake($"{type.Name} has no '{key}'.{EngineMembers.Meant(key, of.Members.Statics.Keys.Concat(of.Members.StaticMethods.Keys))}"
                + (of.Members.Methods.ContainsKey(key) || of.Members.Values.ContainsKey(key) ? $" Each {type.Name} has one, but {type.Name} itself has not" : ""))));
        });
        meta["__newindex"] = new LuaFunction("__newindex", (c, _) =>
        {
            if (Script() is { } script) script[c.GetArgument(1)] = c.GetArgument(2);
            else of.SetStatic(Text(c, 1, "a name"), c.GetArgument(2));
            return new(c.Return());
        });
        meta["__call"] = new LuaFunction(type.Name, (c, _) => new(c.Return(of.New(new Arguments(c, 1)))));
        meta["__tostring"] = new LuaFunction("__tostring", (c, _) => new(c.Return(type.Name)));
        return _typeNames[type] = LuaValue.FromUserData(new Box<TypeName>(new TypeName(type), meta));
    }

    // ---- running ----

    /// <summary>Call a function, and get the first thing it returns.</summary>
    /// <exception cref="ScriptException">It went wrong, with the file and the line.</exception>
    public LuaValue Call(LuaFunction function, ReadOnlySpan<LuaValue> arguments)
    {
        var stack = _lua.Stack;
        var at = stack.Count;
        if (_depth++ == 0) (_since, _tooLong) = (Stopwatch.GetTimestamp(), false);
        try
        {
            _lua.Push(function);
            _lua.Push(arguments);
            var running = _lua.CallAsync(at, at);
            if (!running.IsCompleted) throw new InvalidOperationException("a script cannot wait here");
            return running.GetAwaiter().GetResult() > 0 ? stack[at] : LuaValue.Nil;
        }
        catch (LuaRuntimeException ex) { throw Explain(ex); }
        finally
        {
            _depth--;
            if (stack.Count > at) stack.PopUntil(at);
        }
    }

    [GeneratedRegex(@"([^\\/\t\n:<>]+\.lua):(\d+)")]
    private static partial Regex Place();

    [GeneratedRegex(@"^((?:[^\n:]+\.lua:\d+: )?)(?:Rose|System|Lua)\.[\w.]+(?:Exception|Mistake): ([^\n]*)(?:\n.*)?$", RegexOptions.Singleline)]
    private static partial Regex SharpName();

    /// <summary>The words of the mistake, and the line of the script that it is in.</summary>
    private static ScriptException Explain(LuaRuntimeException ex)
    {
        // One that came through another script, or through C#, says it best itself.
        if (ex.InnerException is ScriptException known) return known;
        var place = Place().Match(ex.LuaTraceback?.ToString() ?? "");
        var said = ex.InnerException switch
        {
            null => ex.ErrorObject.Type == LuaValueType.Nil ? ex.Message : ex.ErrorObject.ToString(),
            LuaMistake or LuaRuntimeException => ex.InnerException.Message,
            var other => other.GetType().Namespace?.StartsWith("Lua", StringComparison.Ordinal) == true ? other.Message : $"{other.GetType().Name}: {other.Message}",
        };
        // error("...") puts the place before what it says.
        if (Place().Match(said) is { Success: true, Index: 0 } own && said.Length > own.Length && said[own.Length] == ':') (place, said) = (own, said[(own.Length + 1)..].Trim());
        return place.Success ? new ScriptException(said, place.Groups[1].Value, int.Parse(place.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), ex) : new ScriptException(said, null, 0, ex);
    }
}
