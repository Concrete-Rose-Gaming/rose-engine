using System.Numerics;
using System.Runtime.CompilerServices;
using Rose.Scenes;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>What a player does in one tick: the controls of the project, and what their camera sees. Never single keys.</summary>
internal struct SceneInput : IRpcMessage<SceneInput>
{
    /// <summary>More controls than this do not come across.</summary>
    public const int MostControls = 64;
    private const float Angles = 65536 / 360f;

    [InlineArray(MostControls)]
    private struct Amounts { private byte _first; }

    private ulong _down;
    /// <summary>How far each is pressed, for sticks.</summary>
    private Amounts _amounts;
    private bool _is3D;
    private ushort _yaw, _pitch;
    private Vector2 _points;

    /// <summary>What is pressed now, or was since the last time. Without <paramref name="listens"/> nothing is, as in a menu.</summary>
    public static SceneInput From(Input input, IReadOnlyList<Control> controls, Scene scene, bool listens)
    {
        var made = new SceneInput { _is3D = scene.Is3D };
        for (var i = 0; i < Math.Min(MostControls, controls.Count); i++)
        {
            var button = input.Button(controls[i].Name);
            if (!button.TakeTap() || !listens) continue;
            made._down |= 1UL << i;
            made._amounts[i] = button.IsDown ? (byte)MathF.Ceiling(button.Value * 255) : (byte)255;
        }
        if (scene.Is3D)
        {
            var degrees = SceneObject.Degrees(scene.MainCamera?.Object.WorldOrientation ?? Quaternion.Identity);
            (made._yaw, made._pitch) = (Angle(degrees.Y), Angle(degrees.X));
        }
        else made._points = scene.PointsAt ?? default;
        return made;

        static ushort Angle(float degrees) => (ushort)(int)MathF.Round(degrees * Angles);
    }

    /// <summary>Make a player's controls say what is in here.</summary>
    public readonly void Give(Player player, IReadOnlyList<Control> controls)
    {
        for (var i = 0; i < Math.Min(MostControls, controls.Count); i++)
            player.Input.Button(controls[i].Name).Set((_down & 1UL << i) != 0, _amounts[i] / 255f);
        player.Seen = (_is3D ? SceneObject.FromDegrees(new Vector3((short)_pitch / Angles, (short)_yaw / Angles, 0)) : Quaternion.Identity, _points);
    }

    public static ushort RpcId { get; } = (ushort)(StableHash.Fnv1a32(RpcName) | 1);
    public static string RpcName => "Rose.Multiplayer.Input";
    public static uint RpcLayoutHash => 1;
    public static RpcDirection RpcDirection => RpcDirection.ToServer;
    public static RpcDelivery RpcDelivery => RpcDelivery.Unreliable;

    public static void RpcWrite(BitWriter writer, in SceneInput value)
    {
        writer.WriteVarUInt(value._down);
        for (var i = 0; i < MostControls; i++)
        {
            if ((value._down & 1UL << i) == 0) continue;
            writer.WriteBool(value._amounts[i] == 255);
            if (value._amounts[i] != 255) writer.WriteByte(value._amounts[i]);
        }
        writer.WriteBool(value._is3D);
        if (value._is3D)
        {
            writer.WriteBits(value._yaw, 16);
            writer.WriteBits(value._pitch, 16);
        }
        else
        {
            writer.WriteFloat(value._points.X);
            writer.WriteFloat(value._points.Y);
        }
    }

    public static void RpcRead(ref BitReader reader, out SceneInput value)
    {
        value = new SceneInput { _down = reader.ReadVarUInt() };
        for (var i = 0; i < MostControls; i++)
            if ((value._down & 1UL << i) != 0) value._amounts[i] = reader.ReadBool() ? (byte)255 : reader.ReadByte();
        value._is3D = reader.ReadBool();
        if (value._is3D) (value._yaw, value._pitch) = ((ushort)reader.ReadBits(16), (ushort)reader.ReadBits(16));
        else value._points = new Vector2(reader.ReadFloat(), reader.ReadFloat());
        if (!float.IsFinite(value._points.LengthSquared())) throw new InvalidDataException("A place that is none");
    }
}
