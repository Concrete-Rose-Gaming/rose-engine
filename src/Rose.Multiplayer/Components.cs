using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>Which scene the server is in. Its name is in the <see cref="Pieces"/>.</summary>
[Replicated]
internal partial struct SceneState
{
    /// <summary>Counts how often the server went to a scene, so that beginning the same one again is noticed.</summary>
    public int Visit;
}

/// <summary>Somebody who plays. Their name is in the <see cref="Pieces"/>.</summary>
[Replicated]
internal partial struct PlayerState
{
    public uint Number;
    /// <summary>The number of what they play with, or 0.</summary>
    public int Object;
}

/// <summary>An object that is Online: which one, and for one that is not in the scene's file, how to make it.</summary>
[Replicated]
internal partial struct ThingState
{
    public int Id;
    /// <summary>See <see cref="Rose.Scenes.Scene.Origin"/>. All 0 for what the scene's file has.</summary>
    public int Root, Parts, Template;
    /// <summary>The hash of the prefab's name, or 0.</summary>
    public uint Prefab;
}

[Flags]
internal enum PlaceFlags : byte { None = 0, Active = 1, InTheAir = 2, Rising = 4 }

/// <summary>Where an Online object is.</summary>
[Replicated]
internal partial struct PlaceState
{
    public PlaceFlags Flags;
    /// <summary>The number of the player whose it is, or 0.</summary>
    public uint Owner;
    /// <summary>The number of what it hangs on, or 0. The rest counts from there.</summary>
    public int Parent;
    public Vector3 Position;
    [Quantize(0.05f)] public float TurnX;
    [Quantize(0.05f)] public float TurnY;
    [Quantize(0.05f)] public float TurnZ;
    public Vector3 Scale;
}

/// <summary>A text to a component, or from one. Longer ones than fit are refused where they are sent.</summary>
internal struct Letter
{
    public const int Most = 1000;

    [InlineArray(Most)]
    private struct Bytes { private byte _first; }

    /// <summary>The object, or 0 for the name of the player who sends it.</summary>
    public int Object;
    /// <summary>Which component on it, or on what hangs on it.</summary>
    public ushort Part;
    private ushort _length;
    private Bytes _text;

    public Letter(int o, int part, string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > Most) throw new ArgumentException($"a message can have {Most} bytes at most, which is that many plain letters");
        (Object, Part) = (o, (ushort)part);
        _length = (ushort)Encoding.UTF8.GetBytes(text, _text);
    }

    public readonly string Text => Encoding.UTF8.GetString(((ReadOnlySpan<byte>)_text)[.._length]);

    public readonly void Write(BitWriter writer)
    {
        writer.WriteVarInt(Object);
        writer.WriteVarUInt(Part);
        writer.WriteVarUInt(_length);
        writer.WriteBytes(((ReadOnlySpan<byte>)_text)[.._length]);
    }

    public static Letter Read(ref BitReader reader)
    {
        var letter = new Letter { Object = reader.ReadVarInt32(), Part = FieldCodec.ReadUInt16(ref reader), _length = FieldCodec.ReadUInt16(ref reader) };
        if (letter._length > Most) throw new InvalidDataException("A message is too long");
        reader.ReadBytes(((Span<byte>)letter._text)[..letter._length]);
        return letter;
    }
}

/// <summary>What <see cref="Rose.Scenes.Behaviour.TellServer"/> sends.</summary>
internal struct Asked : IRpcMessage<Asked>
{
    public Letter Letter;
    public static ushort RpcId { get; } = (ushort)(StableHash.Fnv1a32(RpcName) | 1);
    public static string RpcName => "Rose.Multiplayer.Asked";
    public static uint RpcLayoutHash => 1;
    public static RpcDirection RpcDirection => RpcDirection.ToServer;
    public static RpcDelivery RpcDelivery => RpcDelivery.Reliable;
    public static void RpcWrite(BitWriter writer, in Asked value) => value.Letter.Write(writer);
    public static void RpcRead(ref BitReader reader, out Asked value) => value = new Asked { Letter = Letter.Read(ref reader) };
}

/// <summary>What <see cref="Rose.Scenes.Behaviour.TellEveryone"/> sends.</summary>
internal struct Told : IRpcMessage<Told>
{
    public Letter Letter;
    public static ushort RpcId { get; } = (ushort)(StableHash.Fnv1a32(RpcName) | 1);
    public static string RpcName => "Rose.Multiplayer.Told";
    public static uint RpcLayoutHash => 1;
    public static RpcDirection RpcDirection => RpcDirection.ToClient;
    public static RpcDelivery RpcDelivery => RpcDelivery.Reliable;
    public static void RpcWrite(BitWriter writer, in Told value) => value.Letter.Write(writer);
    public static void RpcRead(ref BitReader reader, out Told value) => value = new Told { Letter = Letter.Read(ref reader) };
}
