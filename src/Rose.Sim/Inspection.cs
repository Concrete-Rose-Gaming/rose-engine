using System.Numerics;

namespace Rose.Sim;

/// <summary>
/// Makes a component struct visible field by field in the entity inspector. The struct must be
/// <c>partial</c>; the Rose source generator writes its field visitor. Every <see cref="ReplicatedAttribute"/>
/// component is inspectable already, so this is for server-only and client-only components.
/// Fields the inspector cannot edit (strings, references, other structs, readonly fields) show as text.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class InspectAttribute : Attribute;

/// <summary>The names and values of an enum, emitted by the generator so nothing reflects at runtime.</summary>
public sealed class EnumInfo(string[] names, long[] values)
{
    public IReadOnlyList<string> Names { get; } = names;
    public IReadOnlyList<long> Values { get; } = values;
}

/// <summary>
/// Receives each field of a component by reference, so a tool can show it and write it back.
/// Implemented by the ImGui inspector; anything else (a test, a text dump) can implement it too.
/// </summary>
public interface IFieldVisitor
{
    void Field(string name, ref bool value);
    void Field(string name, ref byte value);
    void Field(string name, ref sbyte value);
    void Field(string name, ref short value);
    void Field(string name, ref ushort value);
    void Field(string name, ref int value);
    void Field(string name, ref uint value);
    void Field(string name, ref long value);
    void Field(string name, ref ulong value);
    void Field(string name, ref float value);
    void Field(string name, ref double value);
    void Field(string name, ref Vector2 value);
    void Field(string name, ref Vector3 value);
    void Field(string name, ref NetId value);
    /// <summary>An enum field as its underlying value. Write <paramref name="value"/> to change it.</summary>
    void Enum(string name, ref long value, EnumInfo info);
    /// <summary>A field shown as text only.</summary>
    void ReadOnly(string name, string text);
}

/// <summary>Implemented by the source generator for <see cref="InspectAttribute"/> and <see cref="ReplicatedAttribute"/> structs.</summary>
public interface IInspectable<T> where T : struct, IInspectable<T>
{
    static abstract string InspectName { get; }
    static abstract void VisitFields(ref T value, IFieldVisitor visitor);
}

/// <summary>Type-erased access to one inspectable component type.</summary>
public abstract class ComponentInspector
{
    public abstract Type ComponentType { get; }
    public abstract string Name { get; }
    /// <summary>Visit the entity's component; false when the entity does not have one.</summary>
    public abstract bool Visit(World world, Entity entity, IFieldVisitor visitor);
}

internal sealed class ComponentInspector<T> : ComponentInspector where T : struct, IInspectable<T>
{
    public override Type ComponentType => typeof(T);
    public override string Name => T.InspectName;

    public override bool Visit(World world, Entity entity, IFieldVisitor visitor)
    {
        if (!world.Has<T>(entity)) return false;
        T.VisitFields(ref world.Get<T>(entity), visitor);
        return true;
    }
}

/// <summary>
/// Every component type the tools know how to show. Fill it with the generated
/// <c>InspectableComponents.Register(inspectors)</c> of each assembly that has components.
/// </summary>
public sealed class ComponentInspectors
{
    private readonly Dictionary<Type, ComponentInspector> _byType = new();

    public ComponentInspectors Register<T>() where T : struct, IInspectable<T>
    {
        _byType.TryAdd(typeof(T), new ComponentInspector<T>());
        return this;
    }

    public int Count => _byType.Count;

    public ComponentInspector? Find(Type componentType) => _byType.GetValueOrDefault(componentType);
}
