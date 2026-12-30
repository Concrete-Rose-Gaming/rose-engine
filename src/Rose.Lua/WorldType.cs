using System.Collections;
using System.Numerics;
using Lua;

namespace Rose.Scripting;

/// <summary>A type in one <see cref="LuaWorld"/>: the metatable of its things, and its methods as functions.</summary>
internal sealed class WorldType
{
    private readonly LuaWorld _world;
    private readonly Dictionary<string, LuaFunction> _functions = new(StringComparer.Ordinal), _statics = new(StringComparer.Ordinal);

    public Type Type { get; }
    public EngineMembers Members { get; }
    public LuaTable Metatable { get; } = new();

    public WorldType(LuaWorld world, Type type)
    {
        (_world, Type, Members) = (world, type, EngineMembers.Of(type));
        Metatable["__metatable"] = false;
        if (typeof(LuaBehaviour).IsAssignableFrom(type)) ForScripts();
        else if (Values.IsList(type)) ForLists();
        else ForThings();
        On("__tostring", c => (Target(c.GetArgument(0))?.ToString() ?? "nil"));
        On("__eq", c => Equals(Target(c.GetArgument(0)), Target(c.GetArgument(1))));
    }

    private void On(string what, Func<LuaFunctionExecutionContext, LuaValue> does) =>
        Metatable[what] = new LuaFunction(what, (c, _) => new(c.Return(does(c))));

    internal static object? Target(LuaValue value) => value.Type != LuaValueType.UserData ? null : value.Read<ILuaUserData>() is Box box ? box.Object : value.Read<ILuaUserData>();

    private static string Key(LuaFunctionExecutionContext c) => c.GetArgument(1) is { Type: LuaValueType.String } key ? key.Read<string>()
        : throw new LuaMistake($"{Values.NameOf(c.GetArgument(0))} is no list, so it has nothing at {Values.NameOf(c.GetArgument(1))}");

    // ---- things of the engine ----

    private void ForThings()
    {
        Func<LuaValue, string, LuaValue>? quick =
            Type == typeof(Vector2) ? static (v, key) => v.Read<ILuaUserData>() is not Box<Vector2> { Value: var a } ? LuaValue.Nil : key switch { "X" => Values.Number(a.X), "Y" => Values.Number(a.Y), _ => LuaValue.Nil }
            : Type == typeof(Vector3) ? static (v, key) => v.Read<ILuaUserData>() is not Box<Vector3> { Value: var a } ? LuaValue.Nil : key switch { "X" => Values.Number(a.X), "Y" => Values.Number(a.Y), "Z" => Values.Number(a.Z), _ => LuaValue.Nil }
            : null;
        On("__index", c =>
        {
            var key = Key(c);
            if (quick is not null && quick(c.GetArgument(0), key) is { Type: not LuaValueType.Nil } number) return number;
            if (Members.Values.TryGetValue(key, out var value)) return value.Get(_world, Target(c.GetArgument(0)));
            return Function(key) ?? throw new LuaMistake($"a {Type.Name} has no '{key}'.{EngineMembers.Meant(key, Members.Values.Keys.Concat(Members.Methods.Keys))}");
        });
        On("__newindex", c =>
        {
            var key = Key(c);
            if (Type.IsValueType) throw new LuaMistake($"a part of a {Type.Name} cannot be changed by itself. Put a whole new {Type.Name} in its place, such as {Whole()}");
            if (!Members.Values.TryGetValue(key, out var value)) throw new LuaMistake($"a {Type.Name} has no '{key}' to set.{EngineMembers.Meant(key, Members.Values.Keys)}");
            Set(value, Target(c.GetArgument(0)), c.GetArgument(2));
            return LuaValue.Nil;
        });
        if (Type == typeof(Vector2)) Arithmetic<Vector2>(static (a, b) => a + b, static (a, b) => a - b, static (a, b) => a * b, static (a, b) => a / b, static f => new(f));
        else if (Type == typeof(Vector3)) Arithmetic<Vector3>(static (a, b) => a + b, static (a, b) => a - b, static (a, b) => a * b, static (a, b) => a / b, static f => new(f));
        else if (Type == typeof(Vector4)) Arithmetic<Vector4>(static (a, b) => a + b, static (a, b) => a - b, static (a, b) => a * b, static (a, b) => a / b, static f => new(f));
        else
            foreach (var (name, op) in new[] { ("__add", "op_Addition"), ("__sub", "op_Subtraction"), ("__mul", "op_Multiply"), ("__div", "op_Division") })
                if (Members.StaticMethods.TryGetValue(op, out var calls)) On(name, c => Pick(op, calls, null, new Arguments(c, 0)));
        // Several values of an enum at once, such as what was in the way.
        if (Type.IsEnum)
            _functions["Has"] = new LuaFunction("Has", (c, _) => new(c.Return(Target(c.GetArgument(0)) is Enum all && Target(c.GetArgument(1)) is Enum one && one.GetType() == all.GetType()
                ? all.HasFlag(one) : throw new LuaMistake($"Has takes a {Type.Name}, as in {Type.Name.ToLowerInvariant()}:Has({Type.Name}.{Enum.GetNames(Type)[^1]})"))));
    }

    private string Whole() => Type == typeof(Vector3) ? "object.Position = Vector3(1, 2, 3)" : $"{Type.Name}(...)";

    private void Set(EngineValue value, object? of, LuaValue to)
    {
        if (!value.CanSet) throw new LuaMistake($"'{value.Name}' can be read, but not set");
        try { value.Set(_world, of, to); }
        catch (LuaMistake ex) { throw new LuaMistake($"{value.Name}: {ex.Message}"); }
    }

    private void Arithmetic<T>(Func<T, T, T> add, Func<T, T, T> less, Func<T, T, T> times, Func<T, T, T> by, Func<float, T> all) where T : struct
    {
        // A number stands for one the same in every direction, but only where that makes sense: to multiply and divide.
        T Get(LuaValue v, bool number, string what) => v.Type == LuaValueType.UserData && v.Read<ILuaUserData>() is Box<T> box ? box.Value
            : number && v.Type == LuaValueType.Number ? all((float)v.Read<double>())
            : throw new LuaMistake($"cannot {what} a {typeof(T).Name} and {Values.NameOf(v)}");
        LuaValue Made(T v) => LuaValue.FromUserData(new Box<T>(v, Metatable));
        On("__add", c => Made(add(Get(c.GetArgument(0), false, "add"), Get(c.GetArgument(1), false, "add"))));
        On("__sub", c => Made(less(Get(c.GetArgument(0), false, "subtract"), Get(c.GetArgument(1), false, "subtract"))));
        On("__mul", c => Made(times(Get(c.GetArgument(0), true, "multiply"), Get(c.GetArgument(1), true, "multiply"))));
        On("__div", c => Made(by(Get(c.GetArgument(0), true, "divide"), Get(c.GetArgument(1), true, "divide"))));
        On("__unm", c => Made(times(Get(c.GetArgument(0), false, "negate"), all(-1))));
    }

    // ---- scripts ----

    /// <summary>A script finds its fields, then its own functions, then what every script has, and last what it remembers.</summary>
    private void ForScripts()
    {
        On("__index", c =>
        {
            var me = (LuaBehaviour)c.GetArgument(0).Read<ILuaUserData>();
            if (c.GetArgument(1) is not { Type: LuaValueType.String } name) return me.Memory[c.GetArgument(1)];
            var key = name.Read<string>();
            if (Members.Values.TryGetValue(key, out var value)) return value.Get(_world, me);
            if (_world.ClassOf(Type).Table[key] is { Type: not LuaValueType.Nil } own) return own;
            return Function(key) ?? me.Memory[key];
        });
        On("__newindex", c =>
        {
            var me = (LuaBehaviour)c.GetArgument(0).Read<ILuaUserData>();
            if (c.GetArgument(1) is not { Type: LuaValueType.String } name)
            {
                me.Memory[c.GetArgument(1)] = c.GetArgument(2);
                return LuaValue.Nil;
            }
            var key = name.Read<string>();
            if (Members.Values.TryGetValue(key, out var value)) Set(value, me, c.GetArgument(2));
            else if (Members.Methods.ContainsKey(key) || _world.ClassOf(Type).Table[key].Type != LuaValueType.Nil)
                throw new LuaMistake($"'{key}' is a function of this script already. Give what it should remember another name");
            else me.Memory[key] = c.GetArgument(2);
            return LuaValue.Nil;
        });
    }

    // ---- lists ----

    /// <summary>A list in a field stays the engine's own, so that changing it changes the field. It counts from 1, as everything in Lua.</summary>
    private void ForLists()
    {
        var of = Type.GetGenericArguments()[0];
        static IList Me(LuaFunctionExecutionContext c) => Target(c.GetArgument(0)) as IList ?? throw new LuaMistake("call it with a colon, as in list:Add(...)");
        int At(LuaValue v, int count)
        {
            if (v.Type != LuaValueType.Number) throw Values.Wrong(v, typeof(int));
            var d = v.Read<double>();
            return d >= 1 && d <= count && d == Math.Floor(d) ? (int)d - 1 : throw new LuaMistake($"the list has {count}, and nothing at {d}");
        }
        void Method(string name, Func<LuaFunctionExecutionContext, IList, LuaValue> does) => _functions[name] = new LuaFunction(name, (c, _) => new(c.Return(does(c, Me(c)))));
        Method("Add", (c, list) => { list.Add(Values.To(_world, c.GetArgument(1), of)); return LuaValue.Nil; });
        Method("Insert", (c, list) => { list.Insert(At(c.GetArgument(1), list.Count + 1), Values.To(_world, c.GetArgument(2), of)); return LuaValue.Nil; });
        Method("RemoveAt", (c, list) => { list.RemoveAt(At(c.GetArgument(1), list.Count)); return LuaValue.Nil; });
        Method("Remove", (c, list) => { list.Remove(Values.To(_world, c.GetArgument(1), of)); return LuaValue.Nil; });
        Method("Contains", (c, list) => list.Contains(Values.To(_world, c.GetArgument(1), of)));
        Method("Clear", (_, list) => { list.Clear(); return LuaValue.Nil; });
        On("__len", c => Me(c).Count);
        On("__index", c =>
        {
            var (list, key) = (Me(c), c.GetArgument(1));
            if (key.Type == LuaValueType.Number) return key.Read<double>() is var d && d >= 1 && d <= list.Count && d == Math.Floor(d) ? Values.From(_world, list[(int)d - 1]) : LuaValue.Nil;
            if (key.Type == LuaValueType.String && key.Read<string>() == "Count") return list.Count;
            return key.Type == LuaValueType.String && _functions.TryGetValue(key.Read<string>(), out var f) ? f : throw new LuaMistake($"a list has no '{key}'.{EngineMembers.Meant(key.ToString(), _functions.Keys)}");
        });
        On("__newindex", c =>
        {
            var list = Me(c);
            var (at, value) = (At(c.GetArgument(1), list.Count + 1), Values.To(_world, c.GetArgument(2), of));
            if (at == list.Count) list.Add(value);
            else list[at] = value;
            return LuaValue.Nil;
        });
        var next = new LuaFunction("next", (c, _) =>
        {
            var (list, i) = (Me(c), (int)c.GetArgument<double>(1));
            return new(i < list.Count ? c.Return(i + 1, Values.From(_world, list[i])) : c.Return(LuaValue.Nil));
        });
        foreach (var name in new[] { "__ipairs", "__pairs" })
            Metatable[name] = new LuaFunction(name, (c, _) => new(c.Return(next, c.GetArgument(0), 0)));
    }

    // ---- methods ----

    private LuaValue? Function(string name)
    {
        if (_functions.TryGetValue(name, out var made)) return made;
        if (!Members.Methods.TryGetValue(name, out var calls)) return null;
        return _functions[name] = new LuaFunction(name, (c, _) =>
        {
            var on = c.ArgumentCount > 0 ? Target(c.GetArgument(0)) : null;
            if (!Type.IsInstanceOfType(on)) throw new LuaMistake($"call {name} with a colon, as in thing:{name}(...), and not with a dot");
            return new(c.Return(Pick(name, calls, on, new Arguments(c, 1))));
        });
    }

    /// <summary>For <c>Vector3.Distance(a, b)</c> and <c>Key.Space</c>.</summary>
    public LuaValue? Static(string name)
    {
        if (Members.Statics.TryGetValue(name, out var value)) return value.Get(_world, null);
        if (_statics.TryGetValue(name, out var made)) return made;
        if (!Members.StaticMethods.TryGetValue(name, out var calls)) return null;
        return _statics[name] = new LuaFunction(name, (c, _) =>
        {
            // With a colon the class itself comes first.
            var skip = c.ArgumentCount > 0 && Target(c.GetArgument(0)) is TypeName ? 1 : 0;
            return new(c.Return(Pick(name, calls, null, new Arguments(c, skip))));
        });
    }

    public void SetStatic(string name, LuaValue to)
    {
        if (!Members.Statics.TryGetValue(name, out var value)) throw new LuaMistake($"{Type.Name} has no '{name}' to set.{EngineMembers.Meant(name, Members.Statics.Keys)}");
        Set(value, null, to);
    }

    public LuaValue New(Arguments arguments)
    {
        if (Members.Constructors.Count > 0 && (arguments.Count > 0 || !Type.IsValueType)) return Pick(Type.Name, Members.Constructors, null, arguments);
        return Type.IsValueType && !Type.IsEnum && arguments.Count == 0 ? Values.From(_world, Activator.CreateInstance(Type)) : throw new LuaMistake($"a {Type.Name} cannot be made with {Type.Name}(...)");
    }

    private LuaValue Pick(string name, List<EngineCall> calls, object? on, Arguments arguments)
    {
        EngineCall? best = null;
        var given = arguments;
        if (calls is [{ IsGeneric: false } only])
        {
            if (arguments.Count >= only.Required && arguments.Count <= only.Most) best = only;
        }
        else
        {
            var most = 0;
            foreach (var one in calls)
            {
                var (call, rest) = (one, arguments);
                if (one.IsGeneric)
                {
                    var type = one.TypeAt < 0 ? arguments.Count > 0 ? _world.TypeFrom(arguments[0]) : null
                        : Values.Plain(arguments[one.TypeAt]) is { } v and not (TypeName or LuaTable or LuaValue) ? v.GetType() : null;
                    if (type is null || one.Of(type) is not { } made) continue;
                    call = made;
                    if (one.TypeAt < 0) rest = arguments.Skip(1);
                }
                if (call.Fits(_world, rest) is var fit && fit > most) (best, given, most) = (call, rest, fit);
            }
        }
        if (best is null) throw new LuaMistake($"{name} takes {string.Join(" or ", calls)}, and got ({arguments})");
        try { return best.Run(_world, on, given); }
        catch (LuaMistake ex) when (!ex.Message.StartsWith(name + ": ", StringComparison.Ordinal)) { throw new LuaMistake($"{name}: {ex.Message}"); }
    }
}
