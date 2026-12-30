using System.Collections;
using System.Numerics;
using Lua;
using Rose.Scenes;

namespace Rose.Scripting;

/// <summary>Something that Lua asked for and that cannot be: said in the words of the script, with its line added on the way out.</summary>
internal sealed class LuaMistake(string message) : Exception(message);

/// <summary>A thing of the engine in the hands of Lua. What it can do comes from <see cref="WorldType"/>.</summary>
internal abstract class Box(LuaTable metatable) : ILuaUserData
{
    public abstract object Object { get; }
    public abstract Type Type { get; }
    public LuaTable? Metatable { get => metatable; set => throw new LuaMistake("the metatable of a thing of the engine stays as it is"); }
    public Span<LuaValue> UserValues => default;
}

/// <summary>Values such as a Vector3 are kept as they are, without a second object around them.</summary>
internal sealed class Box<T>(T value, LuaTable metatable) : Box(metatable)
{
    public readonly T Value = value;
    public override object Object => Value!;
    public override Type Type => Value!.GetType();
}

/// <summary>A class or enum by its name, such as <c>Sprite</c> or <c>Key</c>.</summary>
internal sealed record TypeName(Type Type)
{
    public override string ToString() => Type.Name;
}

/// <summary>Values on their way between Lua and C#.</summary>
internal static class Values
{
    /// <summary>What Lua gets for a value whose type is only known now.</summary>
    public static LuaValue From(LuaWorld world, object? value) => value switch
    {
        null => LuaValue.Nil,
        LuaBehaviour lua => LuaValue.FromUserData(lua),
        string s => s,
        bool b => b,
        double d => d,
        float f => Number(f),
        int i => i,
        Vector2 v => LuaValue.FromUserData(new Box<Vector2>(v, world.TypeOf(typeof(Vector2)).Metatable)),
        Vector3 v => LuaValue.FromUserData(new Box<Vector3>(v, world.TypeOf(typeof(Vector3)).Metatable)),
        Vector4 v => LuaValue.FromUserData(new Box<Vector4>(v, world.TypeOf(typeof(Vector4)).Metatable)),
        long or uint or ulong or short or ushort or byte or sbyte => System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture),
        char c => c.ToString(),
        LuaValue v => v,
        Enum => world.EnumBox(value),
        IList when IsList(value.GetType()) => world.BoxOf(value),
        IEnumerable many when value is not IDictionary => Table(world, many),
        _ when value.GetType().IsValueType => LuaValue.FromUserData(new Box<object>(value, world.TypeOf(value.GetType()).Metatable)),
        _ => world.BoxOf(value),
    };

    /// <summary>
    /// 0.1 as a float is 0.10000000149 as a double, and in Lua all numbers are doubles. A script that says 0.1 means the same number as
    /// one in the Inspector, so it gets the shortest one that is the same float.
    /// </summary>
    public static double Number(float f)
    {
        var d = (double)f;
        if (d == Math.Floor(d) || Math.Abs(d) is > 1e15 or < 1e-15 || !float.IsFinite(f)) return d;
        var tidy = (double)(decimal)f;
        return (float)tidy == f ? tidy : d;
    }

    private static LuaTable Table(LuaWorld world, IEnumerable many)
    {
        var table = new LuaTable();
        var n = 0;
        foreach (var one in many) table[++n] = From(world, one);
        return table;
    }

    public static bool IsList(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);

    /// <summary>
    /// How well a value from Lua suits a parameter: 0 is not at all. It picks between methods of one name.
    /// </summary>
    public static int Fits(LuaWorld world, LuaValue value, Type type)
    {
        if (type == typeof(LuaValue)) return 1;
        var inner = Nullable.GetUnderlyingType(type);
        if (value.Type == LuaValueType.Nil) return inner is not null || !type.IsValueType ? 1 : 0;
        type = inner ?? type;
        if (type == typeof(object)) return 1;
        switch (value.Type)
        {
            case LuaValueType.Boolean: return type == typeof(bool) ? 10 : 0;
            case LuaValueType.String: return type == typeof(string) ? 10 : 0;
            case LuaValueType.Number:
                return type.IsEnum ? 0 : Type.GetTypeCode(type) switch
                {
                    TypeCode.Double => 10, TypeCode.Single => 9, TypeCode.Int64 => 8, TypeCode.Int32 => 7,
                    TypeCode.UInt32 or TypeCode.UInt64 or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Byte or TypeCode.SByte => 6, _ => 0,
                };
            case LuaValueType.UserData when value.Read<ILuaUserData>() is var data:
                var has = data is Box box ? box.Type : data.GetType();
                if (has == type) return 10;
                if (type.IsAssignableFrom(has)) return 5;
                return Implicit(has, type) is not null ? 3 : 0;
            case LuaValueType.Table: return type.IsArray || IsList(type) ? 5 : 0;
            default: return 0;
        }
    }

    private static System.Reflection.MethodInfo? Implicit(Type from, Type to)
    {
        foreach (var on in new[] { to, from })
            foreach (var m in on.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                if (m.Name == "op_Implicit" && m.ReturnType == to && m.GetParameters() is [var p] && p.ParameterType == from) return m;
        return null;
    }

    /// <summary>For a type that has no quick way of its own in <see cref="Convert{T}"/>.</summary>
    public static object? To(LuaWorld world, LuaValue value, Type type)
    {
        if (type == typeof(LuaValue)) return value;
        var inner = Nullable.GetUnderlyingType(type);
        if (value.Type == LuaValueType.Nil) return inner is not null || !type.IsValueType ? null : throw Wrong(value, type);
        type = inner ?? type;
        if (type == typeof(object)) return Plain(value);
        switch (value.Type)
        {
            case LuaValueType.Boolean when type == typeof(bool): return value.Read<bool>();
            case LuaValueType.String when type == typeof(string): return value.Read<string>();
            case LuaValueType.Number when !type.IsEnum && type.IsPrimitive && type != typeof(bool) && type != typeof(char):
                var number = value.Read<double>();
                if (type == typeof(double)) return number;
                if (type == typeof(float)) return (float)number;
                if (number != Math.Floor(number)) throw new LuaMistake($"{Text(number)} is not a whole number, which is needed here: use math.floor");
                try { return System.Convert.ChangeType(number, type, System.Globalization.CultureInfo.InvariantCulture); }
                catch (OverflowException) { throw new LuaMistake($"{Text(number)} is too big or too small here"); }
            case LuaValueType.UserData when value.Read<ILuaUserData>() is var data:
                var thing = data is Box box ? box.Object : data;
                if (type.IsInstanceOfType(thing)) return thing;
                if (Implicit(thing.GetType(), type) is { } way) return way.Invoke(null, [thing]);
                break;
            case LuaValueType.Table when (type.IsArray || IsList(type)) && value.Read<LuaTable>() is var table:
                var of = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(of))!;
                for (var i = 1; i <= table.ArrayLength; i++) list.Add(To(world, table[i], of));
                if (!type.IsArray) return list;
                var array = Array.CreateInstance(of, list.Count);
                list.CopyTo(array, 0);
                return array;
        }
        throw Wrong(value, type);
    }

    /// <summary>A value of Lua where C# takes anything.</summary>
    public static object? Plain(LuaValue value) => value.Type switch
    {
        LuaValueType.Nil => null,
        LuaValueType.Boolean => value.Read<bool>(),
        LuaValueType.Number => value.Read<double>(),
        LuaValueType.String => value.Read<string>(),
        LuaValueType.UserData => value.Read<ILuaUserData>() is Box box ? box.Object : value.Read<ILuaUserData>(),
        LuaValueType.Table => value.Read<LuaTable>(),
        _ => value,
    };

    private static string Text(double d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static LuaMistake Wrong(LuaValue value, Type type) => new($"this takes {NameOf(type)}, and not {NameOf(value)}");

    public static string NameOf(LuaValue value) => value.Type switch
    {
        LuaValueType.Nil => "nil",
        LuaValueType.Boolean => "true or false",
        LuaValueType.Number => "a number",
        LuaValueType.String => "a text",
        LuaValueType.Table => "a table",
        LuaValueType.UserData => value.Read<ILuaUserData>() is Box { Object: TypeName t } ? t.Type.Name + " itself" : "a " + (value.Read<ILuaUserData>() is Box box ? box.Type.Name : value.Read<ILuaUserData>().GetType().Name),
        _ => "a function",
    };

    public static string NameOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(bool)) return "true or false";
        if (type == typeof(string)) return "a text";
        if (type.IsPrimitive) return Type.GetTypeCode(type) is TypeCode.Single or TypeCode.Double ? "a number" : "a whole number";
        if (type == typeof(object) || type == typeof(LuaValue)) return "anything";
        if (IsList(type) || type.IsArray) return "a list";
        return "a " + type.Name;
    }
}

/// <summary>The same for a type that is known when the code that uses it is made. The common ones make no garbage on the way.</summary>
internal static class Convert<T>
{
    public static readonly Func<LuaWorld, T, LuaValue> From = MakeFrom();
    public static readonly Func<LuaWorld, LuaValue, T> To = MakeTo();

    private static Func<LuaWorld, T, LuaValue> MakeFrom()
    {
        Delegate? quick =
            typeof(T) == typeof(float) ? new Func<LuaWorld, float, LuaValue>(static (_, v) => Values.Number(v))
            : typeof(T) == typeof(double) ? new Func<LuaWorld, double, LuaValue>(static (_, v) => v)
            : typeof(T) == typeof(int) ? new Func<LuaWorld, int, LuaValue>(static (_, v) => v)
            : typeof(T) == typeof(bool) ? new Func<LuaWorld, bool, LuaValue>(static (_, v) => v)
            : typeof(T) == typeof(Vector2) ? new Func<LuaWorld, Vector2, LuaValue>(static (w, v) => LuaValue.FromUserData(new Box<Vector2>(v, w.Vector2)))
            : typeof(T) == typeof(Vector3) ? new Func<LuaWorld, Vector3, LuaValue>(static (w, v) => LuaValue.FromUserData(new Box<Vector3>(v, w.Vector3)))
            : typeof(T) == typeof(Vector4) ? new Func<LuaWorld, Vector4, LuaValue>(static (w, v) => LuaValue.FromUserData(new Box<Vector4>(v, w.Vector4)))
            : null;
        return quick as Func<LuaWorld, T, LuaValue> ?? (static (w, v) => Values.From(w, v));
    }

    private static Func<LuaWorld, LuaValue, T> MakeTo()
    {
        Delegate? quick =
            typeof(T) == typeof(float) ? new Func<LuaWorld, LuaValue, float>(static (_, v) => v.Type == LuaValueType.Number ? (float)v.Read<double>() : throw Values.Wrong(v, typeof(float)))
            : typeof(T) == typeof(double) ? new Func<LuaWorld, LuaValue, double>(static (_, v) => v.Type == LuaValueType.Number ? v.Read<double>() : throw Values.Wrong(v, typeof(double)))
            : typeof(T) == typeof(bool) ? new Func<LuaWorld, LuaValue, bool>(static (_, v) => v.Type == LuaValueType.Boolean ? v.Read<bool>() : throw Values.Wrong(v, typeof(bool)))
            : null;
        if (quick is Func<LuaWorld, LuaValue, T> own) return own;
        return static (w, v) => v.Type == LuaValueType.UserData && v.Read<ILuaUserData>() is Box<T> box ? box.Value : (T)Values.To(w, v, typeof(T))!;
    }
}
