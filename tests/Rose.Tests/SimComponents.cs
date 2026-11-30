using System.Numerics;
using Rose.Sim;

namespace Rose.Tests.Sim;

[Replicated]
public partial struct Position
{
    [Quantize(1f / 16)] public Vector2 Value;
}

[Replicated]
public partial struct Velocity
{
    [Quantize(1f / 256)] public Vector2 Value;
}

public enum Facing : byte { North, East, South, West }

[Replicated]
public partial struct Body
{
    public int Health;
    public ushort Species;
    public Facing Facing;
    public bool Asleep;
    public float Scale;          // unquantized: exact bits
    public long Experience;
    public sbyte Mood;
    public short Temperature;
    public double Born;
}

[Replicated]
public partial struct Target
{
    public NetId Entity;
    [Quantize(0.5f)] public Vector3 Point;
}

[Replicated(Scope = ReplicationScope.OwnerOnly)]
public partial struct Wallet
{
    public uint Gold;
    public ulong Gems;
}

[Replicated(Scope = ReplicationScope.ServerOnly)]
public partial struct AiBrain
{
    public int State;
}

[Replicated(Id = 7)]
public partial record struct Tagged
{
    public byte Value;
}

/// <summary>Not replicated: stays local on both ends.</summary>
public struct LocalOnly
{
    public int Value;
}

[ServerRpc]
public partial struct Chat
{
    public int Channel;
    [Quantize(0.5f)] public float Volume;
    public bool Shout;
    public NetId Target;
}

[ClientRpc(Delivery = RpcDelivery.Unreliable)]
public partial struct Ping
{
    public uint Tick;
}

[ServerRpc(Delivery = RpcDelivery.Unreliable)]
public partial struct Steer
{
    [Quantize(1f / 64)] public Vector2 Move;
    public bool Jump;
}
