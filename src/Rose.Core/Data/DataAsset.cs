using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Rose.Data;

/// <summary>
/// Marks a <c>partial</c> class deriving from <see cref="DataAsset"/> as a kind of game data: the Rose source generator
/// writes the code that reads it from JSON, writes it back and shows it in the inspector. Its public fields and
/// settable properties are the data; mark one <see cref="DataIgnoreAttribute"/> to leave it out.
/// </summary>
/// <example>
/// <code>
/// [DataAsset]
/// public sealed partial class UnitDef : DataAsset
/// {
///     [DataTip("Damage per volley")] [DataRange(0, 50)] public float Power = 4;
///     public int Cost = 25;
///     public UnitDef? UpgradesTo;          // another data asset, by reference
///     public List&lt;Bonus&gt; Bonuses = new(); // [DataStruct] structs, lists of anything here
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DataAssetAttribute : Attribute;

/// <summary>A <c>partial</c> struct that can be a field of a data asset, or an item in one of its lists.</summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class DataStructAttribute : Attribute;

/// <summary>
/// A public field or property that is not part of the data: not saved, not shown. In a script, saved games still remember
/// its value, as they do for private ones; on a private field it means that they do not.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DataIgnoreAttribute : Attribute;

/// <summary>Shown when the mouse is over the field in the inspector.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DataTipAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>Text of several lines: the inspector gives it room, and Enter starts a new one.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DataLinesAttribute : Attribute;

/// <summary>Three numbers that are a colour, red, green and blue: the inspector offers a picker.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DataColorAttribute : Attribute;

/// <summary>What kind of asset an <see cref="AssetId"/> is for, so that the inspector offers only those. <see cref="AssetKind.Sprite"/> stands for plain pictures too.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DataKindAttribute(AssetKind kind) : Attribute
{
    public AssetKind Kind { get; } = kind;
}

/// <summary>The range the inspector offers for a number: a slider between the two.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DataRangeAttribute(float min, float max) : Attribute
{
    public float Min { get; } = min;
    public float Max { get; } = max;
}

/// <summary>
/// What a field, a script or another class of data was called before, so that scenes, data files and saved games from then keep what
/// they have: <c>[DataWas("Speed")] public float WalkSpeed = 3;</c>. Give it once for each earlier name.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class DataWasAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// A piece of game data that lives in a file of its own (<c>.asset</c>, JSON), built by Forge, loaded by id and shared:
/// everything that loads the same asset gets the same object, so a change made in the inspector shows everywhere at
/// once. Like a ScriptableObject in Unity.
/// </summary>
public abstract class DataAsset
{
    /// <summary>Its stable id, from the .meta file beside its source.</summary>
    public AssetId Id { get; internal set; }

    /// <summary>Its name in the content, such as <c>Game/Units/regulars</c>.</summary>
    public string AssetName { get; internal set; } = "";

    /// <summary>The name of its type in data files: the full C# name.</summary>
    public abstract string DataTypeName { get; }

    /// <summary>Hand each piece of data to <paramref name="visitor"/>, which may change it. Written by the generator.</summary>
    public abstract void VisitData(IDataVisitor visitor);

    public override string ToString() => AssetName.Length > 0 ? AssetName : $"({DataTypeName})";

    /// <summary>
    /// A copy that belongs to no store: change it without changing the asset. Its lists are its own; references
    /// still point at the same assets.
    /// </summary>
    public T Copy<T>() where T : DataAsset => this as T is { } self ? DataCopy.Clone(self) : throw new DataException($"{this} is not a {typeof(T).Name}");
}

/// <summary>Implemented by the generator for <see cref="DataStructAttribute"/> structs.</summary>
public interface IDataStruct<T> where T : struct, IDataStruct<T>
{
    static abstract void VisitData(ref T value, IDataVisitor visitor);
}

/// <summary>How a list hands one of its items to a visitor.</summary>
public delegate void ItemVisitor<T>(IDataVisitor visitor, string label, ref T item);

/// <summary>Extra information about the next field, from <see cref="DataTipAttribute"/>, <see cref="DataRangeAttribute"/>, <see cref="DataLinesAttribute"/>, <see cref="DataColorAttribute"/> and <see cref="DataKindAttribute"/>.</summary>
public readonly record struct DataHint(string? Tip, float Min, float Max, bool HasRange, bool Lines = false, bool Color = false, AssetKind Kind = AssetKind.Unknown);

/// <summary>The names and values of an enum, written by the generator so nothing reflects at runtime.</summary>
public sealed class DataEnum(string[] names, long[] values, bool flags = false)
{
    public IReadOnlyList<string> Names { get; } = names;
    public IReadOnlyList<long> Values { get; } = values;
    public bool IsFlags { get; } = flags;

    public string NameOf(long value)
    {
        for (var i = 0; i < Values.Count; i++) if (Values[i] == value) return Names[i];
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The value as a name; flags as their names joined ("Fast, Flying"); a number when no name fits.</summary>
    public string Format(long value)
    {
        var exact = NameOf(value);
        if (!IsFlags || value == 0 || exact != value.ToString(System.Globalization.CultureInfo.InvariantCulture)) return exact;
        var names = new List<string>();
        var left = value;
        for (var i = 0; i < Names.Count; i++)
            if (Values[i] != 0 && (value & Values[i]) == Values[i] && (left & Values[i]) != 0) { names.Add(Names[i]); left &= ~Values[i]; }
        return left == 0 ? string.Join(", ", names) : exact;
    }

    public bool TryParse(string name, out long value)
    {
        for (var i = 0; i < Names.Count; i++)
            if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) { value = Values[i]; return true; }
        return long.TryParse(name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>
/// Receives each piece of a data asset by reference, so it can read it, change it or both. The JSON reader and
/// writer and the inspector are all visitors; a test or a text dump can be one too. A label is a field's name, or
/// <c>[i]</c> for an item in a list.
/// </summary>
public interface IDataVisitor
{
    /// <summary>Tip and range for the field that comes next.</summary>
    void Hint(in DataHint hint) { }
    /// <summary>The field that comes next had another name before, which older files still use.</summary>
    void Was(string label, string before) { }
    /// <summary>
    /// A small number (a byte, a ushort...) was given a value it cannot hold: returns the value to use instead. The
    /// inspector stops at the limit; the JSON reader refuses.
    /// </summary>
    long OutOfRange(string label, long value, long min, long max) => Math.Clamp(value, min, max);
    void Field(string label, ref bool value);
    void Field(string label, ref int value);
    void Field(string label, ref long value);
    void Field(string label, ref float value);
    void Field(string label, ref double value);
    void Field(string label, ref string value);
    void Field(string label, ref Vector2 value);
    void Field(string label, ref Vector3 value);
    void Field(string label, ref Vector4 value);
    /// <summary>Any asset (a sprite, a model, a texture...) by id.</summary>
    void Field(string label, ref AssetId value);
    /// <summary>An enum, as its underlying value.</summary>
    void Enum(string label, ref long value, DataEnum info);
    /// <summary>Another data asset, or null.</summary>
    void Reference<T>(string label, ref T? value) where T : DataAsset;
    void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T>;
    /// <summary>A list: the visitor may replace or resize it, then hands each item to <paramref name="item"/>.</summary>
    void List<T>(string label, ref List<T> list, ItemVisitor<T> item);
}

/// <summary>What went wrong reading or checking a data asset, and where.</summary>
public sealed class DataException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Every data type the game has, by name. The generator registers each <see cref="DataAssetAttribute"/> class when
/// its assembly loads; <see cref="Register{T}"/> is there for types written by hand.
/// </summary>
public static class DataTypes
{
    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, (Type Type, Func<DataAsset> Create)> ByName = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<string>> ByShortName = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> ByOldName = new(StringComparer.Ordinal);

    public static void Register<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(string name)
        where T : DataAsset, new()
    {
        lock (Gate)
        {
            // A game reloaded while running registers its types again: the new ones replace the old.
            if (ByName.TryGetValue(name, out var old) && old.Type == typeof(T)) return;
            ByName[name] = (typeof(T), static () => new T());
            var shortName = name[(name.LastIndexOf('.') + 1)..];
            if (!ByShortName.TryGetValue(shortName, out var list)) ByShortName[shortName] = list = new List<string>();
            if (!list.Contains(name)) list.Add(name);
        }
    }

    /// <summary>A type that files from before call <paramref name="before"/>.</summary>
    public static void Renamed(string before, string name)
    {
        lock (Gate) ByOldName[before] = ByOldName[before[(before.LastIndexOf('.') + 1)..]] = name;
    }

    /// <summary>Drop the types of an assembly that is being unloaded, so the registry does not keep it alive.</summary>
    public static void Forget(System.Reflection.Assembly assembly)
    {
        lock (Gate)
        {
            foreach (var (name, _) in ByName.Where(kv => kv.Value.Type.Assembly == assembly).ToList())
            {
                ByName.Remove(name);
                var shortName = name[(name.LastIndexOf('.') + 1)..];
                if (ByShortName.TryGetValue(shortName, out var list) && list.Remove(name) && list.Count == 0) ByShortName.Remove(shortName);
                foreach (var before in ByOldName.Where(o => o.Value == name).Select(o => o.Key).ToList()) ByOldName.Remove(before);
            }
        }
    }

    /// <summary>Make sure the data types in <paramref name="type"/>'s assembly are registered.</summary>
    public static void Ensure(Type type) => RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);

    /// <summary>The type for a name in a data file: the full name, or the short one where only one type has it.</summary>
    public static bool TryFind(string name, out Type type, out Func<DataAsset> create)
    {
        lock (Gate)
        {
            if (!ByName.TryGetValue(name, out var found) && ByShortName.TryGetValue(name, out var full) && full.Count == 1)
                found = ByName[full[0]];
            // A new class may take a name that another gave up, so this comes last.
            if (found.Type is null && ByOldName.TryGetValue(name, out var now)) found = ByName.GetValueOrDefault(now);
            (type, create) = (found.Type!, found.Create);
            return found.Type is not null;
        }
    }

    /// <summary>Every registered type, for the inspector's menus.</summary>
    public static IReadOnlyList<(string Name, Type Type)> All
    {
        get { lock (Gate) return ByName.Select(kv => (kv.Key, kv.Value.Type)).OrderBy(t => t.Key, StringComparer.Ordinal).ToList(); }
    }
}
