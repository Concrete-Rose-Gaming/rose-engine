namespace Rose.Sim;

/// <summary>
/// A local entity: index plus generation, like <see cref="Handle{T}"/>. Only meaningful inside the
/// <see cref="World"/> that created it; across the network entities are named by <see cref="NetId"/>.
/// Generation 0 is never issued, so <c>default</c> is the invalid entity.
/// </summary>
public readonly record struct Entity(uint Index, uint Generation)
{
    public bool IsValid => Generation != 0;
    public static Entity Invalid => default;
    public override string ToString() => IsValid ? $"Entity#{Index}.{Generation}" : "Entity#invalid";
}

/// <summary>
/// Server-assigned network identity (32-bit). Separate from the local entity index so client and
/// server worlds can hold different entities. 0 is invalid; ids are never reused within a world.
/// </summary>
public readonly record struct NetId(uint Value) : IComparable<NetId>
{
    public bool IsValid => Value != 0;
    public int CompareTo(NetId other) => Value.CompareTo(other.Value);
    public override string ToString() => IsValid ? $"Net#{Value}" : "Net#invalid";
}

/// <summary>
/// Server-side, not replicated: which connection owns an entity. Owner-only components are sent to
/// that connection alone, and the owner is told the entity is theirs (for prediction).
/// </summary>
public struct NetOwner : IInspectable<NetOwner>
{
    public uint ClientId;
    public NetOwner(uint clientId) => ClientId = clientId;

    // Written by hand: a generated registry in Rose.Sim would be public and clash with games' own.
    static string IInspectable<NetOwner>.InspectName => "Rose.Sim.NetOwner";
    static void IInspectable<NetOwner>.VisitFields(ref NetOwner value, IFieldVisitor visitor) => visitor.Field("ClientId", ref value.ClientId);
}
