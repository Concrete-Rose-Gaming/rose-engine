using System.Numerics;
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
