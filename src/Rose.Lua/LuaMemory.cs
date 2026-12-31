using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Lua;
using Rose.Scenes;

namespace Rose.Scripting;

/// <summary>
/// What a script in Lua remembers, as text for a saved game: numbers, texts, yes and no, vectors, ids, objects, components, and tables of all
/// these. The rest, such as functions, is left out, as the private fields of C# that a saved game cannot hold: the script makes it again
/// in OnLoaded. The same memory always gives the same text, because a player and the server compare theirs.
/// </summary>
internal static class LuaMemory
{
    public static IEnumerable<KeyValuePair<LuaValue, LuaValue>> Sorted(LuaTable table) => table.Where(e => e.Value.Type != LuaValueType.Nil)
        .OrderBy(e => e.Key.Type == LuaValueType.Number ? 0 : (int)e.Key.Type + 1).ThenBy(e => e.Key.Type == LuaValueType.Number ? e.Key.Read<double>() : 0).ThenBy(e => e.Key.Type == LuaValueType.String ? e.Key.Read<string>() : "", StringComparer.Ordinal);

    public static string Shown(LuaWorld world, LuaValue value)
    {
        if (value.Type != LuaValueType.Table) return value.Type == LuaValueType.UserData ? WorldType.Target(value)?.ToString() ?? "" : value.ToString();
        var parts = Sorted(value.Read<LuaTable>()).Take(9).Select(e => (e.Key.Type == LuaValueType.Number ? "" : Shown(world, e.Key) + " = ") + (e.Value.Type == LuaValueType.Table ? "{...}" : Shown(world, e.Value))).ToList();
        return "{ " + string.Join(", ", parts.Count > 8 ? parts.Take(8).Append("...") : parts) + " }";
    }

    // Written and read by the same measure, or a game is saved that cannot be loaded.
    private const int MostDeep = 500;

    // ---- writing ----

    public static string Write(LuaBehaviour of)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) new Writer(of.World, w).Table(of.Memory);
        var text = Encoding.UTF8.GetString(ms.ToArray());
        return text == "[]" ? "" : text;
    }

    private sealed class Writer(LuaWorld world, Utf8JsonWriter w)
    {
        // One table in two places is still one after loading, and a table may even hold itself.
        private readonly Dictionary<LuaTable, int> _seen = new(ReferenceEqualityComparer.Instance);

        /// <summary>As [key, value, key, value...].</summary>
        public void Table(LuaTable table)
        {
            if (w.CurrentDepth >= MostDeep) throw new Rose.Data.DataException($"a script in Lua remembers tables inside tables, more than {MostDeep} deep, which can't be saved");
            _seen[table] = _seen.Count;
            w.WriteStartArray();
            foreach (var (key, value) in Sorted(table))
            {
                if (key.Type == LuaValueType.Table || !Holds(key) || !Holds(value)) continue;
                Value(key);
                Value(value);
            }
            w.WriteEndArray();
        }

        private bool Holds(LuaValue value) => value.Type switch
        {
            LuaValueType.Boolean or LuaValueType.Number or LuaValueType.String => true,
            LuaValueType.Table => value.Read<LuaTable>() is { Metatable: null } t && !world.IsScript(t),
            LuaValueType.UserData => WorldType.Target(value) is SceneObject or Behaviour or Vector2 or Vector3 or Vector4 or Quaternion or AssetId or Enum,
            _ => false,
        };

        private void Value(LuaValue value)
        {
            switch (value.Type)
            {
                case LuaValueType.Boolean: w.WriteBooleanValue(value.Read<bool>()); return;
                case LuaValueType.Number when double.IsFinite(value.Read<double>()): w.WriteNumberValue(value.Read<double>()); return;
                case LuaValueType.Number: Named("number", value.Read<double>().ToString(CultureInfo.InvariantCulture)); return;
                case LuaValueType.String: w.WriteStringValue(value.Read<string>()); return;
                case LuaValueType.Table when _seen.TryGetValue(value.Read<LuaTable>(), out var n): Named("same", n.ToString(CultureInfo.InvariantCulture)); return;
                case LuaValueType.Table: Table(value.Read<LuaTable>()); return;
            }
            switch (WorldType.Target(value))
            {
                case SceneObject o: Named("object", SavedState.NameOf(o)); return;
                case Behaviour b: Named("component", SavedState.NameOf(b)); return;
                case AssetId id: Named("asset", id.ToString()); return;
                case Enum e: Named(e.GetType().FullName!, System.Convert.ToInt64(e, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); return;
                case Vector2 v: Numbers(v.X, v.Y); return;
                case Vector3 v: Numbers(v.X, v.Y, v.Z); return;
                case Vector4 v: Numbers(v.X, v.Y, v.Z, v.W); return;
                case Quaternion q: Numbers(q.X, q.Y, q.Z, q.W, 1); return;
            }
        }

        private void Named(string kind, string value)
        {
            w.WriteStartObject();
            w.WriteString(kind, value);
            w.WriteEndObject();
        }

        private void Numbers(params ReadOnlySpan<float> all)
        {
            var text = new StringBuilder();
            foreach (var f in all) text.Append(text.Length > 0 ? " " : "").Append(f.ToString("R", CultureInfo.InvariantCulture));
            Named("vector", text.ToString());
        }
    }

    // ---- reading ----

    public static LuaTable Read(LuaBehaviour of, string text)
    {
        if (text.Length == 0) return new LuaTable();
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MostDeep + 8 });
            return Table(of, doc.RootElement, new List<LuaTable>());
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            throw new Rose.Data.DataException($"what {of.GetType().Name} remembered cannot be read: {ex.Message}");
        }
    }

    private static LuaTable Table(LuaBehaviour of, JsonElement e, List<LuaTable> seen)
    {
        var table = new LuaTable();
        seen.Add(table);
        for (var i = 0; i + 1 < e.GetArrayLength(); i += 2)
            // An object that is gone by now is nil.
            if (Value(of, e[i], seen) is { Type: not LuaValueType.Nil } key) table[key] = Value(of, e[i + 1], seen);
        return table;
    }

    private static LuaValue Value(LuaBehaviour of, JsonElement e, List<LuaTable> seen)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number: return e.GetDouble();
            case JsonValueKind.String: return e.GetString()!;
            case JsonValueKind.Array: return Table(of, e, seen);
        }
        var named = e.EnumerateObject().First();
        var text = named.Value.GetString()!;
        switch (named.Name)
        {
            case "number": return double.Parse(text, CultureInfo.InvariantCulture);
            case "same": return seen[int.Parse(text, CultureInfo.InvariantCulture)];
            case "object": return Values.From(of.World, SavedState.Object(of, text));
            case "component": return Values.From(of.World, SavedState.Component<Behaviour>(of, text));
            case "asset": return Values.From(of.World, AssetId.Parse(text));
            case "vector":
                var f = Array.ConvertAll(text.Split(' '), t => float.Parse(t, CultureInfo.InvariantCulture));
                return Values.From(of.World, f.Length switch { 2 => new Vector2(f[0], f[1]), 3 => new Vector3(f[0], f[1], f[2]), 4 => new Vector4(f[0], f[1], f[2], f[3]), _ => (object)new Quaternion(f[0], f[1], f[2], f[3]) });
            default: return of.World.FindEnum(named.Name) is { } type ? Values.From(of.World, Enum.ToObject(type, long.Parse(text, CultureInfo.InvariantCulture))) : LuaValue.Nil;
        }
    }
}
