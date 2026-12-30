using System.Numerics;
using System.Text;
using Rose.Data;
using Rose.Scenes;
using Rose.Serialization;

namespace Rose.Multiplayer;

/// <summary>Writes the fields of a component one after the other, with nothing between them: both ends have the same scripts and know what comes.</summary>
internal sealed class ValueWriter(BitWriter to) : IDataVisitor
{
    public void Field(string label, ref bool value) => to.WriteBool(value);
    public void Field(string label, ref int value) => to.WriteVarInt(value);
    public void Field(string label, ref long value) => to.WriteVarInt(value);
    public void Field(string label, ref float value) => to.WriteFloat(value);
    public void Field(string label, ref double value) => to.WriteDouble(value);
    public void Field(string label, ref string value) => Text(to, value);
    public void Field(string label, ref Vector2 value) { to.WriteFloat(value.X); to.WriteFloat(value.Y); }
    public void Field(string label, ref Vector3 value) => Write(to, value);
    public void Field(string label, ref Vector4 value) { to.WriteFloat(value.X); to.WriteFloat(value.Y); to.WriteFloat(value.Z); to.WriteFloat(value.W); }
    public void Field(string label, ref AssetId value) => Asset(value);
    public void Enum(string label, ref long value, DataEnum info) => to.WriteVarInt(value);
    public void Reference<T>(string label, ref T? value) where T : DataAsset => Asset(value?.Id ?? default);
    public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => T.VisitData(ref value, this);

    public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
    {
        to.WriteVarUInt((ulong)list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var one = list[i];
            item(this, "", ref one);
        }
    }

    private void Asset(AssetId id)
    {
        to.WriteBool(id != default);
        if (id != default) to.WriteBytes(id.Value.ToByteArray());
    }

    public static void Write(BitWriter to, Vector3 v) { to.WriteFloat(v.X); to.WriteFloat(v.Y); to.WriteFloat(v.Z); }

    public static void Text(BitWriter to, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? "");
        to.WriteVarUInt((ulong)bytes.Length);
        to.WriteBytes(bytes);
    }
}

/// <summary>Reads what <see cref="ValueWriter"/> wrote. Throws <see cref="InvalidDataException"/> where it makes no sense.</summary>
internal sealed class ValueReader(byte[] bytes, DataStore data) : IDataVisitor
{
    private long _at;

    private delegate T Reads<T>(ref BitReader reader);

    private T Take<T>(Reads<T> read)
    {
        var reader = new BitReader(bytes, _at);
        var value = read(ref reader);
        _at = reader.BitPosition;
        return value;
    }

    public bool Bool() => Take(static (ref BitReader r) => r.ReadBool());
    public float Float() => Take(static (ref BitReader r) => r.ReadFloat());
    public long Whole() => Take(static (ref BitReader r) => r.ReadVarInt());
    public Vector3 Vector() => Take(static (ref BitReader r) => new Vector3(r.ReadFloat(), r.ReadFloat(), r.ReadFloat()));
    public string Text() => Take(static (ref BitReader r) => ReadText(ref r, Pieces.Most));

    public static string ReadText(ref BitReader r, int most)
    {
        var length = r.ReadVarUInt32();
        if (length > most) throw new InvalidDataException("A text is too long");
        var bytes = new byte[length];
        r.ReadBytes(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    public void Field(string label, ref bool value) => value = Bool();
    public void Field(string label, ref int value) => value = Take(static (ref BitReader r) => r.ReadVarInt32());
    public void Field(string label, ref long value) => value = Whole();
    public void Field(string label, ref float value) => value = Float();
    public void Field(string label, ref double value) => value = Take(static (ref BitReader r) => r.ReadDouble());
    public void Field(string label, ref string value) => value = Text();
    public void Field(string label, ref Vector2 value) => value = new Vector2(Float(), Float());
    public void Field(string label, ref Vector3 value) => value = Vector();
    public void Field(string label, ref Vector4 value) => value = new Vector4(Float(), Float(), Float(), Float());
    public void Field(string label, ref AssetId value) => value = Asset();
    public void Enum(string label, ref long value, DataEnum info) => value = Whole();
    public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => T.VisitData(ref value, this);

    public void Reference<T>(string label, ref T? value) where T : DataAsset
    {
        var id = Asset();
        value = id == default ? null : data.Load<T>(id);
    }

    public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
    {
        var count = Take(static (ref BitReader r) => r.ReadVarUInt32());
        if (count > bytes.Length * 8) throw new InvalidDataException("A list is too long");
        list = new List<T>((int)count);
        for (var i = 0; i < count; i++)
        {
            var one = default(T)!;
            item(this, "", ref one);
            list.Add(one);
        }
    }

    private AssetId Asset() => Take(static (ref BitReader r) =>
    {
        if (!r.ReadBool()) return default;
        Span<byte> id = stackalloc byte[16];
        r.ReadBytes(id);
        return new AssetId(new Guid(id));
    });
}
