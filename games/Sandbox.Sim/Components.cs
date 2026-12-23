using System.Numerics;
using Rose.Maps;
using Rose.Sim;

namespace Sandbox.Sim;

/// <summary>Where an entity is drawn. Quantized to 1/16 px, 1/64 depth unit and 1/256 turn on the wire.</summary>
[Replicated]
public partial struct Transform2D
{
    [Quantize(1f / 16)] public Vector2 Position;
    [Quantize(1f / 64)] public float Depth;
    /// <summary>Radians, kept in [-pi, pi).</summary>
    [Quantize(0.0245436926f)] public float Rotation;
    /// <summary>Which stacked floor of the map this stands on. 0 is the lowest.</summary>
    public byte Floor;

    public MapPosition Place
    {
        readonly get => new(Position, Floor);
        set => (Position, Floor) = (value.Position, (byte)value.Floor);
    }
}

public enum SpriteKind : byte { Rosebud = 0, Floor = 1, Budling = 2 }

/// <summary>What to draw. Rarely changes, so after the first snapshot it costs one bit per entity.</summary>
[Replicated]
public partial struct Sprite
{
    public SpriteKind Kind;
    public ushort Size;
    public sbyte Layer;
    /// <summary>RGBA8, red in the low byte.</summary>
    public uint Tint;
}

/// <summary>Server-only rule state: an orbiter's place in the ring. Never replicated.</summary>
[Inspect]
public partial struct Orbiter
{
    public float Phase;
}

/// <summary>Server-only: the bobbing creature at the centre.</summary>
[Inspect]
public partial struct Hero;

/// <summary>Server-only: a creature that walks from place to place, over the bridge and under it.</summary>
public struct Wanderer
{
    public PathRequest? Path;
    public PathWalker Walker;
    public uint RestUntilTick;
}

/// <summary>A connected player's creature. <see cref="Palette"/> picks its tint.</summary>
[Replicated]
public partial struct Player
{
    public byte Palette;
}

/// <summary>Server-only: when this player may wave again.</summary>
[Inspect]
public partial struct WaveCooldown
{
    public uint ReadyAtTick;
}

/// <summary>
/// One tick of a player's intent, sent every client tick (unreliable, with redundancy) and replayed
/// for prediction. Move is quantized to 1/64 on the wire; build it with <see cref="From"/> so the
/// client predicts with exactly what the server will receive.
/// </summary>
[ServerRpc(Delivery = RpcDelivery.Unreliable)]
public partial struct PlayerInput
{
    [Quantize(1f / 64)] public Vector2 Move;

    public static PlayerInput From(Vector2 move) => new()
    {
        Move = new Vector2(FieldCodec.QuantizeFloat(move.X, 1f / 64), FieldCodec.QuantizeFloat(move.Y, 1f / 64)),
    };
}

/// <summary>Client asks to wave. The server rate-limits it and tells everyone.</summary>
[ServerRpc]
public partial struct Wave;

/// <summary>Server tells clients that <see cref="Who"/> waved.</summary>
[ClientRpc]
public partial struct Waved
{
    public NetId Who;
}
