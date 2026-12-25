using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rose.Data;

namespace Rose.Forge;

/// <summary>
/// Builds data assets (<c>.asset</c>, JSON). Forge cannot see the game's C# types, so it checks what it can: the file
/// is a JSON object with a <c>"$type"</c>, and every reference names an asset that exists. References written by
/// name get their guid, references by guid get the asset's current name. The built file also records where its
/// source is (<c>"$source"</c>, relative to the built folder), so the inspector can save changes back to it. The
/// fields themselves are checked against the C# class when the game loads the asset.
/// </summary>
public static class DataAssets
{
    public const string Extension = ".asset";
    public const string OutputExtension = ".rdata";
    public const int Version = 1;

    public static bool Handles(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The built file and its cache key.</summary>
    public static (byte[] Output, string Key) Compile(string sourcePath, byte[] source, string outDir, MetaFile meta,
        IReadOnlyDictionary<string, AssetId> byName, IReadOnlyDictionary<AssetId, string> byId)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(DataJson.SkipBom(source), Lenient); }
        catch (JsonException ex) { throw new InvalidDataException($"not valid JSON: {ex.Message}"); }
        using var _ = doc;
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("a data asset must be a JSON object");
        if (!root.TryGetProperty(DataJson.TypeKey, out var type) || type.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(type.GetString()))
            throw new InvalidDataException($"a data asset needs \"{DataJson.TypeKey}\": the name of its C# class");

        var relative = Path.GetRelativePath(outDir, Path.GetFullPath(sourcePath)).Replace('\\', '/');
        var problems = new List<string>();
        var resolved = new StringBuilder();
        var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString(DataJson.TypeKey, type.GetString());
            w.WriteString(DataJson.SourceKey, relative);
            foreach (var p in root.EnumerateObject())
            {
                if (p.Name is DataJson.TypeKey or DataJson.SourceKey) continue;
                w.WritePropertyName(p.Name);
                Copy(w, p.Value, p.Name);
            }
            w.WriteEndObject();
        }
        if (problems.Count > 0) throw new InvalidDataException(string.Join("; ", problems));

        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(source);
        h.AppendData(Encoding.UTF8.GetBytes($"\0data\0{Version}\0{relative}\0{meta.CanonicalSettings}\0{resolved}"));
        return (Encoding.UTF8.GetBytes(DataJson.Tidy(Encoding.UTF8.GetString(buffer.ToArray())) + "\n"), Convert.ToHexStringLower(h.GetHashAndReset()));

        void Copy(Utf8JsonWriter w, JsonElement e, string path)
        {
            if (DataJson.IsReference(e))
            {
                AssetId? id;
                string? name;
                try { (id, name) = DataJson.ReadReference(e, path); }
                catch (DataException ex) { problems.Add(ex.Message); w.WriteNullValue(); return; }
                if (id is { } known && byId.TryGetValue(known, out var current)) name = current;
                else if (name is not null && byName.TryGetValue(name, out var byItsName)) id = byItsName;
                else
                {
                    problems.Add(id is null ? $"{path}: no asset named '{name}'" : $"{path}: no asset with guid {id}{(name is null ? "" : $" ('{name}')")}");
                    w.WriteNullValue();
                    return;
                }
                resolved.Append(id).Append('=').Append(name).Append(';');
                w.WriteStartObject();
                w.WriteString("asset", name);
                w.WriteString("guid", id.ToString());
                w.WriteEndObject();
                return;
            }
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    w.WriteStartObject();
                    foreach (var p in e.EnumerateObject())
                    {
                        w.WritePropertyName(p.Name);
                        Copy(w, p.Value, $"{path}.{p.Name}");
                    }
                    w.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    w.WriteStartArray();
                    var i = 0;
                    foreach (var x in e.EnumerateArray()) Copy(w, x, $"{path}[{i++}]");
                    w.WriteEndArray();
                    break;
                default:
                    e.WriteTo(w);
                    break;
            }
        }
    }
}
