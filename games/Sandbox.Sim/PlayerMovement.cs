using System.Numerics;
using Rose.Data;
using Rose.Sim;

namespace Sandbox.Sim;

/// <summary>
/// The one movement rule, run by the server for real and by the owning client for prediction. It
/// must give bit-identical results on both, so it uses a fixed step (not the frame time), never
/// trusts the input's length, and rounds the result to the 1/16 px the wire carries.
/// </summary>
public static class PlayerMovement
{
    public const float TickRate = 20;
    public const float Step = 1f / TickRate;
    /// <summary>
    /// Speed and arena size. Starts as the movement.asset this assembly was built with, which is what the dedicated
    /// server runs on; the game replaces it with the copy in its content, which the inspector can edit.
    /// </summary>
    public static MovementSettings Settings { get; set; } = LoadBuiltIn();

    private static MovementSettings LoadBuiltIn() =>
        DataStore.FromResources(typeof(PlayerMovement).Assembly, "Settings/", "Game/Settings").Load<MovementSettings>("Game/Settings/movement");

    private const float Quantum = 1f / 16;

    public static Vector2 Apply(Vector2 position, in PlayerInput input)
    {
        var move = input.Move;
        if (!float.IsFinite(move.X) || !float.IsFinite(move.Y)) move = Vector2.Zero;
        var length = move.Length();
        if (length > 1f) move /= length;
        var half = Settings.ArenaHalfSize;
        var next = Vector2.Clamp(position + move * (Settings.Speed * Step), -half, half);
        return new Vector2(FieldCodec.QuantizeFloat(next.X, Quantum), FieldCodec.QuantizeFloat(next.Y, Quantum));
    }
}
