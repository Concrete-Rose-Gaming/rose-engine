using System.Numerics;
using Rose.Maps;
using Rose.Sim;

namespace Sandbox.Sim;

/// <summary>
/// The one movement rule, run by the server for real and by the owning client for prediction. It
/// must give bit-identical results on both, so it uses a fixed step (not the frame time), never
/// trusts the input's length, and rounds the result to the 1/16 px the wire carries.
/// Walls, ledges and stairs come from the zone's map, which both sides have.
/// </summary>
public static class PlayerMovement
{
    public const float TickRate = 20;
    public const float Step = 1f / TickRate;
    public const float Speed = 240f;
    /// <summary>Half the width of a creature's feet, which is what bumps into walls. Smaller than its sprite.</summary>
    public const float BodyRadius = 12f;
    private const float Quantum = 1f / 16;

    public static MapPosition Apply(TileMap map, MapPosition from, in PlayerInput input)
    {
        var move = input.Move;
        if (!float.IsFinite(move.X) || !float.IsFinite(move.Y)) move = Vector2.Zero;
        var length = move.Length();
        if (length > 1f) move /= length;
        // Dropped into a wall (by a game master, or the inspector): step out to the nearest open tile.
        if (!map.Fits(from, BodyRadius) && !map.TryFindNearest(from, out from)) return from;
        var next = MapMover.Move(map, from, move * (Speed * Step), BodyRadius);
        var position = new Vector2(FieldCodec.QuantizeFloat(next.Position.X, Quantum), FieldCodec.QuantizeFloat(next.Position.Y, Quantum));
        return new MapPosition(position, map.FloorAfterMove(position, next.Floor));
    }
}
