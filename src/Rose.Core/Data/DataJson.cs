using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Rose.Data;

/// <summary>
/// Data assets as JSON. A file is one object: <c>"$type"</c> names the C# class, then one property per field.
/// A field the file leaves out keeps the value the class gives it. A reference to another asset is
/// <c>{ "asset": "Game/Units/scouts", "guid": "..." }</c>: the guid wins, the name is there for people (and for
/// writing a reference by hand, without the guid; Forge fills it in).
/// </summary>
public static class DataJson
{
    /// <summary>The name in JSON that says which type an asset is.</summary>
    public const string TypeKey = "$type";
    /// <summary>The name in JSON that says which file a built asset was made from.</summary>
    public const string SourceKey = "$source";

    private static readonly JsonWriterOptions Pretty = new() { Indented = true, IndentSize = 2 };

    /// <summary>Fill <paramref name="asset"/> from a JSON object. <paramref name="resolve"/> finds referenced assets.</summary>
    /// <param name="anyNumber">Infinity and NaN are allowed too, written as text: for the state of a game, not for data people write.</param>
    /// <param name="unknown">Gets the names of properties that are no fields. Without it they are an error, as the typos they would be in a file that a person wrote.</param>
    /// <param name="asset">The object that is filled. What the JSON does not mention stays as it is.</param>
    /// <param name="root">The JSON object.</param>
    /// <param name="resolve">Finds an asset by its id, or by its name if the id is not known.</param>
    /// <param name="idOf">Finds the id for the name of an asset. Null: ids only.</param>
    public static void Read(DataAsset asset, JsonElement root, Func<AssetId, string?, DataAsset?> resolve, Func<string, AssetId?>? idOf = null, bool anyNumber = false, List<string>? unknown = null)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new DataException($"{asset}: the file must hold a JSON object");
        var reader = new Reader(asset.ToString(), root, resolve, idOf, anyNumber, unknown);
        asset.VisitData(reader);
        reader.CheckAllRead(asset.DataTypeName);
    }

    /// <summary>The asset as JSON, every field included.</summary>
    /// <param name="asset">What to write.</param>
    /// <param name="source">The file it was made from, to be noted in the JSON. Null: nothing is noted.</param>
    /// <param name="nameOf">Finds the name of an asset, which is written beside its id for people to read.</param>
    /// <param name="anyNumber">Also write numbers that JSON has no way to write, such as infinity.</param>
    public static string Write(DataAsset asset, string? source = null, Func<AssetId, string?>? nameOf = null, bool anyNumber = false)
    {
        var buffer = new ArrayBufferWriter();
        using (var w = new Utf8JsonWriter(buffer, Pretty))
        {
            w.WriteStartObject();
            w.WriteString(TypeKey, asset.DataTypeName);
            if (source is not null) w.WriteString(SourceKey, source);
            asset.VisitData(new Writer(w, nameOf, anyNumber));
            w.WriteEndObject();
        }
        return Tidy(Encoding.UTF8.GetString(buffer.Written)) + "\n";
    }

    /// <summary>The file without the byte order mark some editors put first, which the JSON parser refuses.</summary>
    /// <param name="json">The bytes of the file.</param>
    public static ReadOnlyMemory<byte> SkipBom(byte[] json) => json.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? json.AsMemory(3) : json;

    /// <summary>Indented JSON with lists of plain numbers (vectors, colours) kept on one line. Text in quotes is left alone.</summary>
    /// <param name="json">JSON in which every number has a line of its own.</param>
    public static string Tidy(string json)
    {
        var text = new StringBuilder(json.Length);
        var done = 0;
        for (var i = 0; i < json.Length; i++)
        {
            if (json[i] == '"')
            {
                for (i++; i < json.Length && json[i] != '"'; i++)
                    if (json[i] == '\\') i++;
            }
            else if (json[i] == '[' && EndOfNumbers(json, i + 1) is var end && end > 0)
            {
                text.Append(json, done, i - done);
                foreach (var c in json.AsSpan(i, end - i))
                    if (!char.IsWhiteSpace(c)) text.Append(c).Append(c == ',' ? " " : "");
                (done, i) = (end, end - 1);
            }
        }
        return text.Append(json, done, json.Length - done).ToString();
    }

    /// <summary>Where a list that begins here ends, when it holds at least one number and nothing else. Otherwise 0.</summary>
    private static int EndOfNumbers(string json, int i)
    {
        var any = false;
        for (; i < json.Length && json[i] != ']'; i++)
        {
            var c = json[i];
            if (char.IsAsciiDigit(c)) any = true;
            else if (!char.IsWhiteSpace(c) && c is not ('-' or '+' or '.' or 'e' or 'E' or ',')) return 0;
        }
        return any && i < json.Length ? i + 1 : 0;
    }

    /// <summary>Is this JSON value a reference: an object with only "asset" and/or "guid"?</summary>
    /// <param name="e">The JSON value.</param>
    public static bool IsReference(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return false;
        var any = false;
        foreach (var p in e.EnumerateObject())
        {
            if (p.Name is not ("asset" or "guid")) return false;
            any = true;
        }
        return any;
    }

    /// <summary>The guid and name a reference gives (either may be missing).</summary>
    /// <param name="e">A JSON value for which <see cref="IsReference"/> is true.</param>
    /// <param name="where">What to call this place in an error.</param>
    public static (AssetId? Id, string? Name) ReadReference(JsonElement e, string where)
    {
        AssetId? id = null;
        string? name = null;
        if (e.TryGetProperty("guid", out var g))
        {
            if (g.ValueKind != JsonValueKind.String || !Guid.TryParse(g.GetString(), out var guid))
                throw new DataException($"{where}: \"guid\" must be a guid");
            id = new AssetId(guid);
        }
        if (e.TryGetProperty("asset", out var n))
        {
            if (n.ValueKind != JsonValueKind.String) throw new DataException($"{where}: \"asset\" must be a name");
            name = n.GetString();
        }
        return (id, name);
    }

    private sealed class ArrayBufferWriter : System.Buffers.IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[1024];
        private int _count;
        public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _count);
        public void Advance(int count) => _count += count;
        public Memory<byte> GetMemory(int sizeHint = 0) { Grow(sizeHint); return _buffer.AsMemory(_count); }
        public Span<byte> GetSpan(int sizeHint = 0) { Grow(sizeHint); return _buffer.AsSpan(_count); }
        private void Grow(int hint)
        {
            if (_buffer.Length - _count >= Math.Max(hint, 256)) return;
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _count + Math.Max(hint, 256)));
        }
    }

    /// <summary>
    /// Reads fields out of the object in hand. For a list item the "object" is the item itself: <see cref="_item"/>
    /// holds it until the item's one visit takes it.
    /// </summary>
    private sealed class Reader(string asset, JsonElement root, Func<AssetId, string?, DataAsset?> resolve, Func<string, AssetId?>? idOf, bool anyNumber, List<string>? unknown) : IDataVisitor
    {
        private JsonElement _object = root;
        private JsonElement? _item;
        private readonly List<string> _path = new();
        private HashSet<string> _read = new(StringComparer.Ordinal);
        private Dictionary<string, List<string>>? _was;

        public void Was(string label, string before)
        {
            _was ??= new(StringComparer.Ordinal);
            if (!_was.TryGetValue(label, out var names)) _was[label] = names = [];
            names.Add(before);
        }

        /// <summary>The value under a name from before. What a saved game holds of one field can be several properties: "Name", "Name?", "Name.keys".</summary>
        private bool TakeOld(string label, out JsonElement value)
        {
            value = default;
            if (_was is null) return false;
            var end = label.EndsWith('?') ? "?" : label.EndsWith(".keys", StringComparison.Ordinal) ? ".keys" : label.EndsWith(".values", StringComparison.Ordinal) ? ".values" : "";
            if (!_was.TryGetValue(label[..^end.Length], out var names)) return false;
            foreach (var name in names)
            {
                if (_read.Contains(name + end) || !_object.TryGetProperty(name + end, out value)) continue; // another field has that name now
                _read.Add(name + end);
                return true;
            }
            return false;
        }

        /// <summary>A property nothing read is a typo or a field that was renamed: say so rather than drop it.</summary>
        public void CheckAllRead(string type)
        {
            foreach (var p in _object.EnumerateObject())
                if (p.Name is not (TypeKey or SourceKey) && !_read.Contains(p.Name))
                {
                    if (unknown is not null) { unknown.Add(p.Name); continue; }
                    throw new DataException($"{Where(p.Name)}: {type[(type.LastIndexOf('.') + 1)..]} has no field called '{p.Name}'"
                        + (Closest(p.Name) is { } near ? $" (did you mean '{near}'?)" : ""));
                }
        }

        /// <summary>The field it was most likely meant to be: a word or two out, or a letter or two wrong.</summary>
        private string? Closest(string name) =>
            _known.Select(k => (Field: k, Score: k.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(k, StringComparison.OrdinalIgnoreCase)
                    ? 0 : Distance(k.ToLowerInvariant(), name.ToLowerInvariant())))
                .Where(x => x.Score <= Math.Max(2, name.Length / 4)).OrderBy(x => x.Score).ThenBy(x => Math.Abs(x.Field.Length - name.Length))
                .Select(x => x.Field).FirstOrDefault();

        private static int Distance(string a, string b)
        {
            var row = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++) row[j] = j;
            for (var i = 1; i <= a.Length; i++)
            {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var next = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    (diagonal, row[j]) = (row[j], next);
                }
            }
            return row[b.Length];
        }

        private List<string> _known = new();

        private string Where(string label) => $"{asset}: {string.Join(".", _path.Append(label)).Replace(".[", "[")}";

        private bool Take(string label, out JsonElement value)
        {
            if (_item is { } item)
            {
                _item = null;
                value = item;
                return true;
            }
            _read.Add(label);
            _known.Add(label);
            return _object.TryGetProperty(label, out value) || TakeOld(label, out value);
        }

        private DataException Wrong(string label, string want, JsonElement got) =>
            new($"{Where(label)}: expected {want}, found {got.ValueKind.ToString().ToLowerInvariant()} {Short(got)}");

        private static string Short(JsonElement e)
        {
            var text = e.GetRawText();
            return text.Length > 40 ? text[..40] + "..." : text;
        }

        public long OutOfRange(string label, long value, long min, long max) =>
            throw new DataException($"{Where(label)}: {value} is out of range ({min} to {max})");

        public void Field(string label, ref bool value)
        {
            if (!Take(label, out var e)) return;
            value = e.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Wrong(label, "true or false", e) };
        }

        public void Field(string label, ref int value)
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out var v)) throw Wrong(label, "a whole number", e);
            value = v;
        }

        public void Field(string label, ref long value)
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt64(out var v)) throw Wrong(label, "a whole number", e);
            value = v;
        }

        public void Field(string label, ref float value)
        {
            if (!Take(label, out var e)) return;
            value = (float)(Unusual(e) ?? (e.ValueKind == JsonValueKind.Number ? e.GetSingle() : throw Wrong(label, "a number", e)));
        }

        public void Field(string label, ref double value)
        {
            if (!Take(label, out var e)) return;
            value = Unusual(e) ?? (e.ValueKind == JsonValueKind.Number ? e.GetDouble() : throw Wrong(label, "a number", e));
        }

        public void Field(string label, ref string value)
        {
            if (!Take(label, out var e)) return;
            value = e.ValueKind switch { JsonValueKind.String => e.GetString()!, JsonValueKind.Null => "", _ => throw Wrong(label, "text", e) };
        }

        private double? Unusual(JsonElement e) => !anyNumber || e.ValueKind != JsonValueKind.String ? null
            : e.GetString() switch { "Infinity" => double.PositiveInfinity, "-Infinity" => double.NegativeInfinity, "NaN" => double.NaN, _ => null };

        private float[] Numbers(string label, JsonElement e, int count)
        {
            if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != count) throw Wrong(label, $"a list of {count} numbers", e);
            var result = new float[count];
            var i = 0;
            foreach (var x in e.EnumerateArray())
            {
                result[i++] = (float)(Unusual(x) ?? (x.ValueKind == JsonValueKind.Number ? x.GetSingle() : throw Wrong(label, $"a list of {count} numbers", e)));
            }
            return result;
        }

        public void Field(string label, ref Vector2 value)
        {
            if (!Take(label, out var e)) return;
            var n = Numbers(label, e, 2);
            value = new Vector2(n[0], n[1]);
        }

        public void Field(string label, ref Vector3 value)
        {
            if (!Take(label, out var e)) return;
            var n = Numbers(label, e, 3);
            value = new Vector3(n[0], n[1], n[2]);
        }

        public void Field(string label, ref Vector4 value)
        {
            if (!Take(label, out var e)) return;
            var n = Numbers(label, e, 4);
            value = new Vector4(n[0], n[1], n[2], n[3]);
        }

        public void Field(string label, ref AssetId value)
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind == JsonValueKind.Null) { value = default; return; }
            if (!IsReference(e)) throw Wrong(label, "an asset: { \"asset\": name, \"guid\": id }", e);
            var (id, name) = ReadReference(e, Where(label));
            value = id ?? (name is null ? null : idOf?.Invoke(name)) ?? throw new DataException($"{Where(label)}: no asset named '{name}' (or build the content with Forge to give it a guid)");
        }

        public void Enum(string label, ref long value, DataEnum info)
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var n)) { value = n; return; }
            if (e.ValueKind != JsonValueKind.String) throw Wrong(label, "one of " + string.Join(", ", info.Names), e);
            var text = e.GetString()!;
            if (info.IsFlags && text.Contains(','))
            {
                long all = 0;
                foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!info.TryParse(part, out var bit)) throw new DataException($"{Where(label)}: '{part}' is not one of {string.Join(", ", info.Names)}");
                    all |= bit;
                }
                value = all;
                return;
            }
            if (!info.TryParse(text, out value)) throw new DataException($"{Where(label)}: '{text}' is not one of {string.Join(", ", info.Names)}");
        }

        public void Reference<T>(string label, ref T? value) where T : DataAsset
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind == JsonValueKind.Null) { value = null; return; }
            if (!IsReference(e)) throw Wrong(label, "a data asset: { \"asset\": name, \"guid\": id } or null", e);
            var (id, name) = ReadReference(e, Where(label));
            var found = resolve(id ?? default, name) ?? throw new DataException($"{Where(label)}: no data asset {(name is null ? id.ToString() : $"'{name}'")}");
            value = found as T ?? throw new DataException($"{Where(label)}: {found} is a {found.DataTypeName}, not a {typeof(T).Name}");
        }

        public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T>
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind != JsonValueKind.Object) throw Wrong(label, "an object", e);
            var (outer, outerRead, outerKnown, outerWas) = (_object, _read, _known, _was);
            (_object, _read, _known, _was) = (e, new HashSet<string>(StringComparer.Ordinal), new List<string>(), null);
            _path.Add(label);
            try
            {
                T.VisitData(ref value, this);
                CheckAllRead(typeof(T).Name);
            }
            finally
            {
                _path.RemoveAt(_path.Count - 1);
                (_object, _read, _known, _was) = (outer, outerRead, outerKnown, outerWas);
            }
        }

        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
        {
            if (!Take(label, out var e)) return;
            if (e.ValueKind == JsonValueKind.Null) { list = new List<T>(); return; }
            if (e.ValueKind != JsonValueKind.Array) throw Wrong(label, "a list [ ... ]", e);
            var fresh = new List<T>(e.GetArrayLength());
            CollectionsMarshal.SetCount(fresh, e.GetArrayLength());
            var items = CollectionsMarshal.AsSpan(fresh);
            _path.Add(label);
            try
            {
                var i = 0;
                foreach (var x in e.EnumerateArray())
                {
                    _item = x;
                    item(this, $"[{i}]", ref items[i]);
                    _item = null;
                    i++;
                }
            }
            finally
            {
                _item = null;
                _path.RemoveAt(_path.Count - 1);
            }
            list = fresh;
        }
    }

    /// <summary>Writes every field. Inside a list an item is written as a bare value, without its label.</summary>
    private sealed class Writer(Utf8JsonWriter w, Func<AssetId, string?>? nameOf, bool anyNumber) : IDataVisitor
    {
        private bool _item;

        private void Name(string label)
        {
            if (_item) _item = false;
            else w.WritePropertyName(label);
        }

        public void Field(string label, ref bool value) { Name(label); w.WriteBooleanValue(value); }
        public void Field(string label, ref int value) { Name(label); w.WriteNumberValue(value); }
        public void Field(string label, ref long value) { Name(label); w.WriteNumberValue(value); }
        public void Field(string label, ref float value) { Name(label); Number(value); }
        public void Field(string label, ref double value) { Name(label); Number(value); }
        public void Field(string label, ref string value) { Name(label); w.WriteStringValue(value ?? ""); }

        // JSON has no NaN or infinity: write them as nulls would lose them silently, so refuse.
        private void Number(double v)
        {
            if (anyNumber && !double.IsFinite(v)) { w.WriteStringValue(v.ToString(CultureInfo.InvariantCulture)); return; }
            if (!double.IsFinite(v)) throw new DataException($"{v} cannot be saved: data must be finite numbers");
            w.WriteNumberValue(v);
        }

        private void Number(float v)
        {
            if (anyNumber && !float.IsFinite(v)) { w.WriteStringValue(v.ToString(CultureInfo.InvariantCulture)); return; }
            if (!float.IsFinite(v)) throw new DataException($"{v} cannot be saved: data must be finite numbers");
            w.WriteNumberValue(v);
        }

        private void Numbers(string label, ReadOnlySpan<float> values)
        {
            Name(label);
            w.WriteStartArray();
            foreach (var v in values) Number(v);
            w.WriteEndArray();
        }

        public void Field(string label, ref Vector2 value) => Numbers(label, [value.X, value.Y]);
        public void Field(string label, ref Vector3 value) => Numbers(label, [value.X, value.Y, value.Z]);
        public void Field(string label, ref Vector4 value) => Numbers(label, [value.X, value.Y, value.Z, value.W]);

        public void Field(string label, ref AssetId value)
        {
            Name(label);
            if (value == default) { w.WriteNullValue(); return; }
            w.WriteStartObject();
            if (nameOf?.Invoke(value) is { } name) w.WriteString("asset", name);
            w.WriteString("guid", value.ToString());
            w.WriteEndObject();
        }

        public void Enum(string label, ref long value, DataEnum info)
        {
            Name(label);
            var name = info.Format(value);
            if (name == value.ToString(CultureInfo.InvariantCulture)) w.WriteNumberValue(value);
            else w.WriteStringValue(name);
        }

        public void Reference<T>(string label, ref T? value) where T : DataAsset
        {
            Name(label);
            if (value is null) { w.WriteNullValue(); return; }
            w.WriteStartObject();
            if (value.AssetName.Length > 0) w.WriteString("asset", value.AssetName);
            w.WriteString("guid", value.Id.ToString());
            w.WriteEndObject();
        }

        public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T>
        {
            Name(label);
            w.WriteStartObject();
            T.VisitData(ref value, this);
            w.WriteEndObject();
        }

        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
        {
            Name(label);
            w.WriteStartArray();
            list ??= new List<T>();
            var items = CollectionsMarshal.AsSpan(list);
            for (var i = 0; i < items.Length; i++)
            {
                _item = true;
                item(this, $"[{i}]", ref items[i]);
            }
            _item = false;
            w.WriteEndArray();
        }
    }
}
