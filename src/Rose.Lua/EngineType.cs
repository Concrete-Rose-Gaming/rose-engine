using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lua;
using Rose.Scenes;

namespace Rose.Scripting;

/// <summary>What Lua passed to a method, without what comes before.</summary>
internal readonly struct Arguments(LuaFunctionExecutionContext context, int skip)
{
    public int Count => Math.Max(0, context.ArgumentCount - skip);
    public LuaValue this[int i] => i < Count ? context.GetArgument(skip + i) : LuaValue.Nil;
    /// <summary>Leaving out an argument in the middle is nil, which then is what the method takes when it is not there.</summary>
    public bool Has(int i) => this[i].Type != LuaValueType.Nil;
    public Arguments Skip(int more) => new(context, skip + more);
    public override string ToString()
    {
        var all = new string[Count];
        for (var i = 0; i < all.Length; i++) all[i] = Values.NameOf(this[i]);
        return string.Join(", ", all);
    }
}

/// <summary>A field or property.</summary>
internal sealed class EngineValue(MemberInfo member)
{
    private readonly Type _type = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
    private Func<LuaWorld, object?, LuaValue>? _get;
    private Action<LuaWorld, object?, LuaValue>? _set;

    public string Name => member.Name;
    public bool CanSet => member is FieldInfo { IsInitOnly: false, IsLiteral: false }
        || member is PropertyInfo { SetMethod: { IsPublic: true } set } && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));

    public LuaValue Get(LuaWorld world, object? of) => (_get ??= MakeGet())(world, of);
    public void Set(LuaWorld world, object? of, LuaValue value) => (_set ??= MakeSet())(world, of, value);

    private Expression Access(Expression of)
    {
        var isStatic = member is FieldInfo { IsStatic: true } || member is PropertyInfo p && p.GetMethod!.IsStatic;
        return Expression.MakeMemberAccess(isStatic ? null : EngineMembers.Typed(of, member.DeclaringType!), member);
    }

    private Func<LuaWorld, object?, LuaValue> MakeGet()
    {
        var (world, of) = (Expression.Parameter(typeof(LuaWorld)), Expression.Parameter(typeof(object)));
        return Expression.Lambda<Func<LuaWorld, object?, LuaValue>>(EngineMembers.ToLua(world, Access(of)), world, of).Compile();
    }

    private Action<LuaWorld, object?, LuaValue> MakeSet()
    {
        var (world, of, value) = (Expression.Parameter(typeof(LuaWorld)), Expression.Parameter(typeof(object)), Expression.Parameter(typeof(LuaValue)));
        return Expression.Lambda<Action<LuaWorld, object?, LuaValue>>(Expression.Assign(Access(of), EngineMembers.ToSharp(world, value, _type)), world, of, value).Compile();
    }
}

/// <summary>One way to call a method, or to make a new thing.</summary>
internal sealed class EngineCall
{
    private readonly MethodBase _method;
    private readonly ParameterInfo[] _parameters;
    private Func<LuaWorld, object?, Arguments, LuaValue>? _run;

    public EngineCall(MethodBase method)
    {
        (_method, _parameters) = (method, method.GetParameters());
        Required = _parameters.TakeWhile(p => !p.IsOptional).Count();
        if (!method.IsGenericMethodDefinition) return;
        var kind = method.GetGenericArguments()[0];
        TypeAt = Array.FindIndex(_parameters, p => p.ParameterType == kind);
    }

    public int Required { get; }
    public int Most => _parameters.Length;
    public bool IsGeneric => _method.IsGenericMethodDefinition;
    /// <summary>For a generic method: which argument says what the type is. -1 when it is named, as in <c>object:Get(Sprite)</c>.</summary>
    public int TypeAt { get; }

    public LuaValue Run(LuaWorld world, object? of, Arguments arguments) => (_run ??= Make())(world, of, arguments);

    public int Fits(LuaWorld world, Arguments arguments)
    {
        if (arguments.Count < Required || arguments.Count > Most) return 0;
        var sum = 1;
        for (var i = 0; i < arguments.Count; i++)
        {
            var fit = !arguments.Has(i) && _parameters[i].IsOptional ? 1 : Values.Fits(world, arguments[i], _parameters[i].ParameterType);
            if (fit == 0) return 0;
            sum += fit;
        }
        return sum;
    }

    /// <summary>A generic method for one type. Kept with the type, so that those of a script go when the script does.</summary>
    public EngineCall? Of(Type type)
    {
        var all = Made.GetValue(type, static _ => new());
        return all.GetOrAdd((MethodInfo)_method, static (m, t) =>
        {
            try { return new EngineCall(m.MakeGenericMethod(t)); }
            catch (ArgumentException) { return null; }
        }, type);
    }

    private static readonly ConditionalWeakTable<Type, ConcurrentDictionary<MethodInfo, EngineCall?>> Made = new();

    private Func<LuaWorld, object?, Arguments, LuaValue> Make()
    {
        var (world, of, arguments) = (Expression.Parameter(typeof(LuaWorld)), Expression.Parameter(typeof(object)), Expression.Parameter(typeof(Arguments)));
        var given = new Expression[_parameters.Length];
        for (var i = 0; i < given.Length; i++)
        {
            var type = _parameters[i].ParameterType;
            given[i] = EngineMembers.ToSharp(world, Expression.Property(arguments, "Item", Expression.Constant(i)), type);
            if (!_parameters[i].IsOptional) continue;
            Expression otherwise = _parameters[i].DefaultValue is { } d and not DBNull ? Expression.Convert(Expression.Constant(d), type) : Expression.Default(type);
            given[i] = Expression.Condition(Expression.Call(arguments, nameof(Arguments.Has), null, Expression.Constant(i)), given[i], otherwise);
        }
        Expression call = _method switch
        {
            ConstructorInfo c => Expression.New(c, given),
            MethodInfo { IsStatic: true } m => Expression.Call(m, given),
            _ => Expression.Call(EngineMembers.Typed(of, _method.DeclaringType!), (MethodInfo)_method, given),
        };
        var body = call.Type == typeof(void) ? Expression.Block(call, Expression.Default(typeof(LuaValue))) : EngineMembers.ToLua(world, call);
        return Expression.Lambda<Func<LuaWorld, object?, Arguments, LuaValue>>(body, world, of, arguments).Compile();
    }

    public override string ToString()
    {
        var parts = _parameters.Select(p => $"{p.Name}: {Values.NameOf(p.ParameterType)}{(p.IsOptional ? ", if you like" : "")}");
        return $"({string.Join("; ", IsGeneric && TypeAt < 0 ? parts.Prepend("a kind, such as Sprite") : parts)})";
    }
}

/// <summary>
/// What Lua can do with a type of the engine or of a script in C#: its public fields, properties and methods, under the names they have
/// in C#. The code that reaches one is made the first time that it is used.
/// </summary>
internal sealed class EngineMembers
{
    private static readonly ConditionalWeakTable<Type, EngineMembers> All = new();
    public static EngineMembers Of(Type type) => All.GetValue(type, static t => new EngineMembers(t));

    public Dictionary<string, EngineValue> Values { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, EngineValue> Statics { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<EngineCall>> Methods { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<EngineCall>> StaticMethods { get; } = new(StringComparer.Ordinal);
    public List<EngineCall> Constructors { get; } = new();

    private EngineMembers(Type type)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        // Input, Audio and Debug are for scripts alone.
        static bool Reached(MethodBase? m) => m is not null && (m.IsPublic || (m.IsFamily && m.DeclaringType == typeof(Behaviour)));
        foreach (var f in type.GetFields(Any))
            if (f.IsPublic && Passes(f.FieldType)) (f.IsStatic ? Statics : Values).TryAdd(f.Name, new EngineValue(f));
        foreach (var p in type.GetProperties(Any))
            if (Reached(p.GetMethod) && p.GetIndexParameters().Length == 0 && Passes(p.PropertyType)) (p.GetMethod!.IsStatic ? Statics : Values).TryAdd(p.Name, new EngineValue(p));
        foreach (var m in type.GetMethods(Any))
        {
            if (!Reached(m) || (m.IsSpecialName && !m.Name.StartsWith("op_", StringComparison.Ordinal)) || m.DeclaringType == typeof(object) || m.DeclaringType == typeof(LuaBehaviour)
                || m.GetBaseDefinition().DeclaringType == typeof(object) || m.Name.StartsWith("Visit", StringComparison.Ordinal) || m.Name.Contains('<')) continue;
            if (!m.GetParameters().All(p => Passes(p.ParameterType)) || !(m.ReturnType == typeof(void) || Passes(m.ReturnType))) continue;
            if (m.IsGenericMethodDefinition && m.GetGenericArguments().Length != 1) continue;
            var all = m.IsStatic ? StaticMethods : Methods;
            if (!all.TryGetValue(m.Name, out var list)) all[m.Name] = list = new();
            list.Add(new EngineCall(m));
        }
        if (type.IsAbstract) return;
        foreach (var c in type.GetConstructors())
            if (c.GetParameters().All(p => Passes(p.ParameterType))) Constructors.Add(new EngineCall(c));
    }

    /// <summary>What only C# can hold is not shown to Lua.</summary>
    private static bool Passes(Type t) => !t.IsByRef && !t.IsPointer && !t.IsByRefLike && !t.IsFunctionPointer && t != typeof(nint) && t != typeof(nuint) && !typeof(Delegate).IsAssignableFrom(t);

    public static Expression Typed(Expression of, Type type) => type.IsValueType ? Expression.Unbox(of, type) : Expression.Convert(of, type);
    public static Expression ToLua(Expression world, Expression value) => Expression.Invoke(Expression.Field(null, typeof(Convert<>).MakeGenericType(value.Type), "From"), world, value);
    public static Expression ToSharp(Expression world, Expression value, Type type) => Expression.Invoke(Expression.Field(null, typeof(Convert<>).MakeGenericType(type), "To"), world, value);

    /// <summary>The name that somebody probably meant, for a message.</summary>
    public static string Meant(string wrong, IEnumerable<string> names)
    {
        var best = names.Distinct().Select(n => (Name: n, Off: Distance(wrong.ToLowerInvariant(), n.ToLowerInvariant()))).Where(n => n.Off <= Math.Min(2, wrong.Length / 3)).OrderBy(n => n.Off).FirstOrDefault().Name;
        return best is null ? "" : $" Did you mean '{best}'?";
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++) (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[^1];
    }
}
